using System.Text.Json;
using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Shared.Classroom;

/// <summary>
/// What a classroom tablet keeps on the device so it works without a connection (Milestone 1.7,
/// task 4; docs/design/phase-1-spike.md, section 3): the centre's day as last loaded, and the
/// entries made on the tablet that the server hasn't confirmed, in the order they were made. The
/// app registers one; the web tablet doesn't, and keeps both in memory only.
/// </summary>
public interface IClassroomDeviceCopy
{
    /// <summary>What the device holds; an empty copy when it holds nothing.</summary>
    Task<SavedClassroom> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Keeps the day as the server last gave it, and when it was loaded.</summary>
    Task SaveDayAsync(ClassroomDay day, DateTimeOffset loadedAtUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps the entries still to send, replacing the ones kept before. The room screen writes one
    /// at a time, always the latest.
    /// </summary>
    Task SaveQueueAsync(IReadOnlyList<QueuedEntry> queue, CancellationToken cancellationToken = default);

    /// <summary>Keeps the PINs for unlocking with no connection (Milestone 1.7, task 5).</summary>
    Task SavePinsAsync(KeptPins pins, CancellationToken cancellationToken = default);

    /// <summary>Keeps the PIN tries made with no connection that the server hasn't received, replacing the ones kept before.</summary>
    Task SaveTriesAsync(IReadOnlyList<LocalTry> tries, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets the day and the PINs: after 24 hours with no connection, or when the server says
    /// the tablet was revoked (docs/design/phase-1-spike.md, section 5, point 4). Entries and tries
    /// not sent yet stay, so they aren't lost if the tablet is registered again.
    /// </summary>
    Task ForgetAsync(CancellationToken cancellationToken = default);
}

/// <summary>What a tablet holds on the device.</summary>
/// <param name="Day">The day as last loaded, or null when none was kept.</param>
/// <param name="LoadedAtUtc">When that day was loaded.</param>
/// <param name="Queue">Entries the server hasn't confirmed, in the order they were made.</param>
/// <param name="Pins">The PINs kept for unlocking with no connection, or null.</param>
/// <param name="KeptTries">PIN tries made with no connection that the server hasn't received.</param>
public sealed record SavedClassroom(
    ClassroomDay? Day, DateTimeOffset? LoadedAtUtc, IReadOnlyList<QueuedEntry> Queue,
    KeptPins? Pins = null, IReadOnlyList<LocalTry>? KeptTries = null)
{
    public IReadOnlyList<LocalTry> Tries => KeptTries ?? [];

    public static readonly SavedClassroom Empty = new(null, null, []);
}

/// <summary>One entry waiting on the device: an attendance entry or a daily report entry, with when it was made.</summary>
public sealed record QueuedEntry(DateTimeOffset AddedAtUtc, ClassroomEntry? Entry = null, ReportEntryRecord? Report = null);

/// <summary>
/// The PINs a tablet keeps to unlock with no connection (Milestone 1.7, task 5): when the server
/// gave them, and the tablet's names for its offline lock screen.
/// </summary>
public sealed record KeptPins(DateTimeOffset IssuedAtUtc, IReadOnlyList<KeptPin> Staff, string? CentreName = null, string? TabletName = null);

/// <summary>A staff member's PIN as the server stores it (a salted, slow hash), with their tries on this tablet that count toward a lockout.</summary>
public sealed record KeptPin(Guid Id, string FullName, string PinHash, IReadOnlyList<PinTry> Tries);

/// <summary>A PIN try made with no connection, to send when the tablet reconnects. The tablet makes <paramref name="Id"/>.</summary>
public sealed record LocalTry(Guid Id, Guid StaffMemberId, TabletUnlockOutcome Outcome, DateTimeOffset OccurredAtUtc);

/// <summary>
/// The device copy as two JSON files in a folder of the app's own (the app passes its data folder).
/// Each file is written to a temporary file first and then moved over the old one, so a write cut
/// short leaves the previous copy. A file that can't be read is set aside under a new name rather
/// than deleted, so entries in it aren't lost for good.
/// </summary>
public sealed class FileClassroomDeviceCopy : IClassroomDeviceCopy
{
    public const string DayFile = "classroom-day.json";
    public const string QueueFile = "classroom-queue.json";
    public const string PinsFile = "tablet-pins.json";
    public const string TriesFile = "tablet-tries.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string folder;
    private readonly SemaphoreSlim writing = new(1, 1);

    public FileClassroomDeviceCopy(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        this.folder = folder;
    }

    private sealed record DayFileContent(DateTimeOffset LoadedAtUtc, ClassroomDay Day);

    public async Task<SavedClassroom> ReadAsync(CancellationToken cancellationToken = default)
    {
        await writing.WaitAsync(cancellationToken);
        try
        {
            var day = await ReadFileAsync<DayFileContent>(DayFile, cancellationToken);
            var queue = await ReadFileAsync<List<QueuedEntry>>(QueueFile, cancellationToken);
            var pins = await ReadFileAsync<KeptPins>(PinsFile, cancellationToken);
            var tries = await ReadFileAsync<List<LocalTry>>(TriesFile, cancellationToken);
            return new SavedClassroom(day?.Day, day?.LoadedAtUtc, queue ?? [], pins, tries ?? []);
        }
        finally
        {
            writing.Release();
        }
    }

    public Task SaveDayAsync(ClassroomDay day, DateTimeOffset loadedAtUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(day);
        return WriteFileAsync(DayFile, new DayFileContent(loadedAtUtc, day), cancellationToken);
    }

    public Task SaveQueueAsync(IReadOnlyList<QueuedEntry> queue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queue);
        return WriteFileAsync(QueueFile, queue, cancellationToken);
    }

    public Task SavePinsAsync(KeptPins pins, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pins);
        return WriteFileAsync(PinsFile, pins, cancellationToken);
    }

    public Task SaveTriesAsync(IReadOnlyList<LocalTry> tries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tries);
        return WriteFileAsync(TriesFile, tries, cancellationToken);
    }

    public async Task ForgetAsync(CancellationToken cancellationToken = default)
    {
        await writing.WaitAsync(cancellationToken);
        try
        {
            foreach (var name in new[] { DayFile, PinsFile })
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
        finally
        {
            writing.Release();
        }
    }

    private async Task<T?> ReadFileAsync<T>(string name, CancellationToken cancellationToken)
    {
        var path = Path.Combine(folder, name);
        if (!File.Exists(path))
        {
            return default;
        }
        try
        {
            await using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<T>(stream, Json, cancellationToken);
        }
        catch (JsonException)
        {
            File.Move(path, Path.Combine(folder, $"{name}.unreadable-{DateTime.UtcNow:yyyyMMddHHmmssfff}"));
            return default;
        }
    }

    private async Task WriteFileAsync<T>(string name, T content, CancellationToken cancellationToken)
    {
        await writing.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name);
            var temporary = path + ".tmp";
            await using (var stream = File.Create(temporary))
            {
                await JsonSerializer.SerializeAsync(stream, content, Json, cancellationToken);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            writing.Release();
        }
    }
}
