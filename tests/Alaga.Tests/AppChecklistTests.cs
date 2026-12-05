using System.Net.Http.Headers;
using System.Net.Http.Json;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.App;
using Bunit;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.7, task 8: the 1.7 checklist's "Turn Wi-Fi off, log 3 entries, turn it back on; all 3
/// sync with their original times", without a device. The app's room screen from
/// <c>Alaga.Shared</c> runs in bUnit over the app's own store and tablet session, against the
/// running site and SQL Server, with the connection switched off and on, and the app closed and
/// opened again while offline. It uses Jordan Lee and Noah Tremblay in Little Explorers at the real
/// time, whom no other test uses then: Jordan signs in, Noah is marked absent, Jordan signs out.
/// </summary>
[Collection(AspireAppCollection.Name)]
public sealed class AppChecklistTests(AspireAppFixture fixture) : BunitContext
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>The device's connection, which the test turns off.</summary>
    private sealed class Connection() : DelegatingHandler(new HttpClientHandler())
    {
        public bool Off { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Off ? throw new HttpRequestException("No connection") : base.SendAsync(request, cancellationToken);
    }

    private sealed record Token(string AccessToken);

    /// <summary>
    /// Opens a room's tab. The screen redraws on its own as it tries to send, which can replace the
    /// tab between finding it and clicking it, so this clicks until the tab shows as open.
    /// </summary>
    private static void ShowRoom(IRenderedComponent<RoomScreen> screen, string name) =>
        screen.WaitForAssertion(() =>
        {
            AngleSharp.Dom.IElement Tab() => screen.FindAll("[data-testid=room-tab]").Single(t => t.TextContent.Contains(name, StringComparison.Ordinal));
            if (Tab().GetAttribute("aria-pressed") != "true")
            {
                Tab().Click();
            }
            Assert.Equal("true", Tab().GetAttribute("aria-pressed"));
        }, Patience);

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<RoomScreen> screen, string text) =>
        screen.FindAll("button").Single(b => b.TextContent.Trim() == text);

    [Fact]
    public async Task WiFiOff_ThreeEntries_WiFiOn_AllThreeSyncWithTheirOriginalTimes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "alaga-app-checklist-" + Guid.NewGuid().ToString("N"));
        var connection = new Connection();
        using var http = new HttpClient(connection) { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        try
        {
            // A director registers the app tablet, and Jordan unlocks it.
            var signIn = await http.PostAsJsonAsync(AppEndpoints.Prefix + "/signin", new AppEndpoints.SignInRequest("director@demo.alaga.test", DemoData.Password));
            var register = new HttpRequestMessage(HttpMethod.Post, AppEndpoints.Prefix + "/tablets")
            {
                Content = JsonContent.Create(new AppEndpoints.RegisterRequest(DemoData.CentreId, $"App checklist {Guid.NewGuid().ToString()[..6]}")),
            };
            register.Headers.Authorization = new AuthenticationHeaderValue("Bearer", (await signIn.Content.ReadFromJsonAsync<Token>())!.AccessToken);
            var credential = (await (await http.SendAsync(register)).Content.ReadFromJsonAsync<AppEndpoints.RegisterAnswer>())!.Credential;
            var copy = new FileClassroomDeviceCopy(folder);
            var tablet = new AppTablet(http, credential, copy, TimeProvider.System);
            var jordan = (await tablet.LockScreenAsync()).Staff.Single(s => s.Name == "Jordan Lee");
            Assert.True((await tablet.UnlockAsync(jordan.Id, "3690")).Unlocked);

            Services.AddSingleton<IClassroomStore>(new ApiClassroomStore(http, tablet));
            Services.AddSingleton(TimeProvider.System);
            Services.AddSingleton<IClassroomDeviceCopy>(copy);
            var screen = Render<RoomScreen>();
            screen.WaitForAssertion(() => Assert.NotEmpty(screen.FindAll("[data-testid=room-tab]")), Patience);
            ShowRoom(screen, "Little Explorers");

            // Wi-Fi off: three entries.
            connection.Off = true;
            Assert.Equal(jordan.Id.ToString(), screen.Find("#staff-sign-in").GetAttribute("value"));
            Button(screen, "Sign in to Little Explorers").Click();
            screen.Find("input[aria-label='Select Noah Tremblay']").Change(true);
            Button(screen, "Mark selected absent").Click();
            screen.WaitForAssertion(() => screen.Find("button[aria-label='Sign out Jordan Lee']").Click(), Patience);
            screen.WaitForAssertion(() => Assert.Contains("ratio based on this tablet only", screen.Find("[data-testid=ratio-offline]").TextContent, StringComparison.Ordinal), Patience);
            var queued = await WaitForAsync(async () => (await copy.ReadAsync()).Queue is { Count: 3 } queue ? queue : null);
            Assert.Equal([AttendanceKind.StaffSignedIn, AttendanceKind.ChildAbsent, AttendanceKind.StaffSignedOut], queued.Select(q => q.Entry!.Kind));

            // The app is closed and opened again, still offline: the entries are still there.
            await DisposeComponentsAsync();
            screen = Render<RoomScreen>();
            screen.WaitForAssertion(() => Assert.NotNull(screen.Find("[data-testid=ratio-offline]")), Patience);
            ShowRoom(screen, "Little Explorers");
            Assert.Contains("Absent today", screen.FindAll("[data-testid=child-row]").Single(r => r.TextContent.Contains("Noah Tremblay", StringComparison.Ordinal)).TextContent, StringComparison.Ordinal);
            await Task.Delay(TimeSpan.FromSeconds(2));

            // Wi-Fi on: all three reach the server, in order, with the times they were made.
            connection.Off = false;
            await WaitForAsync(async () => (await copy.ReadAsync()).Queue.Count == 0 ? "sent" : null);
            screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=ratio-offline]")), Patience);

            await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
            var ids = queued.Select(q => q.Entry!.Id).ToList();
            var stored = await db.AttendanceEvents.Where(e => ids.Contains(e.Id)).ToListAsync();
            Assert.Equal(queued.Select(q => (q.Entry!.Kind, q.Entry.OccurredAtUtc)), ids.Select(id => stored.Single(e => e.Id == id)).Select(e => (e.Kind, e.OccurredAtUtc)));
            Assert.All(stored, e => Assert.True(e.ReceivedAtUtc - e.OccurredAtUtc >= TimeSpan.FromSeconds(2), $"{e.Kind} was received {e.ReceivedAtUtc - e.OccurredAtUtc} after it was made."));
            Assert.All(stored, e => Assert.Equal(jordan.Id, e.RecordedByStaffMemberId));
            Assert.Equal(DemoData.Noah.Id, stored.Single(e => e.Kind == AttendanceKind.ChildAbsent).ChildId);
        }
        finally
        {
            await DisposeComponentsAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private static async Task<T> WaitForAsync<T>(Func<Task<T?>> check)
        where T : class
    {
        var until = DateTimeOffset.UtcNow + Patience;
        while (true)
        {
            if (await check() is { } found)
            {
                return found;
            }
            if (DateTimeOffset.UtcNow > until)
            {
                throw new TimeoutException("The device copy didn't get there in time.");
            }
            await Task.Delay(200);
        }
    }
}
