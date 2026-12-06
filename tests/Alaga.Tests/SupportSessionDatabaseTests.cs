using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.5, task 1, against SQL Server: "Open a support session into a customer's centre;
/// they're told it was opened and why, and it's in the audit log". Only support staff open one,
/// with a reason; the centre's owner, regional manager and director are emailed in their own
/// language and see it while it is open; the opening and the end are in the organisation's audit
/// log under the support person's name. The session gives a director's role at that one centre
/// for an hour at most, a session is never deleted or rewritten, and another organisation sees
/// none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SupportSessionDatabaseTests(AspireAppFixture fixture)
{
    private const string Reason = "The director asked for help with a menu upload.";

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Place(
        Organisation Organisation, Centre North, Centre East,
        AlagaUser Owner, AlagaUser NorthDirector, AlagaUser EastDirector, AlagaUser NorthRegional, AlagaUser Support, AlagaUser NotSupport);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre Centre(string centreName) => new() { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = centreName, TimeZoneId = "America/Toronto", CreatedAtUtc = now };
        var (north, east) = (Centre($"{name} North"), Centre($"{name} East"));
        AlagaUser User(string displayName, string? language = null)
        {
            var email = $"{Guid.NewGuid():N}@support.test";
            return new AlagaUser
            {
                Id = Guid.NewGuid(), UserName = email, Email = email, NormalizedEmail = email.ToUpperInvariant(), NormalizedUserName = email.ToUpperInvariant(),
                EmailConfirmed = true, DisplayName = displayName, Language = language, CreatedAtUtc = now,
            };
        }
        var place = new Place(organisation, north, east,
            User("Olivia Owner", "fr"), User("Dana Director"), User("Eve East"), User("Rita Regional"), User("Sam Lee"), User("Nat Nobody"));
        RoleAssignment Role(AlagaUser user, Role role, Centre? centre) => new()
        {
            Id = Guid.NewGuid(), UserId = user.Id, Role = role, OrganisationId = organisation.Id, CentreId = centre?.Id, CreatedAtUtc = now,
        };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(place.Owner, place.NorthDirector, place.EastDirector, place.NorthRegional, place.Support, place.NotSupport);
        db.AddRange(organisation, north, east);
        db.RoleAssignments.AddRange(
            Role(place.Owner, Data.Entities.Role.Owner, null),
            Role(place.NorthDirector, Data.Entities.Role.Director, north),
            Role(place.EastDirector, Data.Entities.Role.Director, east),
            Role(place.NorthRegional, Data.Entities.Role.RegionalManager, north));
        db.SupportStaff.Add(new SupportStaffMember { UserId = place.Support.Id, AddedAtUtc = now });
        await db.SaveChangesAsync();
        return place;
    }

    /// <summary>A support person signed in to their own account: no organisation, no role.</summary>
    private static ClaimsPrincipal Account(AlagaUser user) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(AlagaClaims.DisplayName, user.DisplayName),
        ],
        authenticationType: "Test"));

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, centreId: null, "Olivia Owner");

    private async Task<SupportService> SupportAsync(ClaimsPrincipal user, IEmailSender email, TimeProvider time)
    {
        var options = await fixture.DatabaseOptionsAsync();
        return new SupportService(options, new SignedInDatabase(fixture, user), new SupportReader(options), email, time, NullLogger<SupportService>.Instance);
    }

    [Fact]
    public async Task OpeningASession_TellsTheCentresManagers_AndIsInTheirAuditLog()
    {
        var place = await SavedPlaceAsync("Support told");
        var outbox = new DevelopmentOutbox();
        var time = new SettableTime(DateTimeOffset.UtcNow);
        var support = await SupportAsync(Account(place.Support), outbox, time);

        // Refused: no reason worth the name, no centre, a centre that isn't there, and not support staff.
        Assert.Equal("Write why you're opening the session, so the centre knows: at least 10 characters.",
            (await support.OpenAsync(Account(place.Support), place.North.Id, "help", "https://alaga.test")).Problem);
        Assert.Equal(SupportRules.ChooseCentre, (await support.OpenAsync(Account(place.Support), null, Reason, "https://alaga.test")).Problem);
        Assert.Equal(SupportRules.CentreNotFound, (await support.OpenAsync(Account(place.Support), Guid.NewGuid(), Reason, "https://alaga.test")).Problem);
        Assert.Equal(SupportRules.NotStaff, (await support.OpenAsync(Account(place.NotSupport), place.North.Id, Reason, "https://alaga.test")).Problem);
        Assert.Empty(outbox.Newest());

        var opening = await support.OpenAsync(Account(place.Support), place.North.Id, "  " + Reason + "  ", "https://alaga.test/");
        var session = Assert.IsType<SupportSession>(opening.Session);
        Assert.Equal((place.Organisation.Id, place.North.Id, "Sam Lee", Reason, time.Now.AddHours(1)),
            (session.OrganisationId, session.CentreId, session.SupportName, session.Reason, session.EndsAtUtc));

        // The owner (in French), North's director and its regional manager; not East's director.
        var emails = outbox.Newest();
        Assert.Equal(
            new[] { place.Owner.Email!, place.NorthDirector.Email!, place.NorthRegional.Email! }.Order(),
            emails.Select(e => e.To).Order());
        var toOwner = emails.Single(e => e.To == place.Owner.Email);
        Assert.Equal($"Le soutien Alaga a ouvert une session à {place.North.Name}", toOwner.Subject);
        Assert.Contains($"« {Reason} »", toOwner.Body);
        Assert.Equal("https://alaga.test/app/audit", toOwner.Link);
        var toDirector = emails.Single(e => e.To == place.NorthDirector.Email);
        Assert.Equal($"Alaga support opened a session at {place.North.Name}", toDirector.Subject);
        Assert.Contains($"Sam Lee from Alaga support opened a session at {place.North.Name} on ", toDirector.Body);

        // In the organisation's own audit log, under the support person's name.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var entry = await db.AuditLog.SingleAsync(a => a.EntityType == nameof(SupportSession) && a.EntityId == session.Id.ToString());
            Assert.Equal((AuditAction.Added, "Sam Lee (Alaga support)", (Guid?)place.Support.Id), (entry.Action, entry.ActorName, entry.ActorUserId));
            Assert.Contains(Reason, entry.Changes);
        }

        // The support person is North's director for the session, and nothing more.
        var options = await fixture.DatabaseOptionsAsync();
        var membership = Assert.Single(await new MembershipReader(options, time).ForUserAsync(place.Support.Id));
        Assert.Equal(new Membership(place.Organisation.Id, place.Organisation.Name, Role.Director, place.North.Id, place.North.Name, session.Id), membership);

        // The managers see it on their pages while it is open.
        var open = Assert.Single(await (await SupportAsync(Owner(place), outbox, time)).OpenHereAsync());
        Assert.Equal((session.Id, place.North.Id, "Sam Lee", Reason, session.EndsAtUtc), (open.Id, open.CentreId, open.SupportName, open.Reason, open.EndsAtUtc));
    }

    [Fact]
    public async Task ASession_EndsWhenTheSupportPersonEndsIt_OrAfterAnHour()
    {
        var place = await SavedPlaceAsync("Support ends");
        var options = await fixture.DatabaseOptionsAsync();
        var reader = new SupportReader(options);
        var time = new SettableTime(DateTimeOffset.UtcNow);
        var support = await SupportAsync(Account(place.Support), new DevelopmentOutbox(), time);

        // Runs out after an hour: the role goes with it.
        var first = (await support.OpenAsync(Account(place.Support), place.North.Id, Reason, null)).Session!;
        Assert.True(await reader.IsOpenAsync(first.Id, place.Support.Id, time.Now.AddMinutes(59)));
        Assert.False(await reader.IsOpenAsync(first.Id, place.Support.Id, time.Now.AddMinutes(60)));
        Assert.False(await reader.IsOpenAsync(first.Id, place.NotSupport.Id, time.Now), "Only the person who opened it works in it.");
        time.Now = time.Now.AddMinutes(61);
        Assert.Empty(await new MembershipReader(options, time).ForUserAsync(place.Support.Id));
        Assert.Empty(await (await SupportAsync(Owner(place), new DevelopmentOutbox(), time)).OpenHereAsync());

        // Opening another while one is open ends the first.
        var second = (await support.OpenAsync(Account(place.Support), place.North.Id, Reason, null)).Session!;
        time.Now = time.Now.AddMinutes(1);
        var third = (await support.OpenAsync(Account(place.Support), place.East.Id, "Checking the East centre's menu.", null)).Session!;
        Assert.False(await reader.IsOpenAsync(second.Id, place.Support.Id, time.Now));
        Assert.True(await reader.IsOpenAsync(third.Id, place.Support.Id, time.Now));
        Assert.Equal(place.East.Id, Assert.Single(await new MembershipReader(options, time).ForUserAsync(place.Support.Id)).CentreId);

        // Ended by the support person: in the audit log too.
        Assert.Equal(1, await support.EndAsync(Account(place.Support)));
        Assert.False(await reader.IsOpenAsync(third.Id, place.Support.Id, time.Now));
        Assert.Equal(0, await support.EndAsync(Account(place.Support)));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var ended = await db.SupportSessions.SingleAsync(s => s.Id == third.Id);
        Assert.Equal((time.Now, "Sam Lee"), (ended.EndedAtUtc, ended.EndedByName));
        Assert.Equal(2, await db.AuditLog.CountAsync(a => a.EntityType == nameof(SupportSession) && a.Action == AuditAction.Modified));

        // The console lists them, newest first.
        var listed = (await reader.SessionsAsync(200)).Where(s => s.OrganisationName == place.Organisation.Name).ToList();
        Assert.Equal([third.Id, second.Id, first.Id], listed.Select(s => s.Id));
    }

    [Fact]
    public async Task ASession_IsNeverDeletedOrRewritten()
    {
        var place = await SavedPlaceAsync("Support stays");
        var session = (await (await SupportAsync(Account(place.Support), new DevelopmentOutbox(), TimeProvider.System))
            .OpenAsync(Account(place.Support), place.North.Id, Reason, null)).Session!;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));

        Assert.Contains("only ended, once", await RefusedAsync(db, $"UPDATE [SupportSessions] SET [Reason] = N'Nothing to see' WHERE [Id] = {session.Id}"));
        Assert.Contains("only ended, once", await RefusedAsync(db, $"UPDATE [SupportSessions] SET [EndsAtUtc] = DATEADD(day, 1, [EndsAtUtc]) WHERE [Id] = {session.Id}"));
        Assert.Contains("can't be deleted", await RefusedAsync(db, $"DELETE FROM [SupportSessions] WHERE [Id] = {session.Id}"));

        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [SupportSessions] SET [EndedAtUtc] = SYSUTCDATETIME(), [EndedByName] = N'Sam Lee' WHERE [Id] = {session.Id}");
        Assert.Contains("only ended, once", await RefusedAsync(db, $"UPDATE [SupportSessions] SET [EndedAtUtc] = NULL, [EndedByName] = NULL WHERE [Id] = {session.Id}"));
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndMakesNoneOfIt()
    {
        var place = await SavedPlaceAsync("Support ours");
        var other = await SavedPlaceAsync("Support theirs");
        var session = (await (await SupportAsync(Account(place.Support), new DevelopmentOutbox(), TimeProvider.System))
            .OpenAsync(Account(place.Support), place.North.Id, Reason, null)).Session!;

        Assert.Empty(await (await SupportAsync(Owner(other), new DevelopmentOutbox(), TimeProvider.System)).OpenHereAsync());
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Empty(await db.SupportSessions.Where(s => s.Id == session.Id).ToListAsync());
        Assert.Empty(await db.SupportSessions.IgnoreQueryFilters().Where(s => s.Id == session.Id).ToListAsync());
        Assert.Equal(0, await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [SupportSessions] SET [EndedAtUtc] = SYSUTCDATETIME(), [EndedByName] = N'Them' WHERE [Id] = {session.Id}"));

        // Nor can it open one in ours.
        db.SupportSessions.Add(new SupportSession
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.North.Id, SupportUserId = other.Support.Id,
            SupportName = "Them", Reason = Reason, OpenedAtUtc = DateTimeOffset.UtcNow, EndsAtUtc = DateTimeOffset.UtcNow.AddHours(1),
        });
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task TheSupportStaff_MatchTheList()
    {
        var place = await SavedPlaceAsync("Support list");
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var before = await db.SupportStaff.Select(s => s.User.Email!).ToListAsync();
        var unknown = $"{Guid.NewGuid():N}@nobody.test";

        var change = await SupportStaffList.ApplyAsync(db, [.. before, " " + place.NotSupport.Email!.ToUpperInvariant() + " ", unknown, ""], DateTimeOffset.UtcNow);
        Assert.Equal((1, 0), (change.Added, change.Removed));
        Assert.Equal([unknown], change.NoAccount);
        var options = await fixture.DatabaseOptionsAsync();
        Assert.True(await new SupportReader(options).IsStaffAsync(place.NotSupport.Id));

        // Back to the list as it was: the one added is taken off again.
        change = await SupportStaffList.ApplyAsync(db, before, DateTimeOffset.UtcNow);
        Assert.Equal((0, 1), (change.Added, change.Removed));
        Assert.False(await new SupportReader(options).IsStaffAsync(place.NotSupport.Id));
    }

    private static async Task<string> RefusedAsync(AlagaDbContext db, FormattableString sql)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlInterpolatedAsync(sql));
        return error.Message;
    }
}
