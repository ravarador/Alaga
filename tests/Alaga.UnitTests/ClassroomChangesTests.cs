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

    [Fact]
    public void TheMark_IsAnotherOne_AfterEachChangeAtTheCentre_AndOnlyThere()
    {
        // The Android app compares marks to know whether to load the day again; nobody needs to watch for them to change.
        var changes = new ClassroomChanges();
        var (centre, other) = (Guid.NewGuid(), Guid.NewGuid());
        var before = (Here: changes.MarkOf(centre), There: changes.MarkOf(other));
        Assert.Equal(before.Here, changes.MarkOf(centre));

        changes.Publish(centre);
        var afterOne = changes.MarkOf(centre);
        changes.Publish(centre);
        var afterTwo = changes.MarkOf(centre);

        Assert.Equal(3, new HashSet<string> { before.Here, afterOne, afterTwo }.Count);
        Assert.Equal(before.There, changes.MarkOf(other));

        // The demo clock moving is a change everywhere.
        changes.PublishAll();
        Assert.NotEqual(afterTwo, changes.MarkOf(centre));
        Assert.NotEqual(before.There, changes.MarkOf(other));

        // A server that started again counts from the start, but its marks never match those from before.
        Assert.NotEqual(before.Here, new ClassroomChanges().MarkOf(centre));
    }
}
