using Alaga.Web.Classroom;

namespace Alaga.Web.Attendance;

/// <summary>
/// Keeps an open page about a centre's day up to date: it loads again when something changes at the
/// centre (<see cref="ClassroomChanges"/>), and every half minute for what changes without a notice,
/// such as a rest period that ends or a staff member who clocks in. One load runs at a time; however
/// many changes come in meanwhile, such as a whole group checked in, one more follows it.
/// </summary>
public sealed class CentreWatch : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly Func<Task> load;
    private readonly IDisposable watcher;
    private readonly ITimer timer;
    private bool loading;
    private bool again;
    private bool disposed;

    /// <param name="onPage">Runs work in the page's turn (a component's <c>InvokeAsync</c>), so it never runs beside a click.</param>
    /// <param name="load">Loads the page's data and shows it.</param>
    public CentreWatch(ClassroomChanges changes, TimeProvider time, Guid centreId, Func<Func<Task>, Task> onPage, Func<Task> load)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(onPage);
        ArgumentNullException.ThrowIfNull(load);
        this.load = load;
        watcher = changes.Watch(centreId, () => onPage(RunAsync));
        // A load that fails, such as while the database restarts, is tried again at the next tick.
        timer = time.CreateTimer(_ => _ = onPage(RunAsync), null, Interval, Interval);
    }

    private async Task RunAsync()
    {
        if (loading)
        {
            again = true;
            return;
        }
        loading = true;
        try
        {
            do
            {
                again = false;
                if (!disposed)
                {
                    await load();
                }
            }
            while (again);
        }
        finally
        {
            loading = false;
        }
    }

    public void Dispose()
    {
        disposed = true;
        watcher.Dispose();
        timer.Dispose();
    }
}
