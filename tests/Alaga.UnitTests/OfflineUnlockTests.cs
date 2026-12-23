using System.Net;
using System.Net.Http.Json;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.App;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.7, task 5: unlocking the app's tablet with no connection, against the PIN hashes the
/// server made, with the same lockout, and what the tablet keeps expiring after 24 hours.
/// </summary>
public class OfflineUnlockTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);
    private static readonly Guid Liam = Guid.NewGuid();
    private static readonly Guid Grace = Guid.NewGuid();
    private static readonly PasswordHasher<StaffMember> ServerHasher = new();
    private static readonly StaffMember LiamMember = new() { Id = Liam, FullName = "Liam Fraser" };

    private static KeptPins Pins(params PinTry[] liamsTries) => new(
        Now.AddHours(-1),
        [new KeptPin(Liam, "Liam Fraser", ServerHasher.HashPassword(LiamMember, "1357"), liamsTries),
         new KeptPin(Grace, "Grace Mensah", ServerHasher.HashPassword(LiamMember, "2580"), [])],
        "Sunrise Main Street", "Busy Bees tablet");

    private static OfflineCheck Check(KeptPins pins, string? pin, IReadOnlyList<LocalTry>? unsent = null, DateTimeOffset? at = null, Guid? who = null) =>
        OfflineUnlock.Check(pins, unsent ?? [], who ?? Liam, pin, at ?? Now, new IdentityPinVerifier());

    [Fact]
    public void TheServersHash_ChecksThePin_OnTheTablet_WhateverTheHashersSettingsWere()
    {
        var verifier = new IdentityPinVerifier();
        Assert.True(verifier.Verify(ServerHasher.HashPassword(LiamMember, "1357"), "1357"));
        Assert.False(verifier.Verify(ServerHasher.HashPassword(LiamMember, "1357"), "1358"));

        // A PIN set when the server used other settings still checks: the hash carries them.
        var older = new PasswordHasher<StaffMember>(Options.Create(new PasswordHasherOptions { IterationCount = 10_000 }));
        Assert.True(verifier.Verify(older.HashPassword(LiamMember, "024680"), "024680"));
        var v2 = new PasswordHasher<StaffMember>(Options.Create(new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2 }));
        Assert.True(verifier.Verify(v2.HashPassword(LiamMember, "2468"), "2468"));
    }

    [Fact]
    public void TheRightPin_Unlocks_AndAWrongOneDoesnt_EachATryToSendLater()
    {
        var right = Check(Pins(), "1357");
        Assert.Equal(OfflineUnlockOutcome.Unlocked, right.Outcome);
        Assert.Equal((Liam, TabletUnlockOutcome.Unlocked, Now), (right.Try!.StaffMemberId, right.Try.Outcome, right.Try.OccurredAtUtc));

        var wrong = Check(Pins(), "2580");
        Assert.Equal((OfflineUnlockOutcome.WrongPin, OfflineUnlock.WrongPin, TabletUnlockOutcome.WrongPin), (wrong.Outcome, wrong.Message, wrong.Try!.Outcome));
        // Not a PIN at all counts as a wrong one, as online.
        Assert.Equal(TabletUnlockOutcome.WrongPin, Check(Pins(), "12")!.Try!.Outcome);
        Assert.Equal(TabletUnlockOutcome.WrongPin, Check(Pins(), null)!.Try!.Outcome);
    }

    [Fact]
    public void TheLockout_CountsTheServersTriesAndTheTablets_AndEndsAfter15Minutes()
    {
        // Two wrong PINs online this morning, two on the tablet since: the fifth locks.
        var pins = Pins(new PinTry(TabletUnlockOutcome.WrongPin, Now.AddMinutes(-4)), new PinTry(TabletUnlockOutcome.WrongPin, Now.AddMinutes(-3)));
        List<LocalTry> unsent = [new(Guid.NewGuid(), Liam, TabletUnlockOutcome.WrongPin, Now.AddMinutes(-2)), new(Guid.NewGuid(), Liam, TabletUnlockOutcome.WrongPin, Now.AddMinutes(-1))];

        var fifth = Check(pins, "0000", unsent);
        Assert.Equal((OfflineUnlockOutcome.LockedOut, "Too many wrong PINs. You can't unlock this tablet for 15 minutes."), (fifth.Outcome, fifth.Message));
        unsent.Add(fifth.Try!);

        // Even the right PIN isn't checked while locked out, and the try says so.
        var locked = Check(pins, "1357", unsent, Now.AddMinutes(14));
        Assert.Equal((OfflineUnlockOutcome.LockedOut, TabletUnlockOutcome.WhileLockedOut), (locked.Outcome, locked.Try!.Outcome));
        Assert.Equal(OfflineUnlockOutcome.Unlocked, Check(pins, "1357", unsent, Now.AddMinutes(15)).Outcome);
        // Someone else isn't locked out by Liam's tries.
        Assert.Equal(OfflineUnlockOutcome.Unlocked, Check(pins, "2580", unsent, who: Grace).Outcome);
    }

    [Fact]
    public void AnUnlockOnTheTablet_EndsItsRunOfWrongPins_There()
    {
        List<LocalTry> unsent =
        [
            .. Enumerable.Range(0, 4).Select(i => new LocalTry(Guid.NewGuid(), Liam, TabletUnlockOutcome.WrongPin, Now.AddMinutes(-10 + i))),
            new(Guid.NewGuid(), Liam, TabletUnlockOutcome.Unlocked, Now.AddMinutes(-5)),
        ];

        Assert.Equal(OfflineUnlockOutcome.WrongPin, Check(Pins(), "0000", unsent).Outcome);
    }

    [Fact]
    public void WhatTheTabletKept_ExpiresAfter24Hours_OrWhenItsClockWentBack()
    {
        var pins = Pins();
        Assert.Equal(OfflineUnlockOutcome.Unlocked, Check(pins, "1357", at: pins.IssuedAtUtc.AddHours(24)).Outcome);

        var late = Check(pins, "1357", at: pins.IssuedAtUtc.AddHours(24).AddMinutes(1));
        Assert.Equal((OfflineUnlockOutcome.Expired, OfflineUnlock.Expired, (LocalTry?)null), (late.Outcome, late.Message, late.Try));
        Assert.Equal(OfflineUnlockOutcome.Expired, Check(pins, "1357", at: pins.IssuedAtUtc.AddMinutes(-6)).Outcome);
        Assert.Equal(OfflineUnlockOutcome.Unlocked, Check(pins, "1357", at: pins.IssuedAtUtc.AddMinutes(-4)).Outcome);
    }

    [Fact]
    public void SomeoneWhosePinIsntKept_IsAskedToChooseTheirName_AndNoTryIsKept()
    {
        var check = Check(Pins(), "1357", who: Guid.NewGuid());

        Assert.Equal((OfflineUnlockOutcome.UnknownStaff, OfflineUnlock.ChooseYourName, (LocalTry?)null), (check.Outcome, check.Message, check.Try));
    }

    [Fact]
    public void TheAppsWordsForAnUnknownTablet_AreTheWebsites() =>
        Assert.Equal(AppEndpoints.UnknownTablet, ApiClassroomStore.UnknownTablet);

    // ---- AppTablet with a connection the test turns off ----

    /// <summary>Answers as the test says, or fails as if there were no connection.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public bool Offline { get; set; }

        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        public List<string> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Offline)
            {
                throw new HttpRequestException("No connection");
            }
            Calls.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            return Task.FromResult(Answer(request));
        }
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static (AppTablet Tablet, FakeServer Server, MemoryDeviceCopy Copy, ManualTime Time) NewTablet(KeptPins? pins = null)
    {
        var server = new FakeServer();
        var copy = new MemoryDeviceCopy { Pins = pins };
        var time = new ManualTime(Now);
        var http = new HttpClient(server) { BaseAddress = new Uri("https://alaga.test") };
        return (new AppTablet(http, "device-credential", copy, time), server, copy, time);
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    [Fact]
    public async Task Offline_TheLockScreenShowsTheKeptPeople_UntilWhatItKeptExpires()
    {
        var (tablet, server, copy, time) = NewTablet(Pins());
        server.Offline = true;

        var screen = await tablet.LockScreenAsync();
        Assert.Equal((LockScreenState.Offline, "Sunrise Main Street", "Busy Bees tablet", AppTablet.OfflineNotice),
            (screen.State, screen.CentreName, screen.TabletName, screen.Message));
        Assert.Equal(["Grace Mensah", "Liam Fraser"], screen.Staff.Select(s => s.Name));

        time.Now = copy.Pins!.IssuedAtUtc.AddHours(25);
        var expired = await tablet.LockScreenAsync();
        Assert.Equal((LockScreenState.Unavailable, OfflineUnlock.Expired), (expired.State, expired.Message));
        Assert.Equal(1, copy.Forgotten);
        Assert.Null(copy.Pins);
        Assert.Equal((LockScreenState.Unavailable, AppTablet.NothingKept), ((await tablet.LockScreenAsync()).State, (await tablet.LockScreenAsync()).Message));
    }

    [Fact]
    public async Task AnOfflineSession_UnlocksOnlineWithThePinHeldInMemory_AtTheFirstCallThatReachesTheServer()
    {
        var (tablet, server, copy, _) = NewTablet(Pins());
        server.Offline = true;

        Assert.Equal(new UnlockAnswer(false, true, OfflineUnlock.WrongPin), await tablet.UnlockAsync(Liam, "0000"));
        Assert.Equal(new UnlockAnswer(true, true, null), await tablet.UnlockAsync(Liam, "1357"));
        Assert.True(tablet.IsOfflineSession);
        Assert.Equal([TabletUnlockOutcome.WrongPin, TabletUnlockOutcome.Unlocked], copy.Tries.Select(t => t.Outcome));
        // Still offline: a classroom call can't get credentials, and the room screen keeps its entries.
        await Assert.ThrowsAsync<HttpRequestException>(() => tablet.CredentialsAsync());

        server.Offline = false;
        string? unlockedWith = null;
        server.Answer = request => request.RequestUri!.AbsolutePath switch
        {
            "/api/app/unlocks" => Json(new { recorded = 2, alreadyRecorded = 0, refused = Array.Empty<Guid>() }),
            "/api/app/unlock" => Answer(request),
            "/api/app/pins" => Json(new { issuedAtUtc = Now, staff = copy.Pins!.Staff }),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        HttpResponseMessage Answer(HttpRequestMessage request)
        {
            unlockedWith = request.Content!.ReadAsStringAsync().Result;
            return Json(new { tokenType = "Bearer", accessToken = "session-token", expiresIn = 43200 });
        }

        var credentials = await tablet.CredentialsAsync();

        Assert.Equal(new ApiClassroomStore.Credentials("device-credential", "session-token"), credentials);
        // The tries went first, then the online unlock, then a fresh copy of the PINs.
        Assert.Equal(["POST /api/app/unlocks", "POST /api/app/unlock", "GET /api/app/pins"], server.Calls);
        Assert.Contains("\"pin\":\"1357\"", unlockedWith, StringComparison.Ordinal);
        Assert.False(tablet.IsOfflineSession);
        Assert.Empty(copy.Tries);
        Assert.Equal(2, copy.Pins!.Staff.Single(s => s.Id == Liam).Tries.Count(t => t.Offline));

        // Once online, the session's token is used as it is.
        server.Calls.Clear();
        Assert.Equal(credentials, await tablet.CredentialsAsync());
        Assert.Empty(server.Calls);
    }

    [Fact]
    public async Task AfterAnOfflineUnlock_TheKeptDayNamesWhoUnlockedTheTabletNow()
    {
        var (tablet, server, copy, _) = NewTablet(Pins());
        // Grace's day, as the tablet kept it when she had a connection.
        copy.Day = new ClassroomDay(
            Guid.NewGuid(), "Sunrise Main Street", new DateOnly(2026, 12, 4), "America/Toronto", new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)),
            [], [], [], GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015), Grace, []);
        copy.LoadedAtUtc = Now.AddMinutes(-30);
        server.Offline = true;

        await tablet.UnlockAsync(Liam, "0000");
        Assert.Equal(Grace, copy.Day.UnlockedBy);

        // The screen opens with this day, so it offers Liam's name, and asks him to read the children's plans.
        await tablet.UnlockAsync(Liam, "1357");
        Assert.Equal((Liam, Now.AddMinutes(-30)), (copy.Day.UnlockedBy!.Value, copy.LoadedAtUtc!.Value));
    }

    [Fact]
    public async Task APinThatNoLongerWorksOnline_EndsTheOfflineSession()
    {
        var (tablet, server, _, _) = NewTablet(Pins());
        server.Offline = true;
        await tablet.UnlockAsync(Liam, "1357");

        server.Offline = false;
        server.Answer = request => request.RequestUri!.AbsolutePath == "/api/app/unlock"
            ? Json(new { message = "That PIN isn't right. Try again." }, HttpStatusCode.Unauthorized)
            : Json(new { recorded = 1, alreadyRecorded = 0, refused = Array.Empty<Guid>() });

        var locked = await Assert.ThrowsAsync<ClassroomLockedException>(() => tablet.CredentialsAsync());
        Assert.Equal("That PIN isn't right. Try again.", locked.Message);
        Assert.Null(tablet.UnlockedBy);
        await Assert.ThrowsAsync<ClassroomLockedException>(() => tablet.CredentialsAsync());
    }

    [Fact]
    public async Task ATabletTheServerNoLongerKnows_ForgetsTheDayAndThePins_ButKeepsUnsentEntriesAndTries()
    {
        var (tablet, server, copy, _) = NewTablet(Pins());
        copy.Queue = [new(Now, new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, Now, ChildId: Guid.NewGuid()))];
        copy.Tries = [new(Guid.NewGuid(), Liam, TabletUnlockOutcome.WrongPin, Now)];
        server.Answer = _ => Json(new { message = ApiClassroomStore.UnknownTablet }, HttpStatusCode.Unauthorized);

        var screen = await tablet.LockScreenAsync();

        Assert.Equal((LockScreenState.Gone, ApiClassroomStore.UnknownTablet), (screen.State, screen.Message));
        Assert.Null(copy.Pins);
        Assert.Single(copy.Queue);
        Assert.Single(copy.Tries);
        Assert.Equal(new UnlockAnswer(false, false, ApiClassroomStore.UnknownTablet, Gone: true), await tablet.UnlockAsync(Liam, "1357"));
    }

    [Fact]
    public async Task InFrench_TheOfflineLockScreenSpeaksFrench_AndAFrenchGoneMessageStillMeansGone()
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("fr-CA");
        try
        {
            var (tablet, server, _, _) = NewTablet(Pins());
            server.Offline = true;
            Assert.Equal("Pas de connexion : votre NIP est vérifié sur cette tablette.", (await tablet.LockScreenAsync()).Message);
            Assert.Equal(new UnlockAnswer(false, true, "Ce NIP n'est pas le bon. Réessayez."), await tablet.UnlockAsync(Liam, "0000"));

            // The server answers in the tablet's language (the Alaga-Language header): the French
            // words for an unknown tablet still make the tablet forget its day.
            (tablet, server, var copy, _) = NewTablet(Pins());
            string? asked = null;
            var french = Alaga.Ratios.Localization.Words.Of(ApiClassroomStore.UnknownTablet);
            Assert.StartsWith("Cette tablette n'est pas enregistrée", french, StringComparison.Ordinal);
            server.Answer = request =>
            {
                asked = request.Headers.TryGetValues(ApiClassroomStore.LanguageHeader, out var values) ? values.Single() : null;
                return Json(new { message = french }, HttpStatusCode.Unauthorized);
            };
            Assert.Equal(new UnlockAnswer(false, false, french, Gone: true), await tablet.UnlockAsync(Liam, "1357"));
            Assert.Equal("fr", asked);
            Assert.Null(copy.Pins);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = before;
        }
    }
}
