namespace Childcare.Shared.Status;

/// <summary>Reads the platform status from the API. Each host (web, mobile) registers its own.</summary>
public interface IPlatformStatusClient
{
    /// <summary>Returns the status, or throws if the API can't be reached.</summary>
    Task<PlatformStatus> GetStatusAsync(CancellationToken cancellationToken = default);
}
