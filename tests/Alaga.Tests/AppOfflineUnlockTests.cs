using System.Net.Http.Headers;
using System.Net.Http.Json;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Shared.Classroom;
using Alaga.Web.App;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.7, task 5: the app's tablet against the running site and SQL Server, with its
/// connection switched off and on. Online it keeps the centre's PINs; offline it unlocks against
/// them and keeps each try; back online, the tries reach the server, marked offline, before the
/// session unlocks online; a revoked tablet forgets what it kept. It reads the day and adds
/// nothing to it, so it doesn't touch other tests' data.
/// </summary>
[Collection(AspireAppCollection.Name)]
public sealed class AppOfflineUnlockTests(AspireAppFixture fixture) : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "alaga-offline-unlock-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The device's connection, which the test turns off.</summary>
    private sealed class Connection() : DelegatingHandler(new HttpClientHandler())
    {
        public bool Off { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Off ? throw new HttpRequestException("No connection") : base.SendAsync(request, cancellationToken);
    }

    private sealed record Token(string AccessToken);

    private async Task<(string Credential, Guid TabletId)> RegisteredAsync(HttpClient http)
    {
        var signIn = await http.PostAsJsonAsync(AppEndpoints.Prefix + "/signin", new AppEndpoints.SignInRequest("director@demo.alaga.test", DemoData.Password));
        var director = (await signIn.Content.ReadFromJsonAsync<Token>())!.AccessToken;
        var register = new HttpRequestMessage(HttpMethod.Post, AppEndpoints.Prefix + "/tablets")
        {
            Content = JsonContent.Create(new AppEndpoints.RegisterRequest(DemoData.CentreId, $"App offline unlock {Guid.NewGuid().ToString()[..6]}")),
        };
        register.Headers.Authorization = new AuthenticationHeaderValue("Bearer", director);
        var answer = (await (await http.SendAsync(register)).Content.ReadFromJsonAsync<AppEndpoints.RegisterAnswer>())!;
        return (answer.Credential, answer.TabletId);
    }

    [Fact]
    public async Task OfflineTheTabletUnlocksAgainstItsKeptPins_AndBackOnlineTheTriesReachTheServerFirst()
    {
        var connection = new Connection();
        using var http = new HttpClient(connection) { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        var (credential, tabletId) = await RegisteredAsync(http);
        var copy = new FileClassroomDeviceCopy(folder);
        var tablet = new AppTablet(http, credential, copy, TimeProvider.System);
        var store = new ApiClassroomStore(http, tablet);

        // Online: the lock screen, an unlock, and the day; the tablet keeps the centre's PINs.
        var online = await tablet.LockScreenAsync();
        Assert.Equal((LockScreenState.Online, DemoData.CentreName), (online.State, online.CentreName));
        var liam = online.Staff.Single(s => s.Name == "Liam Fraser");
        Assert.Equal(new UnlockAnswer(true, false, null), await tablet.UnlockAsync(liam.Id, "1357"));
        Assert.Equal(DemoData.CentreId, (await store.LoadDayAsync()).CentreId);
        var kept = (await copy.ReadAsync()).Pins!;
        Assert.Equal(online.Staff.Select(s => s.Id).Order(), kept.Staff.Select(s => s.Id).Order());
        Assert.Equal((DemoData.CentreName, online.TabletName), (kept.CentreName, kept.TabletName));

        // The connection drops and the tablet is locked: Liam unlocks it on the tablet itself.
        tablet.Lock();
        connection.Off = true;
        var offline = await tablet.LockScreenAsync();
        Assert.Equal((LockScreenState.Offline, AppTablet.OfflineNotice), (offline.State, offline.Message));
        Assert.Contains(offline.Staff, s => s.Id == liam.Id);
        Assert.Equal(new UnlockAnswer(false, true, OfflineUnlock.WrongPin), await tablet.UnlockAsync(liam.Id, "0000"));
        Assert.Equal(new UnlockAnswer(true, true, null), await tablet.UnlockAsync(liam.Id, "1357"));
        Assert.True(tablet.IsOfflineSession);
        await Assert.ThrowsAsync<HttpRequestException>(() => store.LoadDayAsync());
        Assert.Equal(2, (await copy.ReadAsync()).Tries.Count);

        // Back online: the next call sends the tries, then unlocks online with the PIN held in memory.
        connection.Off = false;
        Assert.Equal(DemoData.CentreId, (await store.LoadDayAsync()).CentreId);
        Assert.False(tablet.IsOfflineSession);
        Assert.Empty((await copy.ReadAsync()).Tries);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var tries = await db.TabletUnlocks.Where(u => u.TabletId == tabletId).OrderBy(u => u.OccurredAtUtc).ToListAsync();
            Assert.Equal(
                [(TabletUnlockOutcome.Unlocked, false), (TabletUnlockOutcome.WrongPin, true), (TabletUnlockOutcome.Unlocked, true), (TabletUnlockOutcome.Unlocked, false)],
                tries.Select(t => (t.Outcome, t.Offline)));
            Assert.All(tries, t => Assert.Equal(liam.Id, t.StaffMemberId));
        }

        // Revoked: the next lock screen says so, and the tablet forgets the day and the PINs.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.ClassroomTablets.SingleAsync(t => t.Id == tabletId)).RevokedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        tablet.Lock();
        var gone = await tablet.LockScreenAsync();
        Assert.Equal((LockScreenState.Gone, AppEndpoints.UnknownTablet), (gone.State, gone.Message));
        var after = await copy.ReadAsync();
        Assert.Null(after.Pins);
        Assert.Null(after.Day);
        connection.Off = true;
        Assert.Equal(LockScreenState.Unavailable, (await tablet.LockScreenAsync()).State);
    }
}
