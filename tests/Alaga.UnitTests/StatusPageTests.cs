using Alaga.Shared;
using Alaga.Shared.Pages;
using Alaga.Shared.Status;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

public class StatusPageTests : BunitContext
{
    private static readonly DateTimeOffset FirstStart = new(2026, 11, 3, 19, 4, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LastStart = new(2026, 11, 4, 13, 15, 0, TimeSpan.Zero);

    [Fact]
    public void ShowsBuildVersion()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1)));

        var page = Render<StatusPage>();

        Assert.Equal("System status", page.Find("h1").TextContent);
        Assert.Equal(BuildVersion.Current, page.Find("[data-testid=build-version]").TextContent);
    }

    [Fact]
    public void LinksBackToTheWebsiteWithAFullPageLoad()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1)));
        Services.AddSingleton(new PublicWebsite("/"));

        var page = Render<StatusPage>();

        var home = page.Find("a[href='/']");
        Assert.Equal($"\u2190 {Product.Name} home", home.TextContent);
        // The website isn't a Blazor page, so Blazor must not handle this link itself.
        Assert.Equal("_top", home.GetAttribute("target"));
    }

    [Fact]
    public void HasNoWebsiteLinkWithoutAWebsite()
    {
        // The mobile app registers no PublicWebsite.
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1)));

        var page = Render<StatusPage>();

        Assert.Empty(page.FindAll(".back a"));
    }

    [Fact]
    public void ShowsApiAndDatabaseConnected()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(3)));

        var page = Render<StatusPage>();

        Assert.Equal("Running", page.Find("[data-testid=api-status]").TextContent);
        Assert.Equal("0.1.0 (125e38c)", page.Find("[data-testid=api-version]").TextContent);
        Assert.Equal("Connected", page.Find("[data-testid=database-status]").TextContent);
        Assert.Equal(
            "Started 3 times since November 3, 2026 at 2:04 PM EST; last started November 4, 2026 at 8:15 AM EST.",
            page.Find("[data-testid=start-count]").TextContent);
    }

    [Fact]
    public void ShowsSingleStartWithoutLastStarted()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1) with
        {
            Database = new DatabaseStatus(true, 1, FirstStart, FirstStart, null),
        }));

        var page = Render<StatusPage>();

        Assert.Equal("Started once since November 3, 2026 at 2:04 PM EST.", page.Find("[data-testid=start-count]").TextContent);
    }

    [Fact]
    public void ShowsDatabaseNotConnected()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(0) with
        {
            Database = new DatabaseStatus(false, 0, null, null, "The database could not be reached."),
        }));

        var page = Render<StatusPage>();

        Assert.Equal("Running", page.Find("[data-testid=api-status]").TextContent);
        Assert.Equal("Not connected", page.Find("[data-testid=database-status]").TextContent);
        Assert.Contains("The database could not be reached.", page.Markup);
    }

    [Fact]
    public void ShowsApiNotReachable()
    {
        Services.AddSingleton<IPlatformStatusClient>(new OfflinePlatformStatusClient());

        var page = Render<StatusPage>();

        Assert.Equal("API not reachable", page.Find("[data-testid=api-status]").TextContent);
        Assert.Contains("not connected to the API yet", page.Markup);
        Assert.Empty(page.FindAll("[data-testid=database-status]"));
    }

    [Fact]
    public void ShowsCheckingWhileTheApiAnswers()
    {
        var pending = new TaskCompletionSource<PlatformStatus>();
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(pending.Task));

        var page = Render<StatusPage>();
        Assert.Equal("Checking the API…", page.Find("[data-testid=status-loading]").TextContent);

        pending.SetResult(ConnectedStatus(2));
        // bUnit's default wait is one second, which a busy two-core CI runner can miss while other
        // test classes run in parallel; the assertion is unchanged, it just gets time to be checked.
        page.WaitForAssertion(
            () => Assert.Equal("Connected", page.Find("[data-testid=database-status]").TextContent),
            TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void ShowsTheUptime_OverTheLastDayAndMonth()
    {
        // Milestone 4.5, task 2.
        var since = new DateTimeOffset(2026, 11, 3, 19, 4, 0, TimeSpan.Zero);
        var last = new DateTimeOffset(2026, 12, 7, 19, 30, 0, TimeSpan.Zero);
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(2) with { Uptime = new UptimeStatus(since, last, 99.93, 99.5) }));

        var page = Render<StatusPage>();

        var uptime = page.Find("[data-testid=uptime]");
        Assert.Equal("99.93% in the last 24 hours, 99.5% in the last 30 days", uptime.TextContent);
        Assert.Contains("state-ok", uptime.ClassName);
        Assert.Equal("Measured each minute since November 3, 2026 at 2:04 PM EST; last up December 7, 2026 at 2:30 PM EST.", page.Find("[data-testid=uptime-measured]").TextContent);
    }

    [Theory]
    [InlineData(100.0, "100% in the last 24 hours, 100% in the last 30 days", "state-ok")]
    [InlineData(99.89, "99.89% in the last 24 hours, 100% in the last 30 days", "state-bad")]
    [InlineData(null, "Not measured yet", "")]
    public void TheUptime_IsGreenFrom99Point9Percent(double? day, string text, string state)
    {
        var uptime = new UptimeStatus(day is null ? null : DateTimeOffset.UtcNow, null, day, day is null ? null : 100.0);
        Assert.Equal(text, StatusPage.UptimeSummary(uptime));
        Assert.Equal(state, StatusPage.UptimeState(uptime));
    }

    [Fact]
    public void AnApiWithoutUptime_ShowsNoUptime()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1)));

        var page = Render<StatusPage>();

        Assert.Empty(page.FindAll("[data-testid=uptime]"));
    }

    [Fact]
    public void AServerWithOldTimeData_SaysSo_AndWhatToDo()
    {
        // Alberta plan, task 1: Ravni's Windows server learns of clock changes from Windows Update.
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1) with { OldTimeZones = ["America/Edmonton", "America/Vancouver"] }));

        var page = Render<StatusPage>();

        var zones = page.Find("[data-testid=time-zones]");
        Assert.Equal("Out of date", zones.TextContent);
        Assert.Contains("state-bad", zones.ClassName);
        Assert.Equal(
            "The server's own data is wrong or missing for America/Edmonton, America/Vancouver. Alaga corrects the times it shows. Install the latest Windows updates on the server, then restart it.",
            page.Find("[data-testid=time-zones-detail]").TextContent);
    }

    [Fact]
    public void ACurrentServer_SaysItsTimeZonesAreUpToDate()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1) with { OldTimeZones = [] }));

        var page = Render<StatusPage>();

        var zones = page.Find("[data-testid=time-zones]");
        Assert.Equal("Up to date", zones.TextContent);
        Assert.Contains("state-ok", zones.ClassName);
    }

    [Fact]
    public void AnApiThatDoesntSay_ShowsNoTimeZones()
    {
        Services.AddSingleton<IPlatformStatusClient>(new FakeStatusClient(ConnectedStatus(1)));

        var page = Render<StatusPage>();

        Assert.Empty(page.FindAll("[data-testid=time-zones]"));
    }

    private static PlatformStatus ConnectedStatus(int starts) => new(
        "0.1.0+125e38c0a1b2",
        "Development",
        new DatabaseStatus(true, starts, starts > 0 ? FirstStart : null, starts > 0 ? LastStart : null, null));

    private sealed class FakeStatusClient(Task<PlatformStatus> result) : IPlatformStatusClient
    {
        public FakeStatusClient(PlatformStatus status) : this(Task.FromResult(status)) { }

        public Task<PlatformStatus> GetStatusAsync(CancellationToken cancellationToken = default) => result;
    }
}
