using System.Threading.RateLimiting;

namespace Alaga.Web;

/// <summary>
/// Turns away a sender of a public form who sends too often: at most a set number an hour from
/// one sender (their address), in this web server's memory, so it resets when the site restarts.
/// </summary>
public abstract class HourlyLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> limiter;

    protected HourlyLimiter(int perHour)
    {
        limiter = PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = perHour,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0,
        }));
    }

    /// <summary>True when one more may go from this sender.</summary>
    public bool TryTake(string sender)
    {
        using var lease = limiter.AttemptAcquire(sender);
        return lease.IsAcquired;
    }

    public void Dispose()
    {
        limiter.Dispose();
        GC.SuppressFinalize(this);
    }
}
