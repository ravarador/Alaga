using System.Threading.Channels;
using Alaga.Web.Classroom;

namespace Alaga.Web.Family;

/// <summary>What a page that shows a child's day is told when it asks for what is new.</summary>
/// <param name="IsTheirs">False when the child isn't, or is no longer, the signed-in person's to see.</param>
/// <param name="Changed">The day as it is now, or null when it is still what the page shows.</param>
public sealed record FamilyTodayAnswer(bool IsTheirs, FamilyToday? Changed);

/// <summary>
/// Answers a family's page as soon as the child's day differs from what the page shows, or after a
/// while that it doesn't (long polling). The page then asks again, so a line shows within a second
/// of being logged, and there is no live connection that a weak signal can break
/// (docs/design/phase-1-spike.md, section 2). Nothing but this request is held while it waits: no
/// thread and no database connection. News comes from <see cref="ClassroomChanges"/>, in this web
/// server's memory, like the classroom screens' own.
/// </summary>
public sealed class FamilyTodayWatch(FamilyService family, ClassroomChanges changes)
{
    /// <summary>How long a page is kept waiting: well under a minute, after which some networks drop a silent connection.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(25);

    /// <summary>A group's lunch is an entry for each child in it: the day is read once for all that come together.</summary>
    private static readonly TimeSpan Together = TimeSpan.FromMilliseconds(200);

    /// <param name="shown">The <see cref="FamilyToday.Version"/> the page shows, or null for the day as it is.</param>
    public async Task<FamilyTodayAnswer> NextAsync(Guid childId, string? shown, TimeSpan longestWait, CancellationToken cancellationToken = default)
    {
        if (await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return new FamilyTodayAnswer(IsTheirs: false, Changed: null);
        }
        var news = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        // Before the day is read, so that nothing logged in between is missed.
        using var watching = changes.Watch(link.Child.CentreId, () =>
        {
            news.Writer.TryWrite(true);
            return Task.CompletedTask;
        });
        // By the real clock, not the app's, which a tester can move.
        using var waited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waited.CancelAfter(longestWait);
        while (true)
        {
            var today = await family.TodayAsync(link, cancellationToken);
            if (today.Version != shown)
            {
                return new FamilyTodayAnswer(IsTheirs: true, today);
            }
            try
            {
                await news.Reader.ReadAsync(waited.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new FamilyTodayAnswer(IsTheirs: true, Changed: null);
            }
            await Task.Delay(Together, cancellationToken);
            news.Reader.TryRead(out _);
            // Whether the child is theirs to see is asked each time: a director may just have changed it.
            if (await family.MyLinkAsync(childId, cancellationToken) is not { } still)
            {
                return new FamilyTodayAnswer(IsTheirs: false, Changed: null);
            }
            link = still;
        }
    }
}
