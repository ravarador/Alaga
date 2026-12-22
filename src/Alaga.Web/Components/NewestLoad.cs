namespace Alaga.Web.Components;

/// <summary>
/// Keeps a page on the last thing asked for. A page turns its lists and buttons off while it is busy, but
/// the browser hears of that a moment later, so a second month, week or centre can be chosen while the
/// first is still loading. Both loads then run at once, and the first can finish last. So each load starts
/// here, and shows what it found only if no newer one has started since.
/// </summary>
public sealed class NewestLoad
{
    private int started;

    /// <summary>Starts a load. The answer says, when asked, whether it is still the newest one.</summary>
    public Func<bool> Start()
    {
        var mine = ++started;
        return () => mine == started;
    }
}
