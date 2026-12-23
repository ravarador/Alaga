using System.Collections.Concurrent;

namespace Alaga.Web.Classroom;

/// <summary>
/// Tells the open classroom screens of a centre that its attendance changed, so a check-in on one
/// tablet shows on the others within seconds (Milestone 1.2, task 6). In memory, in this web
/// server: the screens are Interactive Server circuits on the same server. A second web server
/// would need a backplane (a known gap in docs/STATUS.md). The Android app has no circuit: it asks
/// for <see cref="MarkOf"/> every few seconds, and loads the day again when the mark is another one.
/// </summary>
public sealed class ClassroomChanges
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Func<Task>>> watchers = new();

    // The counts start again with the server, so a mark names the run it is from.
    private readonly string run = Guid.NewGuid().ToString("N");
    private readonly ConcurrentDictionary<Guid, long> counts = new();
    private long everywhere;

    /// <summary>Calls <paramref name="onChanged"/> after each change at the centre until the result is disposed.</summary>
    public IDisposable Watch(Guid centreId, Func<Task> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        var id = Guid.NewGuid();
        watchers.GetOrAdd(centreId, _ => new()).TryAdd(id, onChanged);
        return new Watcher(() =>
        {
            if (watchers.TryGetValue(centreId, out var centre))
            {
                centre.TryRemove(id, out _);
            }
        });
    }

    /// <summary>A mark of everything told to the centre's screens so far: the next change gives another one.</summary>
    public string MarkOf(Guid centreId) => $"{run}-{Interlocked.Read(ref everywhere)}-{counts.GetValueOrDefault(centreId)}";

    /// <summary>
    /// Tells the centre's watchers. Each runs on its own, and one that fails (a circuit that has
    /// gone) doesn't stop the others or the caller.
    /// </summary>
    public void Publish(Guid centreId)
    {
        counts.AddOrUpdate(centreId, 1, (_, count) => count + 1);
        if (!watchers.TryGetValue(centreId, out var centre))
        {
            return;
        }
        foreach (var onChanged in centre.Values)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await onChanged();
                }
                catch (Exception)
                {
                    // The screen reloads on its next change or tap; nothing to do here.
                }
            });
        }
    }

    /// <summary>Tells every centre's watchers, for a change that touches all of them: the demo clock moving.</summary>
    public void PublishAll()
    {
        Interlocked.Increment(ref everywhere);
        foreach (var centreId in watchers.Keys)
        {
            Publish(centreId);
        }
    }

    /// <summary>How many screens watch a centre now. For tests.</summary>
    public int WatcherCount(Guid centreId) => watchers.TryGetValue(centreId, out var centre) ? centre.Count : 0;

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
