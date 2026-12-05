using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>What the app keeps on the device (Milestone 1.7, tasks 4 and 5), in memory.</summary>
public sealed class MemoryDeviceCopy : IClassroomDeviceCopy
{
    public ClassroomDay? Day { get; set; }

    public DateTimeOffset? LoadedAtUtc { get; set; }

    public List<QueuedEntry> Queue { get; set; } = [];

    public KeptPins? Pins { get; set; }

    public List<LocalTry> Tries { get; set; } = [];

    public int Forgotten { get; private set; }

    public Task<SavedClassroom> ReadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new SavedClassroom(Day, LoadedAtUtc, Queue.ToList(), Pins, Tries.ToList()));

    public Task SaveDayAsync(ClassroomDay day, DateTimeOffset loadedAtUtc, CancellationToken cancellationToken = default)
    {
        Day = day;
        LoadedAtUtc = loadedAtUtc;
        return Task.CompletedTask;
    }

    public Task SaveQueueAsync(IReadOnlyList<QueuedEntry> queue, CancellationToken cancellationToken = default)
    {
        Queue = queue.ToList();
        return Task.CompletedTask;
    }

    public Task SavePinsAsync(KeptPins pins, CancellationToken cancellationToken = default)
    {
        Pins = pins;
        return Task.CompletedTask;
    }

    public Task SaveTriesAsync(IReadOnlyList<LocalTry> tries, CancellationToken cancellationToken = default)
    {
        Tries = tries.ToList();
        return Task.CompletedTask;
    }

    public Task ForgetAsync(CancellationToken cancellationToken = default)
    {
        Day = null;
        LoadedAtUtc = null;
        Pins = null;
        Forgotten++;
        return Task.CompletedTask;
    }
}
