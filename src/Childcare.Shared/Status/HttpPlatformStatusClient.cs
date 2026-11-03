using System.Net.Http.Json;

namespace Childcare.Shared.Status;

/// <summary>Calls GET /api/status. Register it as a typed HttpClient whose base address is the API.</summary>
public class HttpPlatformStatusClient(HttpClient httpClient) : IPlatformStatusClient
{
    public async Task<PlatformStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var status = await httpClient.GetFromJsonAsync<PlatformStatus>("api/status", cancellationToken);
        return status ?? throw new InvalidOperationException("The API returned an empty status.");
    }
}
