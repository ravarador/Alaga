using System.Net;
using System.Net.Http.Json;
using Alaga.Shared.Classroom;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 3: the Android app's screen with the code for parents, against a website that
/// answers as the test says. Against the real one it is in Alaga.Tests (AppShellTests).
/// </summary>
public sealed class AppDoorTests : BunitContext
{
    private static readonly Uri Site = new("https://staging.alaga.test/");

    /// <summary>The website: its lock screen, and a new code at every call.</summary>
    private sealed class FakeSite : HttpMessageHandler
    {
        public bool Offline { get; set; }

        public bool ParentsCheckIn { get; set; } = true;

        public int Codes { get; private set; }

        public List<(string Path, string? Device)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Offline)
            {
                throw new HttpRequestException("No connection");
            }
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add((path, request.Headers.TryGetValues(ApiClassroomStore.DeviceHeader, out var device) ? device.Single() : null));
            return Task.FromResult(path switch
            {
                "/api/app/tablet" => Json(new { centreName = "Prairie Sky Calgary", tabletName = "Front door", staff = new[] { new { id = Guid.NewGuid(), name = "Hannah Weiss" } }, parentsCheckIn = ParentsCheckIn }),
                "/api/app/door" when !ParentsCheckIn => new HttpResponseMessage(HttpStatusCode.NoContent),
                "/api/app/door" => Json(new DoorCode($"CODE-{++Codes:0000}", "staging.alaga.test/door", "M4,4h7v7h-7z", 37)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            });
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }

    /// <summary>A clock that stands still until the test moves it, and rings the timers when it does.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly List<Ringing> timers = [];
        private DateTimeOffset now = new(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Pass(TimeSpan by)
        {
            now += by;
            timers.ToList().ForEach(t => t.Ring());
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Ringing(timers, () => callback(state));
            timers.Add(timer);
            return timer;
        }

        private sealed class Ringing(List<Ringing> timers, Action ring) : ITimer
        {
            public void Ring() => ring();

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => timers.Remove(this);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private readonly FakeSite site = new();
    private readonly ManualTime time = new();
    private readonly List<bool> screenOn = [];
    private readonly AppDevice device;

    public AppDoorTests()
    {
        var secrets = new MemorySecrets { Values = { [AppDevice.SiteKey] = Site.ToString(), [AppDevice.CredentialKey] = "device-credential" } };
        device = new AppDevice(secrets, new MemoryDeviceCopy(), time, address => new HttpClient(site, disposeHandler: false) { BaseAddress = address }, keepScreenOn: screenOn.Add);
        Services.AddSingleton(device);
        Services.AddSingleton<TimeProvider>(time);
    }

    private static string? Typed(IRenderedComponent<AppShell> app) => app.FindAll("[data-testid=door-typed]").SingleOrDefault()?.TextContent;

    private IRenderedComponent<AppShell> AtTheDoor()
    {
        var app = Render<AppShell>();
        app.WaitForElement("[data-testid=open-door]").Click();
        app.WaitForAssertion(() => Assert.Equal("CODE-0001", Typed(app)));
        return app;
    }

    [Fact]
    public void TheCode_IsAskedForAgainAndAgain_WithTheTabletsOwnCredential_AndTheScreenStaysOn()
    {
        var app = AtTheDoor();
        Assert.Equal([true], screenOn);
        Assert.Equal("staging.alaga.test/door", app.Find("[data-testid=door-address]").TextContent);
        Assert.Equal("0 0 37 37", app.Find("[data-testid=door-scan]").GetAttribute("viewBox"));
        // Nobody's name is on it, and nothing that opens the room.
        Assert.DoesNotContain("Hannah", app.Markup, StringComparison.Ordinal);
        Assert.Equal(["Staff: unlock this tablet"], app.FindAll("button").Select(b => b.TextContent));

        time.Pass(DoorCode.RefreshEvery);
        app.WaitForAssertion(() => Assert.Equal("CODE-0002", Typed(app)));
        Assert.All(site.Calls, c => Assert.Equal("device-credential", c.Device));

        app.Find("[data-testid=door-close]").Click();
        app.WaitForAssertion(() => Assert.Equal("Front door", app.Find("[data-testid=tablet-name]").TextContent));
        Assert.Equal([true, false], screenOn);
        time.Pass(DoorCode.RefreshEvery);
        Assert.Equal(2, site.Codes);
    }

    [Fact]
    public void WithoutAConnection_TheLastCodeStaysForAWhile_ThenThePageSaysWhy_UntilItIsBack()
    {
        var app = AtTheDoor();

        site.Offline = true;
        time.Pass(DoorCode.ShownFor);
        Assert.Equal("CODE-0001", Typed(app));
        time.Pass(DoorCode.RefreshEvery);
        app.WaitForAssertion(() => Assert.Equal(
            "There's no connection, so parents can't check in here now. The staff do it on this tablet.", app.Find("[data-testid=door-offline]").TextContent));
        Assert.Null(Typed(app));

        site.Offline = false;
        time.Pass(DoorCode.RefreshEvery);
        app.WaitForAssertion(() => Assert.Equal("CODE-0002", Typed(app)));
        Assert.Empty(app.FindAll("[data-testid=door-offline]"));
    }

    [Fact]
    public void WhenTheCentreStopsUsingIt_TheTabletGoesBackToItsLockScreen_WithoutTheButton()
    {
        var app = AtTheDoor();

        site.ParentsCheckIn = false;
        time.Pass(DoorCode.RefreshEvery);

        app.WaitForAssertion(() => Assert.Equal("Front door", app.Find("[data-testid=tablet-name]").TextContent));
        Assert.Empty(app.FindAll("[data-testid=open-door]"));
        Assert.Equal([true, false], screenOn);
    }

    [Fact]
    public void ACentreThatLeavesItToStaff_AndAnOlderWebsite_ShowNoButton()
    {
        site.ParentsCheckIn = false;
        var app = Render<AppShell>();

        app.WaitForAssertion(() => Assert.Equal("Front door", app.Find("[data-testid=tablet-name]").TextContent));
        Assert.Empty(app.FindAll("[data-testid=open-door]"));
    }

    [Fact]
    public async Task OpeningIt_LocksTheTablet()
    {
        AtTheDoor();

        await Assert.ThrowsAsync<ClassroomLockedException>(() => device.CredentialsAsync());
    }
}
