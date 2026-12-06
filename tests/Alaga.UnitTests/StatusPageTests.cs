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
