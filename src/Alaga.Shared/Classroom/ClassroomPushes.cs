using System.Collections.Concurrent;

namespace Alaga.Shared.Classroom;

/// <summary>
/// Push notifications that reached the app while it is open (Milestone 1.7, task 6). The room
/// screen watches through <see cref="ApiClassroomStore.WatchChanges"/> and loads the day again, so
/// a family's message shows without waiting for the app's next question to the website.
/// </summary>
public sealed class ClassroomPushes
{
    private readonly ConcurrentDictionary<Guid, Func<Task>> watchers = new();

    /// <summary>Calls <paramref name="onArrived"/> after each push until the result is disposed.</summary>
    public IDisposable Watch(Func<Task> onArrived)
    {
        ArgumentNullException.ThrowIfNull(onArrived);
        var id = Guid.NewGuid();
        watchers.TryAdd(id, onArrived);
        return new Watcher(() => watchers.TryRemove(id, out _));
    }

    /// <summary>How many screens watch now. For tests.</summary>
    public int WatcherCount => watchers.Count;

    /// <summary>
    /// A push arrived: tells every watcher. One that fails doesn't stop the others or the caller;
    /// the screen loads again on its next change or tap.
    /// </summary>
    public async Task ArrivedAsync()
    {
        foreach (var onArrived in watchers.Values)
        {
            try
            {
                await onArrived();
            }
            catch (Exception)
            {
                // Nothing to do here: see above.
            }
        }
    }

    private sealed class Watcher(Action dispose) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                dispose();
            }
        }
    }
}
