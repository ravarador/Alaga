using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.2, task 4: PIN rules, the lockout, the device credential and the audit wording.</summary>
public class TabletTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("2468", true)]
    [InlineData("024680", true)]
    [InlineData("123", false)]
    [InlineData("1234567", false)]
    [InlineData("12a4", false)]
    [InlineData("١٢٣٤", false)] // Arabic-Indic digits aren't ASCII digits.
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Pin_IsFourToSixDigits(string? pin, bool ok) =>
        Assert.Equal(ok, TabletRules.CheckPin(pin) is null);

    private static (TabletUnlockOutcome, DateTimeOffset) Try(TabletUnlockOutcome outcome, int minutesAgo) => (outcome, Now.AddMinutes(-minutesAgo));

    private static (TabletUnlockOutcome, DateTimeOffset)[] Wrong(int count, int startMinutesAgo) =>
        Enumerable.Range(0, count).Select(i => Try(TabletUnlockOutcome.WrongPin, startMinutesAgo - i)).ToArray();

    [Fact]
    public void FourWrongPins_DontLock_TheFifthDoes()
    {
        Assert.Null(TabletRules.LockedUntil(Wrong(4, 4), Now));
        Assert.Equal(Now.AddMinutes(15), TabletRules.LockedUntil(Wrong(5, 4), Now));
    }

    [Fact]
    public void TheLockout_EndsAfter15Minutes_AndTheCountStartsAgain()
    {
        var tries = Wrong(5, 40); // The fifth was 36 minutes ago, so the lockout ended 21 minutes ago.

        Assert.Null(TabletRules.LockedUntil(tries, Now));
        Assert.Null(TabletRules.LockedUntil([.. tries, Try(TabletUnlockOutcome.WrongPin, 1)], Now));
        Assert.Equal(Now.AddMinutes(14), TabletRules.LockedUntil([.. tries, .. Wrong(5, 5)], Now));
    }

    [Fact]
    public void ARightPin_OrADirectorsClear_EndsTheRun()
    {
        Assert.Null(TabletRules.LockedUntil([.. Wrong(4, 10), Try(TabletUnlockOutcome.Unlocked, 5), Try(TabletUnlockOutcome.WrongPin, 1)], Now));
        Assert.Null(TabletRules.LockedUntil([.. Wrong(5, 6), Try(TabletUnlockOutcome.Cleared, 1)], Now));
    }

    [Fact]
    public void TriesWhileLockedOut_DontCount_AndDontExtendIt()
    {
        var locked = Wrong(5, 10); // The fifth was 6 minutes ago: locked for 9 more minutes.

        Assert.Equal(Now.AddMinutes(9), TabletRules.LockedUntil([.. locked, Try(TabletUnlockOutcome.WhileLockedOut, 1)], Now));
    }

    [Fact]
    public void TheOrderOfTheList_DoesntMatter()
    {
        var tries = Wrong(5, 4).Reverse().ToArray();

        Assert.Equal(Now.AddMinutes(15), TabletRules.LockedUntil(tries, Now));
    }

    // ---- The device credential ----

    [Fact]
    public void DeviceCredential_RoundTrips_AndMatchesOnlyItsOwnHash()
    {
        var credential = TabletAuthentication.DeviceCredential.New(Guid.NewGuid(), Guid.NewGuid());

        var parsed = TabletAuthentication.DeviceCredential.Parse(credential.ToString());

        Assert.NotNull(parsed);
        Assert.Equal((credential.OrganisationId, credential.TabletId), (parsed.OrganisationId, parsed.TabletId));
        Assert.True(parsed.Matches(credential.SecretHash));
        Assert.False(TabletAuthentication.DeviceCredential.New(credential.OrganisationId, credential.TabletId).Matches(credential.SecretHash));
        // The cookie value is safe in a cookie: no '+', '/' or '='.
        Assert.DoesNotContain(credential.ToString(), c => c is '+' or '/' or '=' or ';' or ' ');
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-credential")]
    [InlineData("00000000000000000000000000000000.00000000000000000000000000000000")]
    [InlineData("00000000000000000000000000000000.00000000000000000000000000000000.c2hvcnQ")]
    [InlineData("00000000000000000000000000000000.00000000000000000000000000000000.***")]
    public void DeviceCredential_ThatIsntOne_IsNull(string? value) =>
        Assert.Null(TabletAuthentication.DeviceCredential.Parse(value));

    // ---- The tablet's sign-in ----

    [Fact]
    public void TabletPrincipal_NamesTheOrganisation_ButHoldsNoRoleOrAccount()
    {
        var organisationId = Guid.NewGuid();
        var principal = TabletClaims.Principal(organisationId, Guid.NewGuid(), Guid.NewGuid(), "Busy Bees tablet", Guid.NewGuid(), "Grace Mensah");

        Assert.True(TabletClaims.IsTablet(principal));
        Assert.Equal(organisationId, AlagaClaims.OrganisationIdOf(principal));
        Assert.Null(AlagaClaims.UserIdOf(principal));
        Assert.Empty(AlagaClaims.RolesOf(principal));
        Assert.Equal([AppAreas.Home], AppAreas.MenuFor(principal));
        Assert.False(AppAreas.Home.Allows(principal));
        Assert.False(TabletClaims.IsTablet(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Fact]
    public async Task OfficePages_RefuseATabletSession_EvenWherePlainSignInIsEnough()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddAuthorizationBuilder().AddAppAreaPolicies();
        using var provider = services.BuildServiceProvider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        var tablet = TabletClaims.Principal(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Busy Bees tablet", Guid.NewGuid(), "Grace Mensah");
        var office = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "director@example.test")], "Identity.Application"));

        // Plain [Authorize], used by the home page and the passkey page.
        var plain = await policies.GetDefaultPolicyAsync();
        Assert.False((await authorization.AuthorizeAsync(tablet, null, plain)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(office, null, plain)).Succeeded);

        foreach (var area in AppAreas.All)
        {
            Assert.False((await authorization.AuthorizeAsync(tablet, area.Policy)).Succeeded);
        }
    }

    [Fact]
    public void AuditActor_OnATablet_NamesTheStaffMemberAndTablet()
    {
        var actor = new SignedInAuditActor(new CurrentUser
        {
            User = TabletClaims.Principal(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Busy Bees tablet", Guid.NewGuid(), "Grace Mensah"),
        });

        Assert.Equal(("Grace Mensah on tablet Busy Bees tablet", (Guid?)null), (actor.Name, actor.UserId));
    }

    // ---- The audit log ----

    [Theory]
    [InlineData("Unlocked", "Tablet: Grace Mensah unlocked Busy Bees tablet")]
    [InlineData("WrongPin", "Tablet: wrong PIN for Grace Mensah on Busy Bees tablet")]
    [InlineData("WhileLockedOut", "Tablet: Grace Mensah tried Busy Bees tablet while locked out")]
    [InlineData("Cleared", "Tablet: lockout cleared for Grace Mensah on Busy Bees tablet")]
    public void AuditLog_DescribesEachPinTry(string outcome, string summary)
    {
        var changes = $$$"""{"Outcome":{"new":"{{{outcome}}}"},"OccurredAtUtc":{"new":"2026-12-04T15:00:00+00:00"}}""";

        var (actual, details) = AuditWords.Describe("TabletUnlock", AuditAction.Added, changes, "Grace Mensah|Busy Bees tablet");

        Assert.Equal(summary, actual);
        Assert.Empty(details);
    }

    [Theory]
    [InlineData("Unlocked", "Tablet: Grace Mensah unlocked Busy Bees tablet with no connection (sent later)")]
    [InlineData("WrongPin", "Tablet: wrong PIN for Grace Mensah on Busy Bees tablet with no connection (sent later)")]
    public void AuditLog_SaysWhenATryWasMadeOffline(string outcome, string summary)
    {
        var changes = $$$"""{"Outcome":{"new":"{{{outcome}}}"},"Offline":{"new":true},"OccurredAtUtc":{"new":"2026-12-04T15:00:00+00:00"}}""";

        Assert.Equal(summary, AuditWords.Describe("TabletUnlock", AuditAction.Added, changes, "Grace Mensah|Busy Bees tablet").Summary);
    }

    // ---- Milestone 1.7, task 5: the rules the app applies offline ----

    [Fact]
    public void ThePinLockout_MatchesThePasswordLockout()
    {
        Assert.Equal(SignInRules.MaxFailedAttempts, PinRules.MaxWrongPins);
        Assert.Equal(SignInRules.LockoutDuration, PinRules.LockoutLength);
    }

    [Fact]
    public void AnOfflineUnlock_EndsTheRunOnTheTablet_ButNotOnTheServer()
    {
        PinTry[] tries =
        [
            .. Wrong(4, 10).Select(t => new PinTry(t.Item1, t.Item2, Offline: true)),
            new(TabletUnlockOutcome.Unlocked, Now.AddMinutes(-5), Offline: true),
            new(TabletUnlockOutcome.WrongPin, Now.AddMinutes(-1)),
        ];

        Assert.Null(PinRules.LockedUntil(tries, Now, offlineUnlocksCount: true));
        Assert.Equal(Now.AddMinutes(14), PinRules.LockedUntil(tries, Now));
        Assert.Equal(Now.AddMinutes(14), TabletRules.LockedUntil(tries, Now));
        // An online unlock ends the run either way, and so does a director's clear.
        Assert.Null(PinRules.LockedUntil([.. tries[..4], new(TabletUnlockOutcome.Unlocked, Now.AddMinutes(-5)), tries[5]], Now));
    }

    [Fact]
    public void AuditLog_NeverShowsAPinHashOrASecret()
    {
        var pin = """{"PinHash":{"old":null,"new":"AQAAAAIAAYagAAAAE..."}}""";
        var changed = """{"PinHash":{"old":"AQAAAAIAAYagAAAAE...","new":"AQAAAAIAAYagAAAAF..."}}""";
        var tablet = $$$"""
            {"CentreId":{"new":"{{{Guid.NewGuid()}}}"},"Name":{"new":"Busy Bees tablet"},"SecretHash":{"new":"q83vEjRWeJA="},
             "RegisteredAtUtc":{"new":"2026-12-04T15:00:00+00:00"},"RegisteredByUserId":{"new":"{{{Guid.NewGuid()}}}"},"RevokedAtUtc":{"new":null},"RevokedByUserId":{"new":null}}
            """;
        var revoked = """{"RevokedAtUtc":{"old":null,"new":"2026-12-04T16:00:00+00:00"},"RevokedByUserId":{"old":null,"new":"7d9c0c52-0000-4000-8000-000000000001"}}""";

        Assert.Equal(["Tablet PIN set"], AuditWords.Describe("StaffMember", AuditAction.Modified, pin, "Grace Mensah").Details);
        Assert.Equal(["Tablet PIN changed"], AuditWords.Describe("StaffMember", AuditAction.Modified, changed, "Grace Mensah").Details);
        Assert.Equal(("Added classroom tablet Busy Bees tablet", (IReadOnlyList<string>)[]), Flat(AuditWords.Describe("ClassroomTablet", AuditAction.Added, tablet, null)));
        Assert.Equal(["Revoked: it can no longer be used"], AuditWords.Describe("ClassroomTablet", AuditAction.Modified, revoked, "Busy Bees tablet").Details);

        static (string, IReadOnlyList<string>) Flat((string Summary, IReadOnlyList<string> Details) d) => (d.Summary, d.Details.ToArray());
    }
}
