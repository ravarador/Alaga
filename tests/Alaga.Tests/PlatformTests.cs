using Aspire.Hosting;
using System.Net.Http.Json;
using Alaga.Shared.Status;

namespace Alaga.Tests;

/// <summary>Integration tests against the running platform and a real SQL Server.</summary>
[Collection(AspireAppCollection.Name)]
public class PlatformTests(AspireAppFixture fixture)
{
    private DistributedApplication App => fixture.App;

    [Theory]
    [InlineData("sql")]
    [InlineData("alagadb")]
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
        // Which of Canada's time zones this machine has wrong: none on a current one, but always said.
        Assert.Equal(Alaga.Ratios.CentreTime.OldOnThisMachine, status.OldTimeZones);
    }

    [Theory]
    [InlineData("/", "<h1>Childcare management software, built for Ontario and Alberta.</h1>")]
    [InlineData("/day", "<h1>Seven to six, in one app.</h1>")]
    [InlineData("/rules", "<h1>Built from Ontario's regulation, section by section.</h1>")]
    [InlineData("/alberta", "<h1>Alberta's rules, section by section.</h1>")]
    [InlineData("/billing", "already worked out.</h1>")]
    [InlineData("/start", "<h1>Start with one room.</h1>")]
    [InlineData("/demo", "<b>Alaga</b></a> <span>demo</span></h1>")]
    public async Task WebServesTheWebsitePages(string address, string expectedHeading)
    {
        using var http = App.CreateHttpClient("web");

        using var response = await http.GetAsync(address);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Matches("<title>[^<]*Alaga[^<]*</title>", html);
        Assert.Contains(expectedHeading, html);
        Assert.Contains("href=\"/status\"", html);
    }

    [Theory]
    [InlineData("/site/site.css", "text/css")]
    [InlineData("/site/site.js", "text/javascript")]
    [InlineData("/site/demo.css", "text/css")]
    [InlineData("/site/demo.js", "text/javascript")]
    public async Task WebServesTheWebsiteFiles(string address, string mediaType)
    {
        using var http = App.CreateHttpClient("web");

        using var response = await http.GetAsync(address);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task WebStatusPageShowsBuildAndStatus()
    {
        using var http = App.CreateHttpClient("web");

        var html = await http.GetStringAsync("/status");

        Assert.Contains("System status", html);
        Assert.Matches(@"data-testid=""build-version""[^>]*>0\.1\.0", html);
        Assert.Matches(@"data-testid=""database-status""[^>]*>Connected<", html);
        Assert.Matches(@"data-testid=""time-zones""[^>]*>(Up to date|Out of date)<", html);
    }

    [Fact]
    public async Task UnknownPageReturnsNotFound()
    {
        using var http = App.CreateHttpClient("web");
        using var response = await http.GetAsync("/no-such-page");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
