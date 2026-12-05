using System.Security.Cryptography;
using System.Text;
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
/// The device copy as JSON files in a folder of the app's own (the app passes its data folder).
/// Each file is written to a temporary file first and then moved over the old one, so a write cut
/// short leaves the previous copy. A file that can't be read is set aside under a new name rather
/// than deleted, so entries in it aren't lost for good.
/// The app passes a key (Milestone 1.7, task 3): each file is then encrypted with AES-GCM, so the
/// PIN hashes and the children's details can't be read off the device without the key, which the
/// app keeps in the device's secure storage (<see cref="DeviceCopyKey"/>). A file that doesn't
/// decrypt with the key, for example after the key was lost, is set aside like any unreadable file.
/// </summary>
public sealed class FileClassroomDeviceCopy : IClassroomDeviceCopy
{
    public const string DayFile = "classroom-day.json";
    public const string QueueFile = "classroom-queue.json";
    public const string PinsFile = "tablet-pins.json";
    public const string TriesFile = "tablet-tries.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string folder;
    private readonly Func<CancellationToken, Task<byte[]>>? keyOf;
    private readonly SemaphoreSlim writing = new(1, 1);
    private byte[]? key;

    /// <summary>A copy kept as plain JSON.</summary>
    public FileClassroomDeviceCopy(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        this.folder = folder;
    }

    /// <summary>A copy encrypted with the 256-bit key <paramref name="key"/> gives, asked for once, on first use.</summary>
    public FileClassroomDeviceCopy(string folder, Func<CancellationToken, Task<byte[]>> key)
        : this(folder)
    {
        ArgumentNullException.ThrowIfNull(key);
        keyOf = key;
    }

    /// <summary>The bytes of AES-GCM's nonce and tag at the start of an encrypted file (96 and 128 bits).</summary>
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private async Task<byte[]?> KeyAsync(CancellationToken cancellationToken)
    {
        if (keyOf is null)
        {
            return null;
        }
        if (key is null)
        {
            var given = await keyOf(cancellationToken);
            if (given.Length != DeviceCopyKey.Size)
            {
                throw new ArgumentException($"The device copy's key must be {DeviceCopyKey.Size} bytes.");
            }
            key = given;
        }
        return key;
    }

    /// <summary>Encrypts a file's JSON: the nonce, the tag, then the ciphertext. The file's name is bound in, so files can't be swapped.</summary>
    private static byte[] Encrypt(byte[] key, string name, byte[] json)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("AES-GCM isn't available in a browser.");
        }
        var sealedFile = new byte[NonceSize + TagSize + json.Length];
        var nonce = sealedFile.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, json, sealedFile.AsSpan(NonceSize + TagSize), sealedFile.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(name));
        return sealedFile;
    }

    private static byte[] Decrypt(byte[] key, string name, byte[] sealedFile)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("AES-GCM isn't available in a browser.");
        }
        if (sealedFile.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The file is too short to be encrypted.");
        }
        var json = new byte[sealedFile.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(sealedFile.AsSpan(0, NonceSize), sealedFile.AsSpan(NonceSize + TagSize), sealedFile.AsSpan(NonceSize, TagSize), json, Encoding.UTF8.GetBytes(name));
        return json;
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
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            if (await KeyAsync(cancellationToken) is { } secret)
            {
                bytes = Decrypt(secret, name, bytes);
            }
            return JsonSerializer.Deserialize<T>(bytes, Json);
        }
        catch (Exception e) when (e is JsonException or CryptographicException)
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
            var bytes = JsonSerializer.SerializeToUtf8Bytes(content, Json);
            if (await KeyAsync(cancellationToken) is { } secret)
            {
                bytes = Encrypt(secret, name, bytes);
            }
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            writing.Release();
        }
    }
}

/// <summary>
/// The key the app encrypts its device copy with (Milestone 1.7, task 3): 256 random bits, made on
/// first use and kept in the device's secure storage, never in the app's files.
/// </summary>
public static class DeviceCopyKey
{
    public const string SecretKey = "alaga-device-copy-key";

    public const int Size = 32;

    public static async Task<byte[]> GetOrCreateAsync(IDeviceSecrets secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        if (await secrets.GetAsync(SecretKey) is { } kept)
        {
            try
            {
                var bytes = Convert.FromBase64String(kept);
                if (bytes.Length == Size)
                {
                    return bytes;
                }
            }
            catch (FormatException)
            {
            }
        }
        var made = RandomNumberGenerator.GetBytes(Size);
        await secrets.SetAsync(SecretKey, Convert.ToBase64String(made));
        return made;
    }
}
