using Alaga.Web.Classroom;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.2, task 6: telling a centre's open room screens that its attendance changed.</summary>
public class ClassroomChangesTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task APublish_ReachesEveryWatcherOfThatCentre_AndNoOther()
    {
        var changes = new ClassroomChanges();
        var centre = Guid.NewGuid();
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        var elsewhere = 0;
        using var a = changes.Watch(centre, () => { first.TrySetResult(); return Task.CompletedTask; });
        using var b = changes.Watch(centre, () => { second.TrySetResult(); return Task.CompletedTask; });
        using var c = changes.Watch(Guid.NewGuid(), () => { Interlocked.Increment(ref elsewhere); return Task.CompletedTask; });

        changes.Publish(centre);

        await Task.WhenAll(first.Task, second.Task).WaitAsync(Wait);
        Assert.Equal(0, elsewhere);
    }

    [Fact]
    public async Task PublishAll_ReachesTheWatchersOfEveryCentre()
    {
        // The demo clock moving changes every centre's day (Milestone 1.2, task 8).
        var changes = new ClassroomChanges();
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        using var a = changes.Watch(Guid.NewGuid(), () => { first.TrySetResult(); return Task.CompletedTask; });
        using var b = changes.Watch(Guid.NewGuid(), () => { second.TrySetResult(); return Task.CompletedTask; });

        changes.PublishAll();

        await Task.WhenAll(first.Task, second.Task).WaitAsync(Wait);
    }

    [Fact]
    public async Task AFailingWatcher_DoesntStopTheOthers_OrThePublisher()
    {
        var changes = new ClassroomChanges();
        var centre = Guid.NewGuid();
        var reached = new TaskCompletionSource();
        using var broken = changes.Watch(centre, () => throw new InvalidOperationException("The circuit has gone."));
        using var working = changes.Watch(centre, () => { reached.TrySetResult(); return Task.CompletedTask; });

        changes.Publish(centre);

        await reached.Task.WaitAsync(Wait);
    }

    [Fact]
    public void AWatcherThatIsDisposed_IsForgotten()
    {
        var changes = new ClassroomChanges();
        var centre = Guid.NewGuid();
        var watcher = changes.Watch(centre, () => Task.CompletedTask);
        Assert.Equal(1, changes.WatcherCount(centre));

        watcher.Dispose();
        watcher.Dispose();

        Assert.Equal(0, changes.WatcherCount(centre));
        changes.Publish(centre);
        changes.Publish(Guid.NewGuid());
    }
}
