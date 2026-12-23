using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>
/// Whether the tablet's clock agrees with the website's. The app takes the time from the tablet: which ratio
/// applies now (rest time has its own) and the time of each check-in depend on it. Every answer from the website
/// carries the website's time (<see cref="Handler"/>), so a clock that is wrong shows as soon as the app is online.
/// </summary>
public sealed class DeviceClock
{
    /// <summary>A smaller difference isn't worth a warning.</summary>
    public static readonly TimeSpan Allowance = TimeSpan.FromMinutes(2);

    /// <summary>How far the tablet's clock is ahead of the website's, or behind it when negative; null while they agree, and until the website answered.</summary>
    public TimeSpan? Off { get; private set; }

    /// <summary>What staff read while the clock is wrong, or null.</summary>
    public string? Warning => Off switch
    {
        null => null,
        { } off when off < TimeSpan.Zero => Words.Of(
            "This tablet's clock is {0} slow. Set it right in the tablet's settings: until then, the ratio and the times of check-ins can be wrong.", Length(-off)),
        { } off => Words.Of(
            "This tablet's clock is {0} fast. Set it right in the tablet's settings: until then, the ratio can be wrong, and check-ins may not be saved.", Length(off)),
    };

    /// <summary>The warning changed: it came, went, or names another number of minutes.</summary>
    public event Action? Changed;

    /// <summary>
    /// Compares the website's time in an answer with the tablet's times when it asked and when the answer came. The
    /// website wrote its time in between, so a slow connection alone never looks like a wrong clock.
    /// </summary>
    public void Compare(DateTimeOffset website, DateTimeOffset asked, DateTimeOffset answered)
    {
        var before = Warning;
        var ahead = asked - website;
        var behind = website - answered;
        Off = ahead > Allowance ? ahead : behind > Allowance ? -behind : null;
        if (Warning != before)
        {
            Changed?.Invoke();
        }
    }

    private static string Length(TimeSpan off)
    {
        var minutes = (int)Math.Round(off.TotalMinutes);
        return minutes switch
        {
            < 60 => Words.Of("{0} minutes", minutes),
            < 48 * 60 => Words.Of("{0} h {1} min", minutes / 60, minutes % 60),
            _ => Words.Of("{0} days", minutes / (24 * 60)),
        };
    }

    /// <summary>
    /// Compares the clocks at every answer from the website, which has the website's time in its Date header
    /// (AppShellTests tries it against the running site).
    /// </summary>
    public sealed class Handler(DeviceClock clock, TimeProvider time, HttpMessageHandler connection) : DelegatingHandler(connection)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var asked = time.GetUtcNow();
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.Date is { } website)
            {
                clock.Compare(website, asked, time.GetUtcNow());
            }
            return response;
        }
    }
}
