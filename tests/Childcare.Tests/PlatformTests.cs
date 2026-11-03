using Aspire.Hosting;
using System.Net.Http.Json;
using Childcare.Shared.Status;

namespace Childcare.Tests;

/// <summary>Integration tests against the running platform and a real SQL Server.</summary>
[Collection(AspireAppCollection.Name)]
public class PlatformTests(AspireAppFixture fixture)
{
    private DistributedApplication App => fixture.App;

    [Theory]
    [InlineData("sql")]
    [InlineData("childcaredb")]
    [InlineData("api")]
    [InlineData("web")]
    public async Task ResourceIsHealthy(string resourceName)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await App.ResourceNotifications.WaitForResourceHealthyAsync(resourceName, cts.Token);
    }

    [Fact]
    public async Task MigrationsFinishSuccessfully()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var finished = await App.ResourceNotifications.WaitForResourceAsync(
            "migrations",
            e => KnownResourceStates.TerminalStates.Contains(e.Snapshot.State?.Text),
            cts.Token);

        Assert.Equal(KnownResourceStates.Finished, finished.Snapshot.State?.Text);
        Assert.Equal(0, finished.Snapshot.ExitCode);
    }

    [Fact]
    public async Task ApiHealthEndpointResponds()
    {
        using var http = App.CreateHttpClient("api");
        using var response = await http.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ApiStatusReportsDatabaseAndVersion()
    {
        using var http = App.CreateHttpClient("api");

        var status = await http.GetFromJsonAsync<PlatformStatus>("/api/status");

        Assert.NotNull(status);
        Assert.StartsWith("0.1.0", status.ApiVersion);
        Assert.True(status.Database.Connected, status.Database.Error);
        // This run's start was recorded by the migration service in a fresh database.
        Assert.Equal(1, status.Database.StartCount);
        Assert.NotNull(status.Database.FirstStartedAtUtc);
        Assert.Equal(status.Database.FirstStartedAtUtc, status.Database.LastStartedAtUtc);
        Assert.InRange(status.Database.FirstStartedAtUtc.Value, DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task WebLandingPageShowsProductAndBuild()
    {
        using var http = App.CreateHttpClient("web");

        var html = await http.GetStringAsync("/");

        Assert.Contains("Childcare Platform", html);
        Assert.Matches(@"data-testid=""build-version""[^>]*>0\.1\.0", html);
        Assert.Contains("href=\"status\"", html);
    }

    [Fact]
    public async Task WebStatusPageShowsBuildAndStatus()
    {
        using var http = App.CreateHttpClient("web");

        var html = await http.GetStringAsync("/status");

        Assert.Contains("System status", html);
        Assert.Matches(@"data-testid=""build-version""[^>]*>0\.1\.0", html);
        Assert.Matches(@"data-testid=""database-status""[^>]*>Connected<", html);
    }

    [Fact]
    public async Task UnknownPageReturnsNotFound()
    {
        using var http = App.CreateHttpClient("web");
        using var response = await http.GetAsync("/no-such-page");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
