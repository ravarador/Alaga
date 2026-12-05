using System.Net;
using System.Text.Json;
using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.7, task 6: the app keeps the push ID Firebase gives it, gives it to the website with
/// the device credential, and a push that reaches the open app tells the room screen to load again.
/// The calls against the real site are in Alaga.Tests (AppShellTests).
/// </summary>
public sealed class AppPushTests
{
    private static readonly Uri Site = new("https://staging.alaga.test/");

    private const string PushId = "dGVzdC1maWQ_abc-123:xyz.0";

    private sealed class FakeSite : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

        public List<(HttpMethod Method, string Path, string? Device, string? Bearer, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.Method, request.RequestUri!.AbsolutePath,
                request.Headers.TryGetValues(ApiClassroomStore.DeviceHeader, out var device) ? device.Single() : null,
                request.Headers.Authorization?.Parameter,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return Answer(request);
        }
    }

    private static AppDevice Device(MemorySecrets secrets, FakeSite site) =>
        new(secrets, new MemoryDeviceCopy(), TimeProvider.System, address => new HttpClient(site) { BaseAddress = address });

    private static string? SentPushId(string body) => JsonDocument.Parse(body).RootElement.GetProperty("pushId").GetString();

    [Fact]
    public async Task APushId_IsKept_AndGivenToTheWebsite_WithTheDeviceCredentialOnly()
    {
        var secrets = new MemorySecrets();
        var site = new FakeSite();
        var device = Device(secrets, site);
        await device.RegisterAsync(Site, "device-credential");

        Assert.True(await device.SetPushIdAsync(PushId));

        Assert.Equal(PushId, secrets.Values[AppDevice.PushIdKey]);
        var call = Assert.Single(site.Calls);
        Assert.Equal(HttpMethod.Put, call.Method);
        Assert.Equal("/api/app/push", call.Path);
        Assert.Equal("device-credential", call.Device);
        Assert.Null(call.Bearer); // No unlocked session needed: a locked tablet still gets pushes.
        Assert.Equal(PushId, SentPushId(call.Body!));
    }

    [Fact]
    public async Task BeforeTheTabletIsRegistered_TheIdIsKept_ThenGivenWhenADirectorRegistersIt()
    {
        var secrets = new MemorySecrets();
        var site = new FakeSite();
        var device = Device(secrets, site);

        Assert.False(await device.SetPushIdAsync(PushId));
        Assert.Empty(site.Calls);
        Assert.Equal(PushId, secrets.Values[AppDevice.PushIdKey]);

        await device.RegisterAsync(Site, "new-credential");

        var call = Assert.Single(site.Calls);
        Assert.Equal("/api/app/push", call.Path);
        Assert.Equal("new-credential", call.Device);
        Assert.Equal(PushId, SentPushId(call.Body!));
    }

    [Fact]
    public async Task ATabletRegisteredFromAnEarlierRun_GivesTheIdAtStartUp()
    {
        var secrets = new MemorySecrets
        {
            Values = { [AppDevice.SiteKey] = Site.ToString(), [AppDevice.CredentialKey] = "kept-credential" },
        };
        var site = new FakeSite();
        var device = Device(secrets, site);

        // Firebase calls before the app's first screen has started the device.
        Assert.True(await device.SetPushIdAsync(PushId));

        Assert.Equal("kept-credential", Assert.Single(site.Calls).Device);
    }

    [Fact]
    public async Task ForgettingTheTablet_KeepsThePushId_WhichBelongsToTheInstall()
    {
        var secrets = new MemorySecrets();
        var device = Device(secrets, new FakeSite());
        await device.RegisterAsync(Site, "device-credential");
        await device.SetPushIdAsync(PushId);

        await device.ForgetAsync();

        Assert.Equal(PushId, secrets.Values[AppDevice.PushIdKey]);
    }

    [Fact]
    public async Task NoConnection_OrARefusal_KeepsTheId_AndDoesntThrow()
    {
        var secrets = new MemorySecrets();
        var site = new FakeSite();
        var device = Device(secrets, site);
        await device.RegisterAsync(Site, "device-credential");

        site.Answer = _ => throw new HttpRequestException("No route to host");
        Assert.False(await device.SetPushIdAsync(PushId));
        Assert.Equal(PushId, secrets.Values[AppDevice.PushIdKey]);

        site.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        Assert.False(await device.SetPushIdAsync(PushId));

        site.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadRequest);
        Assert.False(await device.SetPushIdAsync(PushId));

        site.Answer = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        Assert.True(await device.SetPushIdAsync(PushId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyPushId_IsRefused(string? pushId)
    {
        var device = Device(new MemorySecrets(), new FakeSite());

        await Assert.ThrowsAnyAsync<ArgumentException>(() => device.SetPushIdAsync(pushId!));
    }

    [Fact]
    public async Task APushReachingTheOpenApp_TellsTheRoomScreen_UntilItStopsWatching()
    {
        var pushes = new ClassroomPushes();
        var store = new ApiClassroomStore(new HttpClient(new FakeSite()) { BaseAddress = Site },
            new ApiClassroomStore.Credentials("device-credential", "session-token"));
        var watched = new ApiClassroomStore(new HttpClient(new FakeSite()) { BaseAddress = Site },
            Device(new MemorySecrets(), new FakeSite()), pushes);
        var heard = 0;

        using (store.WatchChanges(() => { heard += 100; return Task.CompletedTask; }))
        using (watched.WatchChanges(() => { heard++; return Task.CompletedTask; }))
        {
            Assert.Equal(1, pushes.WatcherCount);
            await pushes.ArrivedAsync();
            await pushes.ArrivedAsync();
        }
        await pushes.ArrivedAsync();

        // A store made without pushes never calls; the watching one heard both, and nothing after it stopped.
        Assert.Equal(2, heard);
        Assert.Equal(0, pushes.WatcherCount);
    }

    [Fact]
    public async Task AWatcherThatFails_DoesntStopTheOthers()
    {
        var pushes = new ClassroomPushes();
        var heard = 0;
        using var failing = pushes.Watch(() => throw new InvalidOperationException("The screen has gone."));
        using var working = pushes.Watch(() => { heard++; return Task.CompletedTask; });

        await pushes.ArrivedAsync();

        Assert.Equal(1, heard);
    }
}
