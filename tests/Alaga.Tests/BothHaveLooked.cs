using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Alaga.Tests;

/// <summary>
/// Two people at the same moment: holds back the first two saves until both are asked for, so neither
/// sees what the other is about to save. Give both people's <see cref="SignedInDatabase"/> the same one.
/// </summary>
public sealed class BothHaveLooked : SaveChangesInterceptor
{
    private readonly TaskCompletionSource both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int saves;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref saves) >= 2)
        {
            both.TrySetResult();
        }
        await both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        return result;
    }
}
