using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// The families' live screen against SQL Server (decision 2026-12-22): what a guardian sees of their
/// child's day, who sees nothing, and how a waiting page is told of news.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyTodayDatabaseTests(AspireAppFixture fixture)
{
    // Tuesday, January 12, 2027, 14:00 in Calgary (UTC-6 all year).
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 20, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(int hour, int minute = 0, int day = 12) => new(new DateTime(2027, 1, day, hour, minute, 0), TimeSpan.FromHours(-6));

    /// <summary>Longer than any test takes, so a page that is told nothing is still waiting.</summary>
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(5);

    private readonly PhotoLinks links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <param name="Petra">Iris's mother, who has an account. The other people are named the same way, by what they are to a child.</param>
    private sealed record Place(
        Guid OrganisationId, Guid CentreId, Guid RoomId, Guid Iris, Guid Theo, Guid Petra, Guid RestrictedFather, Guid Grandmother, Guid TheosFather);

    private async Task<Place> SavedAsync()
    {
        var id = Guid.NewGuid();
        var centre = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = "Prairie", Province = Provinces.Alberta, TimeZoneId = "America/Edmonton", CreatedAtUtc = Now,
        };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = "Foxes", AgeGroup = AgeGroup.DayCare19MonthsTo2Years, LicensedCapacity = 12, CreatedAtUtc = Now,
        };
        Child Child(string first) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = "Live", DateOfBirth = new DateOnly(2024, 11, 1), CreatedAtUtc = Now,
        };
        var (iris, theo) = (Child("Iris"), Child("Theo"));
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = Now };

        var people = new List<object>();
        Guid Person(string name, Child child, string relationship, bool guardian, PickupPermission pickup)
        {
            var user = new AlagaUser { Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@live.test", Email = $"{Guid.NewGuid():N}@live.test", DisplayName = name, CreatedAtUtc = Now };
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = name, UserId = user.Id, CreatedAtUtc = Now };
            people.AddRange([user, contact, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = id, ChildId = child.Id, ContactId = contact.Id, Relationship = relationship, IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = Now,
            }]);
            return user.Id;
        }
        var place = new Place(id, centre.Id, room.Id, iris.Id, theo.Id,
            Petra: Person("Petra Live", iris, "Mother", guardian: true, PickupPermission.MayPickUp),
            RestrictedFather: Person("Omar Live", iris, "Father", guardian: true, PickupPermission.MayNotPickUp),
            Grandmother: Person("Nana Live", iris, "Grandmother", guardian: false, PickupPermission.MayPickUp),
            TheosFather: Person("Rob Live", theo, "Father", guardian: true, PickupPermission.MayPickUp));

        ReportEntry Entry(ReportEntryKind kind, DateTimeOffset at, string? text = null, Guid? replaces = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, ChildId = iris.Id, Kind = kind, Text = text,
            OccurredAtUtc = at.ToUniversalTime(), ReceivedAtUtc = at.ToUniversalTime(), ReplacesEntryId = replaces, RecordedByStaffMemberId = grace.Id,
        };
        AttendanceEvent Event(AttendanceKind kind, DateTimeOffset at, Child? child = null, Guid? undoes = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Kind = kind, ChildId = child?.Id, RoomId = child is null ? null : room.Id,
            UndoesEventId = undoes, OccurredAtUtc = at.ToUniversalTime(), ReceivedAtUtc = at.ToUniversalTime(),
        };
        var amoxicillin = new MedicationAuthorization
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, ChildId = iris.Id, Medication = "Amoxicillin", Amount = "5 mL", Times = "11:30",
            StartsOn = new DateOnly(2027, 1, 11), EndsOn = new DateOnly(2027, 1, 15), AuthorizedAtUtc = Now, AuthorizedByName = "Petra Live",
        };
        Photo Photo(string caption, DateTimeOffset at, params Child[] children) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room.Id, Caption = caption, TakenAtUtc = at.ToUniversalTime(), ReceivedAtUtc = at.ToUniversalTime(),
            Tags = children.Select(c => new PhotoTag { Id = Guid.NewGuid(), OrganisationId = id, ChildId = c.Id }).ToList(),
        };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(new Organisation { Id = id, Name = "Live Child Care", CreatedAtUtc = Now });
        db.AddRange(centre, room, iris, theo, grace);
        db.AddRange(people);
        await db.SaveChangesAsync();

        // Late last night in Calgary, which was already the 12th by UTC.
        db.Add(Entry(ReportEntryKind.Note, At(23, 30, day: 11), "Yesterday's"));
        var tooEarly = Event(AttendanceKind.ChildCheckedIn, At(7, 30), iris);
        db.AddRange(tooEarly, Event(AttendanceKind.ChildCheckedIn, At(8, 5), iris), Event(AttendanceKind.ChildCheckedIn, At(8, 20), theo));
        var (sang, soup) = (Entry(ReportEntryKind.Note, At(9), "Sang"), Entry(ReportEntryKind.Note, At(9, 30), "Soup, but for Theo"));
        db.AddRange(sang, soup, Entry(ReportEntryKind.SleepCheck, At(10)));
        db.Add(amoxicillin);
        db.Add(new PhotoConsent { Id = Guid.NewGuid(), OrganisationId = id, ChildId = iris.Id, IsGiven = true, GivenBy = "Petra Live", RecordedAtUtc = Now });
        db.AddRange(Photo("Painting", At(12), iris), Photo("With Theo", At(12, 5), iris, theo));
        await db.SaveChangesAsync();

        db.Add(Event(AttendanceKind.Undone, At(8), undoes: tooEarly.Id));
        db.AddRange(Entry(ReportEntryKind.Note, At(9, 10), "Sang loudly", replaces: sang.Id), Entry(ReportEntryKind.Removed, At(9, 40), replaces: soup.Id));
        db.Add(new MedicationDose
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, ChildId = iris.Id, AuthorizationId = amoxicillin.Id, GivenAtUtc = At(11, 30).ToUniversalTime(),
            RecordedAtUtc = At(11, 31).ToUniversalTime(), RecordedByName = "Grace Mensah",
        });
        await db.SaveChangesAsync();
        return place;
    }

    private FamilyService For(Guid organisationId, Guid? userId, Role role = Role.Parent, Guid? centreId = null)
    {
        var person = SignedInDatabase.Person(organisationId, role, centreId);
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        var (database, currentUser, time) = (new SignedInDatabase(fixture, person), new CurrentUser { User = person }, new FixedTime());
        var children = new ChildrenService(database, currentUser, time, links, new FileSystemPhotoStore(Path.GetTempPath()));
        return new FamilyService(database, currentUser, children, links, time);
    }

    /// <summary>Another note about a child, written and then told to the open pages, as the services do.</summary>
    private async Task LogAsync(Place place, Guid childId, string text, ClassroomChanges changes)
    {
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId)))
        {
            db.Add(new ReportEntry
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.CentreId, ChildId = childId, Kind = ReportEntryKind.Note, Text = text,
                OccurredAtUtc = At(13).ToUniversalTime(), ReceivedAtUtc = At(13).ToUniversalTime(),
            });
            await db.SaveChangesAsync();
        }
        changes.Publish(place.CentreId);
    }

    private static async Task WatchedAsync(ClassroomChanges changes, Place place)
    {
        for (var tries = 0; changes.WatcherCount(place.CentreId) == 0; tries++)
        {
            Assert.True(tries < 200, "The page never started to wait.");
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task AGuardian_SeesTheDayAsItStands_InTheCentresTime()
    {
        var place = await SavedAsync();
        var today = await For(place.OrganisationId, place.Petra).TodayAsync(place.Iris);

        Assert.NotNull(today);
        Assert.Equal((new DateOnly(2027, 1, 12), "At the centre since 8:05 AM"), (today.Date, today.StatusText));
        // Not here: last night's entry, the check-in that was undone, the entry that was removed, the
        // sleep check, Theo's day, and the photo with Theo, whose family wasn't asked about photos.
        Assert.Equal(
            ["Painting", "Medication given: Amoxicillin, 5 mL.", "Sang loudly", "Checked in."],
            today.Moments.Select(m => m.Text(today.TimeZone)));
        Assert.Equal(
            [At(12), At(11, 30), At(9), At(8, 5)],
            today.Moments.Select(m => m.AtUtc));
        Assert.NotNull(today.Moments[0].Photo?.Url);
        Assert.Null(today.Moments[2].Entry?.RecordedBy);
    }

    [Fact]
    public async Task NobodyElse_SeesTheChildsDay()
    {
        var place = await SavedAsync();
        var elsewhere = await SavedAsync();
        Assert.NotNull(await For(place.OrganisationId, place.TheosFather).TodayAsync(place.Theo));

        foreach (var (who, family) in new[]
        {
            ("another child's father", For(place.OrganisationId, place.TheosFather)),
            ("a father who may not pick up", For(place.OrganisationId, place.RestrictedFather)),
            ("a grandmother who picks up and isn't a guardian", For(place.OrganisationId, place.Grandmother)),
            ("a parent with no link to a child", For(place.OrganisationId, userId: null)),
            ("the mother's account in another organisation", For(elsewhere.OrganisationId, place.Petra)),
            ("another organisation's mother", For(elsewhere.OrganisationId, elsewhere.Petra)),
            ("an educator", For(place.OrganisationId, userId: null, Role.Educator, place.CentreId)),
            ("the owner", For(place.OrganisationId, userId: null, Role.Owner)),
        })
        {
            Assert.True(await family.TodayAsync(place.Iris) is null, $"The day shows to {who}.");
            var answer = await new FamilyTodayWatch(family, new ClassroomChanges()).NextAsync(place.Iris, shown: null, Long).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(answer is { IsTheirs: false, Changed: null }, $"A waiting page is answered for {who}.");
        }
    }

    [Fact]
    public async Task AWaitingPage_IsToldOfItsOwnChildsNewsOnly()
    {
        var place = await SavedAsync();
        var changes = new ClassroomChanges();
        var watch = new FamilyTodayWatch(For(place.OrganisationId, place.Petra), changes);

        // A page that shows nothing yet, or an older state, is answered at once.
        var shown = (await watch.NextAsync(place.Iris, shown: null, Long).WaitAsync(TimeSpan.FromSeconds(30))).Changed;
        Assert.NotNull(shown);
        Assert.Equal(shown.Version, (await watch.NextAsync(place.Iris, "older", Long).WaitAsync(TimeSpan.FromSeconds(30))).Changed?.Version);

        // Nothing happens for a while.
        Assert.Equal(new FamilyTodayAnswer(IsTheirs: true, Changed: null), await watch.NextAsync(place.Iris, shown.Version, TimeSpan.FromMilliseconds(300)));

        var waiting = watch.NextAsync(place.Iris, shown.Version, Long);
        await WatchedAsync(changes, place);
        await LogAsync(place, place.Theo, "Theo built a tower", changes);
        await Task.Delay(1_500);
        Assert.False(waiting.IsCompleted, "The page was told of another child's news.");

        await LogAsync(place, place.Iris, "Built a tower", changes);
        var answer = await waiting.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(answer.IsTheirs);
        Assert.Equal(5, answer.Changed?.Moments.Count);
        Assert.Equal("Built a tower", answer.Changed?.Moments[0].Entry?.Text);
        Assert.Equal(0, changes.WatcherCount(place.CentreId));
    }

    [Fact]
    public async Task AWaitingPage_IsToldWhenTheChildIsNoLongerTheirsToSee()
    {
        var place = await SavedAsync();
        var changes = new ClassroomChanges();
        var watch = new FamilyTodayWatch(For(place.OrganisationId, place.Petra), changes);
        var shown = (await watch.NextAsync(place.Iris, shown: null, Long)).Changed!.Version;
        var waiting = watch.NextAsync(place.Iris, shown, Long);
        await WatchedAsync(changes, place);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId)))
        {
            (await db.ChildContacts.SingleAsync(l => l.ChildId == place.Iris && l.Contact.UserId == place.Petra)).Pickup = PickupPermission.MayNotPickUp;
            await db.SaveChangesAsync();
        }
        await LogAsync(place, place.Iris, "Built a tower", changes);

        Assert.Equal(new FamilyTodayAnswer(IsTheirs: false, Changed: null), await waiting.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(0, changes.WatcherCount(place.CentreId));
    }

    [Fact]
    public async Task ThePhoneThatGoesAway_LeavesNothingWaiting()
    {
        var place = await SavedAsync();
        var changes = new ClassroomChanges();
        var watch = new FamilyTodayWatch(For(place.OrganisationId, place.Petra), changes);
        var shown = (await watch.NextAsync(place.Iris, shown: null, Long)).Changed!.Version;
        using var gone = new CancellationTokenSource();
        var waiting = watch.NextAsync(place.Iris, shown, Long, gone.Token);
        await WatchedAsync(changes, place);

        await gone.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(0, changes.WatcherCount(place.CentreId));
    }
}
