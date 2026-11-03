namespace Childcare.Shared.Status;

/// <summary>
/// Used by hosts that aren't connected to the API yet (the mobile app until Milestone 1.7).
/// The home page shows "API not connected" instead of failing.
/// </summary>
public class OfflinePlatformStatusClient : IPlatformStatusClient
{
    public Task<PlatformStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        Task.FromException<PlatformStatus>(new InvalidOperationException("This app is not connected to the API yet."));
}
