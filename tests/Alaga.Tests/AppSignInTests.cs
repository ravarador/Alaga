using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.App;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.7, task 2: the Android app's sign-in and device credential, against the running site
/// and SQL Server (docs/design/app-sign-in.md). A director signs in on the tablet, chooses the
/// centre and registers it; the tablet's credential shows its lock screen; a PIN unlocks it for a
/// session, with the web's lockouts; a revoked tablet stops at once. The director's token and the
/// tablet's session token can't stand in for each other, and the answers are JSON, not web pages.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AppSignInTests(AspireAppFixture fixture)
{
    private const string DirectorEmail = "director@demo.alaga.test";
    private const string EducatorEmail = "educator@demo.alaga.test";
    private const string ParentEmail = "parent@demo.alaga.test";

    private sealed record Token(string TokenType, string AccessToken, long ExpiresIn);

    private HttpClient Client() => new() { BaseAddress = fixture.App.GetEndpoint("web", "https") };

    private static HttpRequestMessage Request(HttpMethod method, string path, string? bearer = null, string? device = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, AppEndpoints.Prefix + path);
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }
        if (device is not null)
        {
            request.Headers.Add(AppEndpoints.DeviceHeader, device);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        return request;
    }

    private static async Task<string> MessageOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<AppEndpoints.Problem>())!.Message;

    private async Task<string> SignedInAsync(HttpClient http, string email, string? password = null)
    {
        var response = await http.SendAsync(Request(HttpMethod.Post, "/signin", body: new AppEndpoints.SignInRequest(email, password ?? DemoData.Password)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = (await response.Content.ReadFromJsonAsync<Token>())!;
        Assert.Equal("Bearer", token.TokenType);
        Assert.Equal((long)AppEndpoints.DirectorTokenLength.TotalSeconds, token.ExpiresIn);
        return token.AccessToken;
    }

    private async Task<(string Credential, Guid TabletId)> RegisteredAsync(HttpClient http, string name)
    {
        var director = await SignedInAsync(http, DirectorEmail);
        var registered = await http.SendAsync(Request(HttpMethod.Post, "/tablets", director, body: new AppEndpoints.RegisterRequest(DemoData.CentreId, name)));
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var answer = (await registered.Content.ReadFromJsonAsync<AppEndpoints.RegisterAnswer>())!;
        return (answer.Credential, answer.TabletId);
    }

    [Fact]
    public async Task ADirectorRegistersTheTablet_StaffUnlockItWithTheirPin_AndRevokingItStopsItAtOnce()
    {
        using var http = Client();
        var director = await SignedInAsync(http, DirectorEmail);

        var centres = await http.SendAsync(Request(HttpMethod.Get, "/centres", director));
        Assert.Equal(HttpStatusCode.OK, centres.StatusCode);
        Assert.Contains(new AppEndpoints.CentreAnswer(DemoData.CentreId, DemoData.CentreName),
            (await centres.Content.ReadFromJsonAsync<List<AppEndpoints.CentreAnswer>>())!);

        // A name is needed, as on the web.
        var unnamed = await http.SendAsync(Request(HttpMethod.Post, "/tablets", director, body: new AppEndpoints.RegisterRequest(DemoData.CentreId, " ")));
        Assert.Equal(HttpStatusCode.BadRequest, unnamed.StatusCode);
        Assert.StartsWith("Give the tablet a name", await MessageOf(unnamed));

        var name = $"App tablet {Guid.NewGuid().ToString()[..6]}";
        var registered = await http.SendAsync(Request(HttpMethod.Post, "/tablets", director, body: new AppEndpoints.RegisterRequest(DemoData.CentreId, name)));
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var (credential, tabletId) = (await registered.Content.ReadFromJsonAsync<AppEndpoints.RegisterAnswer>())!;

        // The server keeps the hash only, with who registered it, and the audit log has it.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var tablet = await db.ClassroomTablets.SingleAsync(t => t.Id == tabletId);
            Assert.Equal(name, tablet.Name);
            Assert.Equal(DemoData.CentreId, tablet.CentreId);
            Assert.NotNull(tablet.RegisteredByUserId);
            Assert.DoesNotContain(Convert.ToBase64String(tablet.SecretHash), credential);
            Assert.True(await db.AuditLog.AnyAsync(e => e.EntityType == nameof(ClassroomTablet) && e.EntityId == tabletId.ToString()));
        }

        // The lock screen: the centre and who can unlock it.
        var lockScreen = await http.SendAsync(Request(HttpMethod.Get, "/tablet", device: credential));
        Assert.Equal(HttpStatusCode.OK, lockScreen.StatusCode);
        var tabletAnswer = (await lockScreen.Content.ReadFromJsonAsync<AppEndpoints.TabletAnswer>())!;
        Assert.Equal(DemoData.CentreName, tabletAnswer.CentreName);
        Assert.Equal(name, tabletAnswer.TabletName);
        var liam = Assert.Single(tabletAnswer.Staff, s => s.Name == "Liam Fraser");

        var wrong = await http.SendAsync(Request(HttpMethod.Post, "/unlock", device: credential, body: new AppEndpoints.UnlockRequest(liam.Id, "0000")));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("That PIN isn't right. Try again.", await MessageOf(wrong));

        var unlocked = await http.SendAsync(Request(HttpMethod.Post, "/unlock", device: credential, body: new AppEndpoints.UnlockRequest(liam.Id, "1357")));
        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
        var session = (await unlocked.Content.ReadFromJsonAsync<Token>())!;
        Assert.Equal((long)Alaga.Web.Tablets.TabletAuthentication.SessionLength.TotalSeconds, session.ExpiresIn);

        var me = await http.SendAsync(Request(HttpMethod.Get, "/session", session.AccessToken, credential));
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(new AppEndpoints.SessionAnswer("Liam Fraser", name, DemoData.CentreName), await me.Content.ReadFromJsonAsync<AppEndpoints.SessionAnswer>());

        // The session goes with its own tablet's credential only.
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/session", session.AccessToken))).StatusCode);
        var (otherCredential, _) = await RegisteredAsync(http, name + " (other)");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/session", session.AccessToken, otherCredential))).StatusCode);

        // Revoked: the session and the lock screen stop at once.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var tablet = await db.ClassroomTablets.SingleAsync(t => t.Id == tabletId);
            tablet.RevokedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        var revokedSession = await http.SendAsync(Request(HttpMethod.Get, "/session", session.AccessToken, credential));
        Assert.Equal(HttpStatusCode.Unauthorized, revokedSession.StatusCode);
        Assert.Equal(AppEndpoints.UnknownTablet, await MessageOf(revokedSession));
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/tablet", device: credential))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await http.SendAsync(Request(HttpMethod.Post, "/unlock", device: credential, body: new AppEndpoints.UnlockRequest(liam.Id, "1357")))).StatusCode);
    }

    [Fact]
    public async Task TheAppGetsThePinsOnlyInASession_AndSendsItsOfflineTriesWithItsCredential()
    {
        // Task 5: what the app keeps to unlock with no connection, and what it sends back.
        using var http = Client();
        var (credential, tabletId) = await RegisteredAsync(http, $"App offline {Guid.NewGuid().ToString()[..6]}");
        var director = await SignedInAsync(http, DirectorEmail);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/pins", device: credential))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/pins", director, credential))).StatusCode);

        var lockScreen = (await (await http.SendAsync(Request(HttpMethod.Get, "/tablet", device: credential))).Content.ReadFromJsonAsync<AppEndpoints.TabletAnswer>())!;
        var liam = lockScreen.Staff.Single(s => s.Name == "Liam Fraser");
        var unlocked = await http.SendAsync(Request(HttpMethod.Post, "/unlock", device: credential, body: new AppEndpoints.UnlockRequest(liam.Id, "1357")));
        var session = (await unlocked.Content.ReadFromJsonAsync<Token>())!.AccessToken;

        var before = DateTimeOffset.UtcNow;
        var pins = await http.SendAsync(Request(HttpMethod.Get, "/pins", session, credential));
        Assert.Equal(HttpStatusCode.OK, pins.StatusCode);
        var answer = (await pins.Content.ReadFromJsonAsync<AppEndpoints.PinsAnswer>())!;
        Assert.InRange(answer.IssuedAtUtc, before.AddSeconds(-5), DateTimeOffset.UtcNow.AddSeconds(5));
        // Everyone on the lock screen, each with a hash that checks their PIN.
        Assert.Equal(lockScreen.Staff.Select(s => s.Id).Order(), answer.Staff.Select(s => s.Id).Order());
        var liamsPin = answer.Staff.Single(s => s.Id == liam.Id);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<StaffMember>().VerifyHashedPassword(new StaffMember { FullName = "Liam Fraser" }, liamsPin.PinHash, "1357"));
        Assert.Equal(new Alaga.Ratios.PinTry(TabletUnlockOutcome.Unlocked, liamsPin.Tries.Single().AtUtc, false), liamsPin.Tries.Single());

        // An offline try needs only the tablet's credential: after an offline unlock there is no session yet.
        var offlineTry = new Alaga.Web.Tablets.OfflineTry(Guid.NewGuid(), liam.Id, TabletUnlockOutcome.WrongPin, DateTimeOffset.UtcNow.AddSeconds(-30));
        var noCredential = await http.SendAsync(Request(HttpMethod.Post, "/unlocks", body: new[] { offlineTry }));
        Assert.Equal(HttpStatusCode.Unauthorized, noCredential.StatusCode);
        Assert.Equal(AppEndpoints.UnknownTablet, await MessageOf(noCredential));
        var sent = await http.SendAsync(Request(HttpMethod.Post, "/unlocks", device: credential, body: new[] { offlineTry }));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var result = (await sent.Content.ReadFromJsonAsync<Alaga.Web.Tablets.OfflineTriesResult>())!;
        Assert.Equal((1, 0, 0), (result.Recorded, result.AlreadyRecorded, result.Refused.Count));
        var tooMany = await http.SendAsync(Request(HttpMethod.Post, "/unlocks", device: credential,
            body: Enumerable.Range(0, 201).Select(_ => offlineTry with { Id = Guid.NewGuid() }).ToList()));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal("Send at most 200 tries at a time.", await MessageOf(tooMany));

        // The next copy has it, marked as made offline.
        var after = (await (await http.SendAsync(Request(HttpMethod.Get, "/pins", session, credential))).Content.ReadFromJsonAsync<AppEndpoints.PinsAnswer>())!;
        Assert.Contains(after.Staff.Single(s => s.Id == liam.Id).Tries, t => t is { Outcome: TabletUnlockOutcome.WrongPin, Offline: true });

        // A revoked tablet gets neither.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.ClassroomTablets.SingleAsync(t => t.Id == tabletId)).RevokedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/pins", session, credential))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await http.SendAsync(Request(HttpMethod.Post, "/unlocks", device: credential, body: new[] { offlineTry with { Id = Guid.NewGuid() } }))).StatusCode);
    }

    [Fact]
    public async Task OnlyADirectorRegistersATablet_AndTheTwoTokensCantStandInForEachOther()
    {
        using var http = Client();

        var wrongPassword = await http.SendAsync(Request(HttpMethod.Post, "/signin", body: new AppEndpoints.SignInRequest(DirectorEmail, "not the password")));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(AppEndpoints.WrongPassword, await MessageOf(wrongPassword));
        // An unknown email gets the same answer, so the app can't be used to find accounts.
        var unknown = await http.SendAsync(Request(HttpMethod.Post, "/signin", body: new AppEndpoints.SignInRequest("nobody@demo.alaga.test", "whatever")));
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(AppEndpoints.WrongPassword, await MessageOf(unknown));

        // An educator and a parent can sign in, but can't register a tablet.
        foreach (var email in new[] { EducatorEmail, ParentEmail })
        {
            var token = await SignedInAsync(http, email);
            var centres = await http.SendAsync(Request(HttpMethod.Get, "/centres", token));
            Assert.Equal(HttpStatusCode.Forbidden, centres.StatusCode);
            Assert.Equal("Only a director can register a classroom tablet.", await MessageOf(centres));
            var register = await http.SendAsync(Request(HttpMethod.Post, "/tablets", token, body: new AppEndpoints.RegisterRequest(DemoData.CentreId, "Not mine")));
            Assert.Equal(HttpStatusCode.Forbidden, register.StatusCode);
        }

        // Another organisation's owner can't register one at this centre: row-level security hides it.
        var otherOwner = await SignedInAsync(http, "owner@maple.alaga.test");
        var notTheirs = $"Not theirs {Guid.NewGuid().ToString()[..6]}";
        var theirs = await http.SendAsync(Request(HttpMethod.Post, "/tablets", otherOwner, body: new AppEndpoints.RegisterRequest(DemoData.CentreId, notTheirs)));
        Assert.Equal(HttpStatusCode.BadRequest, theirs.StatusCode);
        Assert.Equal("Centre not found.", await MessageOf(theirs));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            Assert.False(await db.ClassroomTablets.AnyAsync(t => t.Name == notTheirs));
        }

        var (credential, _) = await RegisteredAsync(http, $"App tokens {Guid.NewGuid().ToString()[..6]}");
        var staff = (await (await http.SendAsync(Request(HttpMethod.Get, "/tablet", device: credential))).Content.ReadFromJsonAsync<AppEndpoints.TabletAnswer>())!.Staff;
        var unlocked = await http.SendAsync(Request(HttpMethod.Post, "/unlock", device: credential,
            body: new AppEndpoints.UnlockRequest(staff.Single(s => s.Name == "Liam Fraser").Id, "1357")));
        var session = (await unlocked.Content.ReadFromJsonAsync<Token>())!.AccessToken;
        var director = await SignedInAsync(http, DirectorEmail);

        // The director's token isn't a tablet session, and a tablet session can't register tablets:
        // each scheme can't even read the other's tokens.
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/session", director, credential))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/centres", session))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/centres"))).StatusCode);
        // Neither opens an office page, which takes the cookie sign-in.
        using var noRedirects = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        foreach (var token in new[] { director, session })
        {
            var office = new HttpRequestMessage(HttpMethod.Get, "/app/children");
            office.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var answer = await noRedirects.SendAsync(office);
            Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
            Assert.Contains("/signin", answer.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        // A refused call is answered in JSON or with nothing, never with the site's HTML page.
        var refused = await http.SendAsync(Request(HttpMethod.Get, "/centres"));
        Assert.NotEqual("text/html", refused.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Request(HttpMethod.Get, "/tablet", device: "not a credential"))).StatusCode);
    }

    [Fact]
    public async Task FiveWrongPasswords_LockTheAccount_AsOnTheWeb()
    {
        // Its own account, so the demo accounts aren't locked for the other tests.
        var email = $"{Guid.NewGuid():N}@lockout.alaga.test";
        var user = new AlagaUser
        {
            Id = Guid.NewGuid(), UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email,
            NormalizedEmail = email.ToUpperInvariant(), DisplayName = "Lockout Test", SecurityStamp = Guid.NewGuid().ToString(),
            LockoutEnabled = true, CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        user.PasswordHash = new PasswordHasher<AlagaUser>().HashPassword(user, "the right password");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        using var http = Client();
        for (var i = 0; i < Alaga.Web.Identity.SignInRules.MaxFailedAttempts; i++)
        {
            var wrong = await http.SendAsync(Request(HttpMethod.Post, "/signin", body: new AppEndpoints.SignInRequest(email, "wrong")));
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }
        var locked = await http.SendAsync(Request(HttpMethod.Post, "/signin", body: new AppEndpoints.SignInRequest(email, "the right password")));
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal(Alaga.Web.Identity.SignInRules.LockedOutMessage, await MessageOf(locked));
    }
}
