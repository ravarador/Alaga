using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Schedule;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 2, against SQL Server: what a parent says about a child's day reaches the
/// tablets and the office; someone they name may pick the child up on that one day only; staff keep what
/// they heard and when nobody answered; every word stays as it was said, and is only ever taken back; and
/// nobody else sees any of it or adds to it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AttendanceNoticeDatabaseTests(AspireAppFixture fixture)
{
    // A Tuesday, in Calgary (UTC-6 all year).
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static DateTimeOffset At(int hour, int minute = 0, int day = 12) => new DateTimeOffset(2027, 1, day, hour, minute, 0, TimeSpan.FromHours(-6)).ToUniversalTime();

    private const string CallTheCentre = "This can't be done here. Please call the centre.";

    /// <summary>A clock that moves on a little each time it is read, so what is said later is later.</summary>
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now = Now.AddMilliseconds(10);
    }

    private sealed class Outbox : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public bool IsBroken { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (IsBroken)
            {
                throw new InvalidOperationException("Mailbox unavailable");
            }
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    /// <param name="Ana">Maya's mother, who picks her up. The others are Maya's too: a father who isn't on the pickup list, one who may never have her, and a grandmother who isn't a guardian.</param>
    /// <param name="Femi">Leo's father.</param>
    private sealed record Place(
        Guid OrganisationId, Guid Centre, Guid Room, Guid Maya, Guid Leo, Guid Grace,
        ClaimsPrincipal Ana, ClaimsPrincipal Omar, ClaimsPrincipal Daniel, ClaimsPrincipal Nana, ClaimsPrincipal Femi)
    {
        public Clock Clock { get; } = new(At(6, 50));

        public ClassroomChanges Changes { get; } = new();

        public TabletPushQueue Pushes { get; } = new();

        /// <summary>The notifications that wait to go to families' phones (gaps in the plan, task 4).</summary>
        public FamilyPushQueue ToPhones { get; } = new();

        public Outbox Outbox { get; } = new();

        public ClaimsPrincipal Director { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, Centre, "Dana Director");

        public ClaimsPrincipal Educator { get; } = SignedInDatabase.Person(OrganisationId, Role.Educator, Centre, "Ben Carter");
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var (now, id) = (At(6), Guid.NewGuid());
        var centre = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = $"{name} centre", Province = Provinces.Alberta, TimeZoneId = "America/Edmonton",
            OpensAt = new(7, 0), ClosesAt = new(18, 0), CreatedAtUtc = now,
        };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = "Foxes", AgeGroup = AgeGroup.DayCare19MonthsTo2Years, LicensedCapacity = 12, CreatedAtUtc = now };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = last,
            DateOfBirth = new(2024, 11, 1), StartDate = new(2026, 9, 1), CreatedAtUtc = now,
        };
        var (maya, leo) = (Child("Maya", "Santos"), Child("Leo", "Okafor"));
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = now };
        var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = id, ChildId = maya.Id, StartsOn = new(2026, 9, 1), RecordedAtUtc = now, RecordedByName = "Dana Director" };
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            week.Set(day, (new(8, 0), new(16, 30)));
        }

        var people = new List<object>();
        ClaimsPrincipal Person(string fullName, Child child, string relationship, bool guardian, PickupPermission pickup, string? phone = null)
        {
            var user = new AlagaUser { Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@notice.test", Email = $"{Guid.NewGuid():N}@notice.test", DisplayName = fullName, CreatedAtUtc = now };
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = fullName, Email = $"{fullName.Split(' ')[0].ToLowerInvariant()}@notice.test", Phone = phone, UserId = user.Id, CreatedAtUtc = now };
            people.AddRange([user, contact, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = id, ChildId = child.Id, ContactId = contact.Id, Relationship = relationship, IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            }]);
            var person = SignedInDatabase.Person(id, Role.Parent, centreId: null, fullName);
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
            return person;
        }
        var place = new Place(id, centre.Id, room.Id, maya.Id, leo.Id, grace.Id,
            Ana: Person("Ana Santos", maya, "Mother", guardian: true, PickupPermission.MayPickUp, "403-555-0101"),
            Omar: Person("Omar Santos", maya, "Father", guardian: true, PickupPermission.NotOnPickupList),
            Daniel: Person("Daniel Lind", maya, "Father", guardian: true, PickupPermission.MayNotPickUp, "(403) 555-0199"),
            Nana: Person("Nana Santos", maya, "Grandmother", guardian: false, PickupPermission.MayPickUp),
            Femi: Person("Femi Okafor", leo, "Father", guardian: true, PickupPermission.MayPickUp));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, room, maya, leo, grace, week);
        db.AddRange(people);
        await db.SaveChangesAsync();
        return place;
    }

    private FamilyService Family(Place place, ClaimsPrincipal user)
    {
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new(database, person, new ChildrenService(database, person, place.Clock, links, new FileSystemPhotoStore(Path.GetTempPath())), links, place.Clock);
    }

    private static readonly IConfiguration Configuration = new ConfigurationBuilder()
        .AddInMemoryCollection([new(ScheduledReportSender.PublicBaseUrlSetting, "https://alaga.example/")]).Build();

    private AttendanceNoticeService Notices(Place place, ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, place.Clock, Family(place, user), place.Outbox, Configuration, changes: place.Changes, push: place.Pushes, toFamilies: place.ToPhones);

    private AttendanceService Attendance(Place place, ClaimsPrincipal? user = null)
    {
        user ??= place.Educator;
        return new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, place.Clock);
    }

    private async Task<TabletService> TabletsAsync(Place place, ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, new PasswordHasher<StaffMember>(), place.Clock);

    /// <summary>A tablet at the centre, unlocked by Grace.</summary>
    private async Task<ServerClassroomStore> TabletAsync(Place place)
    {
        var tablets = await TabletsAsync(place, place.Director);
        var credential = await tablets.RegisterAsync(place.Centre, "Foxes tablet");
        await tablets.SetPinAsync(place.Grace, "2468");
        var tablet = (await tablets.UnlockAsync((await tablets.IdentifyAsync(credential))!, place.Grace, "2468")).Principal!;
        return new(new SignedInDatabase(fixture, tablet), new CurrentUser { User = tablet }, Attendance(place, tablet), await TabletsAsync(place, tablet), place.Changes, notices: Notices(place, tablet));
    }

    private static AttendanceNoticeRecord Away(Guid child, DateOnly? from = null, DateOnly? to = null, AwayReason reason = AwayReason.Sick, string? note = null) =>
        new(Guid.NewGuid(), child, AttendanceNoticeKind.Away, from ?? Today, to ?? from ?? Today, Reason: reason, Note: note);

    private static AttendanceNoticeRecord Late(Guid child, TimeOnly at, DateOnly? day = null) => new(Guid.NewGuid(), child, AttendanceNoticeKind.Late, day ?? Today, day ?? Today, at);

    private static AttendanceNoticeRecord PickedUpBy(Guid child, string name, DateOnly? day = null, string? phone = null) =>
        new(Guid.NewGuid(), child, AttendanceNoticeKind.Pickup, day ?? Today, day ?? Today, Person: new(name, "Uncle", phone));

    private static AttendanceNoticeRecord ByPhone(AttendanceNoticeRecord said, string who) => said with { ToldBy = who, Heard = HeardBy.Phone };

    private static AttendanceNoticeRecord NoAnswer(Guid child, TimeOnly at, string? note = null) => new(Guid.NewGuid(), child, AttendanceNoticeKind.NoAnswer, Today, Today, at, Note: note);

    private static AttendanceInput Came(Place place, DateTimeOffset at, Guid? child = null) => new(Guid.NewGuid(), place.Centre, AttendanceKind.ChildCheckedIn, at, ChildId: child ?? place.Maya, RoomId: place.Room);

    private static AttendanceInput Left(Place place, DateTimeOffset at, Guid? with, Guid? child = null) => new(Guid.NewGuid(), place.Centre, AttendanceKind.ChildCheckedOut, at, ChildId: child ?? place.Maya, PickedUpBy: with);

    private static string[] Said(IEnumerable<AttendanceNoticeRecord> notices) => [.. notices.Select(NoticeWords.WithDay)];

    private async Task<string> NameAsync(Place place, Guid? contactId)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        return await db.Contacts.Where(c => c.Id == contactId).Select(c => c.FullName).SingleAsync();
    }

    private static List<PushNote> Pushed(Place place)
    {
        var notes = new List<PushNote>();
        while (place.Pushes.Reader.TryRead(out var push))
        {
            Assert.Equal((place.OrganisationId, place.Centre), (push.OrganisationId, push.CentreId));
            notes.Add(push.Note);
        }
        return notes;
    }

    [Fact]
    public async Task WhatAParentTells_ReachesTheCentreAtOnce_AndStandsUntilTheyTakeItBack()
    {
        var place = await SavedPlaceAsync("Notice told");
        var (ana, omar, office) = (Notices(place, place.Ana), Notices(place, place.Omar), Notices(place, place.Director));
        var page = (await ana.ForFamilyAsync(place.Maya))!;
        Assert.Equal(("Maya", "Notice told centre", Today, true, Today, 0), (page.ChildName, page.CentreName, page.Today, page.MayNameSomeone, page.NextDay, page.Told.Count));

        var heard = new SemaphoreSlim(0);
        using (place.Changes.Watch(place.Centre, () => Task.FromResult(heard.Release())))
        {
            var sick = Away(place.Maya, Today, Today.AddDays(1), note: "  Fever ");
            Assert.Null(await ana.TellAsync(place.Maya, sick));
            Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(10)));
            // Sent twice, it is kept once; with other words from a page the browser had kept, it is something new.
            Assert.Null(await ana.TellAsync(place.Maya, sick));
            Assert.Null(await ana.TellAsync(place.Maya, sick with { Reason = AwayReason.Other, Note = "Family day" }));
            Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(10)));
            // A word about another day opens no closed tablet.
            Assert.Equal([TabletPushing.FamilyNotice, TabletPushing.FamilyNotice], Pushed(place));
            Assert.Null(await ana.TellAsync(place.Maya, Late(place.Maya, new(10, 0), Today.AddDays(2))));
            Assert.Empty(Pushed(place));
        }

        var stands = (await office.ForCentreAsync(place.Maya))!;
        Assert.Equal(["Away from Tuesday, January 12 to Wednesday, January 13", "Coming at about 10:00 AM on Thursday, January 14"], Said(stands.Standing));
        Assert.Equal((AwayReason.Other, "Family day", "Ana Santos", HeardBy.FamilyPage, "Ana Santos"),
            (stands.Standing[0].Reason, stands.Standing[0].Note, stands.Standing[0].ToldBy, stands.Standing[0].Heard, stands.Standing[0].RecordedBy));
        Assert.Equal((true, 3), (stands.CanManage, stands.History.Count));
        // Daniel may not have her, so staff wouldn't have it from him.
        Assert.Equal(["Ana Santos", "Omar Santos", "Nana Santos"], stands.People);

        // Her father sees it too, and it isn't his to take back.
        var his = (await omar.ForFamilyAsync(place.Maya))!;
        Assert.Equal((2, false), (his.Told.Count, his.Told.Any(t => t.MayTakeBack)));
        Assert.Null(his.LastTold);
        Assert.Equal(CallTheCentre, await omar.TakeBackAsFamilyAsync(place.Maya, stands.Standing[0].Id));
        var today = (await Family(place, place.Omar).TodayAsync(place.Maya))!;
        Assert.Equal("Away until January 13", today.StatusText);

        // The last word on a day counts, whoever said it, until it is taken back; then the one before does.
        Assert.Null(await omar.TellAsync(place.Maya, Late(place.Maya, new(9, 30))));
        Assert.Equal("Coming at about 9:30 AM on Tuesday, January 12", NoticeWords.WithDay((await omar.ForFamilyAsync(place.Maya))!.LastTold!));
        Assert.Equal(["Coming at about 9:30 AM."], (await Family(place, place.Ana).TodayAsync(place.Maya))!.SaidLines.Select(l => l.What));
        var late = (await omar.ForFamilyAsync(place.Maya))!.LastTold!;
        Assert.Null(await omar.TakeBackAsFamilyAsync(place.Maya, late.Id));
        Assert.Null(await omar.TakeBackAsFamilyAsync(place.Maya, late.Id));
        Assert.True(DayNotices.On((await office.ForCentreAsync(place.Maya))!.Standing, Today).IsAway);
        var taken = (await office.ForCentreAsync(place.Maya))!.History.Single(n => n.Id == late.Id);
        Assert.Equal(("Omar Santos", Today, true), (taken.TakenBackBy, taken.TakenBackFrom, taken.IsTakenBack));

        // What can't be right is refused in words, and what isn't a parent's to say goes to the centre.
        Assert.Equal("That day has passed. Choose today or a later day.", await ana.TellAsync(place.Maya, Away(place.Maya, Today.AddDays(-1))));
        Assert.Equal(CallTheCentre, await ana.TellAsync(place.Maya, NoAnswer(place.Maya, new(6, 0))));
        Assert.Empty(place.Outbox.Sent);
    }

    [Fact]
    public async Task OnceAChildIsHere_OnlyLaterDaysCanBeSaid_AndAnAbsenceEndsTheDayTheyAreBack()
    {
        var place = await SavedPlaceAsync("Notice back");
        var (ana, office, attendance) = (Notices(place, place.Ana), Notices(place, place.Director), Attendance(place));
        // Said on Friday: away the week after.
        place.Clock.Now = At(20, day: 8);
        Assert.Equal(new DateOnly(2027, 1, 11), (await ana.ForFamilyAsync(place.Maya))!.NextDay);
        Assert.Null(await ana.TellAsync(place.Maya, Away(place.Maya, new(2027, 1, 11), new(2027, 1, 15), AwayReason.Vacation)));

        // Back on Tuesday: the Monday stays an absence, and the rest of the week doesn't.
        place.Clock.Now = At(7, 30);
        var told = Assert.Single((await ana.ForFamilyAsync(place.Maya))!.Told);
        Assert.Equal((true, true), (told.MayTakeBack, told.HasBegun));
        Assert.Null(await ana.TakeBackAsFamilyAsync(place.Maya, told.Notice.Id));
        Assert.Empty((await ana.ForFamilyAsync(place.Maya))!.Told);
        var history = (await office.ForCentreAsync(place.Maya))!.History;
        Assert.Equal((Today, false), (history[0].TakenBackFrom, history[0].IsTakenBack));
        Assert.Equal([new(2027, 1, 11)], AttendanceNoticeRules.AwayDays(history, new(2027, 1, 11), new(2027, 1, 15)));

        place.Clock.Now = At(9);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(Came(place, At(8, 55)))).Outcome);
        Assert.Equal("Maya is at the centre now. For the days after today, choose a later first day.", await ana.TellAsync(place.Maya, Away(place.Maya)));
        Assert.Equal("Maya is at the centre now.", await ana.TellAsync(place.Maya, Late(place.Maya, new(10, 0))));
        Assert.Null(await ana.TellAsync(place.Maya, Away(place.Maya, Today.AddDays(1))));
        // Once she went home nobody can pick her up any more, and the page starts with tomorrow.
        Assert.Equal(Today, (await ana.ForFamilyAsync(place.Maya))!.NextDay);
        place.Clock.Now = At(16);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(Left(place, At(15, 55), with: null))).Outcome);
        Assert.Equal("Maya has already left the centre today.", await ana.TellAsync(place.Maya, PickedUpBy(place.Maya, "Bob Reyes") with { At = new(17, 0) }));
        Assert.Equal(Today.AddDays(1), (await ana.ForFamilyAsync(place.Maya))!.NextDay);
    }

    [Fact]
    public async Task SomeoneAParentNames_MayPickUp_OnThatDayOnly_WhileTheWordStands()
    {
        var place = await SavedPlaceAsync("Notice pickup");
        var (ana, attendance) = (Notices(place, place.Ana), Attendance(place));
        place.Clock.Now = At(12);
        await attendance.RecordAsync(Came(place, At(8)));
        await attendance.RecordAsync(Came(place, At(8, 5), place.Leo));
        var (bob, kim) = (PickedUpBy(place.Maya, "Bob Reyes", phone: "403-555-0142"), PickedUpBy(place.Maya, "Kim Reyes", Today.AddDays(1)));
        Assert.Null(await ana.TellAsync(place.Maya, bob));
        // The parent hears of it by email, in case it wasn't them, and a mailbox that is full undoes nothing.
        var sent = Assert.Single(place.Outbox.Sent);
        Assert.Equal(("ana@notice.test", "Bob Reyes picks up Maya on Tuesday, January 12", $"https://alaga.example/app/family/{place.Maya}/tell"), (sent.To, sent.Subject, sent.Link));
        place.Outbox.IsBroken = true;
        Assert.Null(await ana.TellAsync(place.Maya, kim));
        // And on their phone, for them alone.
        foreach (var named in new[] { (bob.Id, "Bob Reyes picks up Maya on Tuesday, January 12"), (kim.Id, "Kim Reyes picks up Maya on Wednesday, January 13") })
        {
            Assert.True(place.ToPhones.Reader.TryRead(out var push));
            Assert.Equal((FamilyNews.Pickup, "Ana Santos"), (push.Kind, await NameAsync(place, push.ContactId)));
            Assert.Equal(new FamilyNote("Notice pickup centre", $"{named.Item2}. If you didn't do this, call the centre now.", $"/app/family/{place.Maya}/tell", $"pickup-{named.Id:N}"), push.Note());
        }
        Assert.False(place.ToPhones.Reader.TryRead(out _));

        // The tablet shows him first, with who named him, and nobody else for tomorrow yet.
        var tablet = await TabletAsync(place);
        var maya = (await tablet.LoadDayAsync()).Children.Single(c => c.Id == place.Maya);
        Assert.Equal(
            [("Bob Reyes", PickupStatus.MayPickUp, "Ana Santos"), ("Ana Santos", PickupStatus.MayPickUp, null), ("Nana Santos", PickupStatus.MayPickUp, null), ("Omar Santos", PickupStatus.NotOnPickupList, null), ("Daniel Lind", PickupStatus.MayNotPickUp, null)],
            maya.Pickup!.Select(p => (p.Name, p.Status, p.NamedBy)));
        Assert.Equal((bob.Id, "Uncle", "403-555-0142"), (maya.Pickup![0].ContactId, maya.Pickup[0].Relationship, maya.Pickup[0].Phone));

        place.Clock.Now = At(16);
        const string notOnList = "That person isn't on this child's pickup list.";
        Assert.Equal(AttendanceResult.Refuse(notOnList), await attendance.RecordAsync(Left(place, At(15, 50), bob.Id, place.Leo)));
        Assert.Equal(AttendanceResult.Refuse(notOnList), await attendance.RecordAsync(Left(place, At(15, 50), Guid.NewGuid())));
        Assert.Equal(AttendanceResult.Refuse("Kim Reyes could pick Maya up only on January 13."), await attendance.RecordAsync(Left(place, At(15, 50), kim.Id)));
        // As a tablet sends it, twice.
        var left = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, At(15, 55), ChildId: place.Maya, PickedUpBy: bob.Id);
        Assert.Equal(ClassroomSaveResult.Ok, await tablet.SaveAsync(left));
        Assert.Equal(ClassroomSaveResult.Ok, await tablet.SaveAsync(left));
        Assert.False((await tablet.SaveAsync(left with { PickedUpBy = kim.Id })).Saved);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        var stored = await db.AttendanceEvents.AsNoTracking().SingleAsync(e => e.Id == left.Id);
        Assert.Equal((null, bob.Id, null), (stored.PickedUpByContactId, stored.PickedUpByNoticeId, stored.LeftFor));
        // The log says to whom, and what the parent wrote.
        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        Assert.Contains("Released to: Bob Reyes", lines.First(l => l.Summary == "Attendance: Maya Santos checked out").Details);
        Assert.Equal(
            ["Bob Reyes (Uncle) picks up on Tuesday, January 12", "Kim Reyes (Uncle) picks up on Wednesday, January 13"],
            lines.Where(l => l.Summary == "Word from the family: Maya Santos").Select(l => l.Details[0]).Order());
    }

    [Fact]
    public async Task AReleaseIsRefused_OnceTheFamilyChangedIt_UnlessTheChildHadLeftByThen()
    {
        var place = await SavedPlaceAsync("Notice changed");
        var (ana, office, attendance) = (Notices(place, place.Ana), Notices(place, place.Director), Attendance(place));
        place.Clock.Now = At(12);
        await attendance.RecordAsync(Came(place, At(8)));
        var (bob, kim) = (PickedUpBy(place.Maya, "Bob Reyes"), PickedUpBy(place.Maya, "Kim Reyes"));
        Assert.Null(await ana.TellAsync(place.Maya, bob));
        place.Clock.Now = At(14);
        Assert.Null(await ana.TellAsync(place.Maya, kim));

        // One parent's last word on the day: Kim instead of Bob. Another parent's doesn't undo it.
        place.Clock.Now = At(16);
        Assert.Equal(AttendanceResult.Refuse("Bob Reyes may no longer pick Maya up: the family changed it."), await attendance.RecordAsync(Left(place, At(15, 50), bob.Id)));
        Assert.Null(await office.RecordAsync(place.Centre, ByPhone(PickedUpBy(place.Maya, "Tia Santos"), "Omar Santos")));
        Assert.Equal(["Kim Reyes (Uncle) picks up on Tuesday, January 12", "Tia Santos (Uncle) picks up on Tuesday, January 12"], Said((await office.ForCentreAsync(place.Maya))!.Standing));
        // A tablet that had no connection sends, late, that Bob had her at 1 PM, when he still could.
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(Left(place, At(13), bob.Id))).Outcome);
        await attendance.RecordAsync(Came(place, At(15)));

        Assert.Null(await ana.TakeBackAsFamilyAsync(place.Maya, kim.Id));
        Assert.Equal(AttendanceResult.Refuse("Kim Reyes may no longer pick Maya up: the family changed it."), await attendance.RecordAsync(Left(place, At(16, 1), kim.Id)));
        // With Kim's taken back, what Ana said before it stands again; a manager takes that back too.
        Assert.Equal(AttendanceNoticeService.OnlyManagersTakeBack, await Notices(place, place.Educator).TakeBackAsync(place.Maya, bob.Id));
        Assert.Null(await office.TakeBackAsync(place.Maya, bob.Id));
        Assert.Equal(["Tia Santos (Uncle) picks up on Tuesday, January 12"], Said((await office.ForCentreAsync(place.Maya))!.Standing));
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(Left(place, At(15, 59), kim.Id))).Outcome);
    }

    [Fact]
    public async Task OnlyAParentWhoPicksUp_OrTheDirector_NamesSomeone_AndNeverWhoMayNotHaveTheChild()
    {
        var place = await SavedPlaceAsync("Notice names");
        var (ana, office) = (Notices(place, place.Ana), Notices(place, place.Director));
        Assert.False((await Notices(place, place.Omar).ForFamilyAsync(place.Maya))!.MayNameSomeone);
        Assert.Equal(CallTheCentre, await Notices(place, place.Omar).TellAsync(place.Maya, PickedUpBy(place.Maya, "Bob Reyes")));
        Assert.Null(await Notices(place, place.Omar).TellAsync(place.Maya, new(Guid.NewGuid(), place.Maya, AttendanceNoticeKind.Pickup, Today, Today, new(15, 0))));

        // By name or by phone number; a parent isn't told why, and staff are.
        foreach (var daniel in new[] { PickedUpBy(place.Maya, "daniel  LIND"), PickedUpBy(place.Maya, "Dan", phone: "1-403-555-0199") })
        {
            Assert.Equal(CallTheCentre, await ana.TellAsync(place.Maya, daniel));
            Assert.Equal("Daniel Lind may not pick up Maya.", await office.RecordAsync(place.Centre, ByPhone(daniel, "Ana Santos")));
        }
        Assert.Equal(AttendanceNoticeService.OnlyManagersName, await Notices(place, place.Educator).RecordAsync(place.Centre, ByPhone(PickedUpBy(place.Maya, "Bob Reyes"), "Ana Santos")));
        Assert.Empty(place.Outbox.Sent);

        // Someone marked so after a parent named them isn't given the child either, nor shown on the tablet.
        var bob = ByPhone(PickedUpBy(place.Maya, "Bob Reyes"), "Ana Santos");
        Assert.Null(await office.RecordAsync(place.Centre, bob));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, FullName = "Bob Reyes", CreatedAtUtc = At(7) };
            db.AddRange(contact, new ChildContact { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, ChildId = place.Maya, ContactId = contact.Id, Relationship = "Uncle", Pickup = PickupPermission.MayNotPickUp, CreatedAtUtc = At(7) });
            await db.SaveChangesAsync();
        }
        place.Clock.Now = At(16);
        await Attendance(place).RecordAsync(Came(place, At(8)));
        Assert.Equal(AttendanceResult.Refuse("Bob Reyes may not pick up Maya."), await Attendance(place).RecordAsync(Left(place, At(15, 50), bob.Id)));
        var shown = (await (await TabletAsync(place)).LoadDayAsync()).Children.Single(c => c.Id == place.Maya).Pickup!;
        Assert.Equal((PickupStatus.MayNotPickUp, null), (shown.Single(p => p.Name == "Bob Reyes").Status, shown.Single(p => p.Name == "Bob Reyes").NamedBy));
    }

    [Fact]
    public async Task OnATablet_StaffKeepWhatTheyHeard_AndWhenNobodyAnswered()
    {
        var place = await SavedPlaceAsync("Notice tablet");
        place.Clock.Now = At(8, 20);
        var tablet = await TabletAsync(place);
        async Task<ChildExpectation> OfMayaAsync()
        {
            var state = new ClassroomState(await tablet.LoadDayAsync());
            return ChildExpectation.Of(state, state.Day.Children.Single(c => c.Id == place.Maya), state.Presence.Children.GetValueOrDefault(place.Maya), state.LocalTime(place.Clock.Now));
        }
        Assert.Equal(("Usually comes at 8:00 AM", false), ((await OfMayaAsync()).Text, (await OfMayaAsync()).ShouldAsk));
        // Nobody recorded Leo's week, so nobody waits for him.
        var day = await tablet.LoadDayAsync();
        Assert.Equal([new DayVisit(new(8, 0), new(16, 30))], day.Children.Single(c => c.Id == place.Maya).Usual!);
        Assert.Null(day.Children.Single(c => c.Id == place.Leo).Usual);

        place.Clock.Now = At(8, 31);
        Assert.Equal(("No word yet: usually comes at 8:00 AM", true), ((await OfMayaAsync()).Text, (await OfMayaAsync()).ShouldAsk));
        var call = NoAnswer(place.Maya, new(8, 31), "Left a voicemail");
        Assert.Equal(ClassroomSaveResult.Ok, await tablet.SaveNoticeAsync(call));
        Assert.Equal(ClassroomSaveResult.Ok, await tablet.SaveNoticeAsync(call));
        Assert.Equal(new ClassroomSaveResult(false, AttendanceNoticeService.IdUsed), await tablet.SaveNoticeAsync(call with { Note = "No voicemail" }));
        Assert.False((await OfMayaAsync()).ShouldAsk);
        // The family sees that the centre tried, not what staff wrote about it.
        Assert.Equal(["The centre tried to reach you at 8:31 AM, and nobody answered."], (await Family(place, place.Ana).TodayAsync(place.Maya))!.SaidLines.Select(l => l.What));

        place.Clock.Now = At(9, 5);
        Assert.True((await OfMayaAsync()).ShouldAsk);
        Assert.Equal(ClassroomSaveResult.Ok, await tablet.SaveNoticeAsync(ByPhone(Late(place.Maya, new(11, 0)), " Nana Santos ")));
        Assert.Equal((new TimeOnly(11, 0), true, false), ((await OfMayaAsync()).DueAt, (await OfMayaAsync()).IsSaid, (await OfMayaAsync()).ShouldAsk));

        foreach (var (wrong, why) in new[]
        {
            (NoAnswer(place.Maya, new(9, 30)), "That time is later than now."),
            (ByPhone(Late(place.Maya, new(11, 0)), " "), "Enter who in the family said so."),
            (ByPhone(PickedUpBy(place.Maya, "Bob Reyes"), "Ana Santos"), AttendanceNoticeService.OnlyManagersName),
            // Only a parent's own page says that a parent wrote it there, and only the office looks back.
            (Away(place.Maya) with { ToldBy = "Ana Santos", Heard = HeardBy.FamilyPage }, AttendanceNoticeService.CantRecord),
            (ByPhone(Away(place.Maya, Today.AddDays(-1)), "Ana Santos"), "That day has passed. Choose today or a later day."),
            (ByPhone(Away(Guid.NewGuid()), "Ana Santos"), AttendanceNoticeService.NotFound),
        })
        {
            Assert.Equal(new ClassroomSaveResult(false, why), await tablet.SaveNoticeAsync(wrong));
        }
        Assert.Null(await Notices(place, place.Director).RecordAsync(place.Centre, ByPhone(Away(place.Leo, Today.AddDays(-1)), "Femi Okafor")));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        var rows = await db.AttendanceNotices.AsNoTracking().Where(n => n.ChildId == place.Maya).OrderBy(n => n.RecordedAtUtc).ToListAsync();
        Assert.Equal([(AttendanceNoticeKind.NoAnswer, null, "Grace Mensah"), (AttendanceNoticeKind.Late, "Nana Santos", "Grace Mensah")], rows.Select(r => (r.Kind, r.ToldBy, r.RecordedByName)));
        Assert.All(rows, r => Assert.True(r.TabletId is not null && r.RecordedByStaffMemberId == place.Grace && r.RecordedByUserId is null));
        var log = await db.AuditLog.AsNoTracking().Where(a => a.EntityType == "AttendanceNotice" && a.EntityId == call.Id.ToString()).SingleAsync();
        Assert.Contains("Grace Mensah", log.ActorName, StringComparison.Ordinal);

        // A tablet that was locked by the office keeps nothing more.
        await (await TabletsAsync(place, place.Director)).SetPinAsync(place.Grace, null);
        await Assert.ThrowsAsync<ClassroomLockedException>(() => tablet.SaveNoticeAsync(NoAnswer(place.Maya, new(9, 0))));
    }

    [Fact]
    public async Task TheOffice_TheSchedule_TheClaimAndTheInspectionPack_GoByWhatTheFamilySaid()
    {
        var place = await SavedPlaceAsync("Notice elsewhere");
        var (director, person) = (new SignedInDatabase(fixture, place.Director), new CurrentUser { User = place.Director });
        place.Clock.Now = At(20, day: 10);
        Assert.Null(await Notices(place, place.Ana).TellAsync(place.Maya, Away(place.Maya, Today.AddDays(-1), Today.AddDays(2), note: "Flu")));

        // On the Tuesday: nobody waits for her. Leo's family never said when he comes.
        place.Clock.Now = At(10);
        async Task<ChildToday> MayaNowAsync()
        {
            var today = (await new CentreTodayService(director, person, place.Clock, Attendance(place, place.Director), new ReportService(director, person, place.Clock)).LoadAsync(place.Centre))!;
            return today.Children.Single(c => c.Id == place.Maya);
        }
        var maya = await MayaNowAsync();
        Assert.Equal((Whereabouts.Absent, null, 1), (maya.Where, maya.ToFindOut, maya.Said.Count));

        // The week's schedule doesn't expect her on those days, and names her.
        var week = (await new ScheduleService(director, person, place.Clock).WeekAsync(place.Centre, Today))!;
        var away = Assert.Single(week.ChildrenAway);
        Assert.Equal("Maya Santos", away.Name);
        Assert.Equal([new(2027, 1, 11), Today, new(2027, 1, 13), new(2027, 1, 14)], away.Days);
        bool IsExpected(DateOnly day) => week.Checks.Single(c => c.Day == day).Rooms.Any(r => r.Hours.Any(h => h is { Children: > 0 }));
        Assert.Equal([false, false, false, false, true], Enumerable.Range(11, 5).Select(d => IsExpected(new(2027, 1, d))));

        // She came on the Tuesday after all: three days that count as away on the claim, once they have passed.
        await Attendance(place).RecordAsync(Came(place, At(9)));
        place.Clock.Now = At(16);
        await Attendance(place).RecordAsync(Left(place, At(15), with: null));
        async Task<int> AwayOnClaimAsync()
        {
            var claims = new ClaimService(director, person, new TimesheetService(director, person, place.Clock), place.Clock);
            var line = (await claims.SheetAsync(place.Centre, Today))!.Children.Single(c => c.Id == place.Maya);
            return line.Days.Count(d => d.Minutes == 0);
        }
        Assert.Equal(1, await AwayOnClaimAsync());
        place.Clock.Now = At(12, day: 15);
        Assert.Equal(3, await AwayOnClaimAsync());

        // The inspection pack holds what was said about each day, by whom.
        var pack = (await new RoomPackService(director, person, place.Clock).PackAsync(place.Room, new(2027, 1, 11), new(2027, 1, 15)))!;
        Assert.Equal([1, 1, 1, 1, 0], pack.Days.Select(d => d.Said?.Count ?? 0));
        Assert.StartsWith("Maya Santos: ", pack.Days[0].Said![0], StringComparison.Ordinal);
        Assert.Contains("Ana Santos", pack.Days[0].Said![0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDatabase_KeepsEachWordAsItWasSaid_AndRefusesWhatDoesntFit()
    {
        var place = await SavedPlaceAsync("Notice kept");
        var sick = Away(place.Maya, Today, Today.AddDays(3));
        Assert.Null(await Notices(place, place.Ana).TellAsync(place.Maya, sick));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        async Task RefusedAsync(string sql)
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, sick.Id));
            Assert.Equal(51000, error.Number);
        }
        const string takeBack = "UPDATE AttendanceNotices SET TakenBackAtUtc = SYSUTCDATETIME(), TakenBackByName = 'Ana', TakenBackFrom = FirstDay WHERE Id = {0}";
        await RefusedAsync("DELETE FROM AttendanceNotices WHERE Id = {0}");
        await RefusedAsync("UPDATE AttendanceNotices SET Reason = 'Other' WHERE Id = {0}");
        await RefusedAsync("UPDATE AttendanceNotices SET LastDay = '2027-01-14' WHERE Id = {0}");
        await RefusedAsync(takeBack.Replace("SET ", "SET Note = 'Other words', ", StringComparison.Ordinal));
        // Taken back once, and never again or differently.
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(takeBack, sick.Id));
        await RefusedAsync(takeBack);
        await RefusedAsync("UPDATE AttendanceNotices SET TakenBackAtUtc = NULL, TakenBackByName = NULL, TakenBackFrom = NULL WHERE Id = {0}");
        await RefusedAsync("DELETE FROM AttendanceNotices WHERE Id = {0}");

        AttendanceNotice Row(AttendanceNoticeKind kind, Action<AttendanceNotice> change)
        {
            var row = new AttendanceNotice
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, ChildId = place.Maya, Kind = kind, FirstDay = Today, LastDay = Today,
                At = kind is AttendanceNoticeKind.Away or AttendanceNoticeKind.Pickup ? null : new(9, 0), Reason = kind == AttendanceNoticeKind.Away ? AwayReason.Sick : null,
                PersonName = kind == AttendanceNoticeKind.Pickup ? "Bob Reyes" : null, PersonRelationship = kind == AttendanceNoticeKind.Pickup ? "Uncle" : null,
                ToldBy = kind == AttendanceNoticeKind.NoAnswer ? null : "Ana Santos", Heard = kind == AttendanceNoticeKind.NoAnswer ? null : HeardBy.Phone,
                RecordedAtUtc = At(8), RecordedByName = "Test",
            };
            change(row);
            return row;
        }
        AttendanceEvent Event(Action<AttendanceEvent> change)
        {
            var row = new AttendanceEvent
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = AttendanceKind.ChildCheckedOut, ChildId = place.Maya,
                PickedUpByNoticeId = sick.Id, OccurredAtUtc = At(16), ReceivedAtUtc = At(16),
            };
            change(row);
            return row;
        }
        foreach (var (wrong, constraint) in new (object, string)[]
        {
            (Row(AttendanceNoticeKind.Away, r => r.Reason = null), "CK_AttendanceNotices_Shape"),
            (Row(AttendanceNoticeKind.Away, r => r.At = new(9, 0)), "CK_AttendanceNotices_Shape"),
            (Row(AttendanceNoticeKind.Late, r => r.At = null), "CK_AttendanceNotices_Shape"),
            (Row(AttendanceNoticeKind.Pickup, r => (r.PersonName, r.PersonRelationship) = (null, null)), "CK_AttendanceNotices_Shape"),
            (Row(AttendanceNoticeKind.NoAnswer, r => r.At = null), "CK_AttendanceNotices_Shape"),
            (Row(AttendanceNoticeKind.Away, r => r.LastDay = Today.AddDays(-1)), "CK_AttendanceNotices_Days"),
            (Row(AttendanceNoticeKind.Late, r => r.LastDay = Today.AddDays(1)), "CK_AttendanceNotices_Days"),
            (Row(AttendanceNoticeKind.Pickup, r => r.PersonRelationship = null), "CK_AttendanceNotices_Person"),
            (Row(AttendanceNoticeKind.Pickup, r => r.PersonName = " "), "CK_AttendanceNotices_Person"),
            (Row(AttendanceNoticeKind.Late, r => r.ToldBy = null), "CK_AttendanceNotices_ToldBy"),
            (Row(AttendanceNoticeKind.Late, r => r.Heard = null), "CK_AttendanceNotices_ToldBy"),
            (Row(AttendanceNoticeKind.NoAnswer, r => r.ToldBy = "Ana Santos"), "CK_AttendanceNotices_ToldBy"),
            (Row(AttendanceNoticeKind.Late, r => r.Note = ""), "CK_AttendanceNotices_Note"),
            (Row(AttendanceNoticeKind.Late, r => r.RecordedByName = ""), "CK_AttendanceNotices_RecordedByName"),
            (Row(AttendanceNoticeKind.Late, r => r.TakenBackAtUtc = At(9)), "CK_AttendanceNotices_TakenBack"),
            (Row(AttendanceNoticeKind.Late, r => (r.TakenBackAtUtc, r.TakenBackByName, r.TakenBackFrom) = (At(9), "Ana", Today.AddDays(1))), "CK_AttendanceNotices_TakenBack"),
            // Leo wasn't at any centre with Maya's notice.
            (Event(e => e.ChildId = place.Leo), "FK_AttendanceEvents_AttendanceNotices_ChildId_PickedUpByNoticeId"),
            (Event(e => e.LeftFor = LeavingFor.Home), "CK_AttendanceEvents_PickedUpByNotice"),
            (Event(e => (e.Kind, e.RoomId) = (AttendanceKind.ChildCheckedIn, place.Room)), "CK_AttendanceEvents_PickedUpByNotice"),
        })
        {
            await using var other = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
            other.Add(wrong);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
            Assert.Contains(constraint, error.InnerException!.Message);
        }
    }

    [Fact]
    public async Task NobodyElse_SeesWhatAFamilySaid_OrAddsToIt()
    {
        var (place, elsewhere) = (await SavedPlaceAsync("Notice guarded"), await SavedPlaceAsync("Notice stranger"));
        var sick = Away(place.Maya);
        Assert.Null(await Notices(place, place.Ana).TellAsync(place.Maya, sick));

        // Another child's father, one who may not have Maya, a grandmother who isn't a guardian, and another organisation's mother.
        foreach (var stranger in new[] { place.Femi, place.Daniel, place.Nana, elsewhere.Ana, place.Educator })
        {
            var family = Notices(place, stranger);
            Assert.Null(await family.ForFamilyAsync(place.Maya));
            Assert.Equal(AttendanceNoticeService.CantTell, await family.TellAsync(place.Maya, Late(place.Maya, new(10, 0))));
            Assert.Equal(AttendanceNoticeService.CantTell, await family.TakeBackAsFamilyAsync(place.Maya, sick.Id));
        }
        // Educators read it. Parents, a billing admin, another centre's director and another organisation's don't, and write nothing.
        Assert.False((await Notices(place, place.Educator).ForCentreAsync(place.Maya))!.CanManage);
        foreach (var stranger in new[] { place.Ana, SignedInDatabase.Person(place.OrganisationId, Role.BillingAdmin, null), SignedInDatabase.Person(place.OrganisationId, Role.Director, elsewhere.Centre), elsewhere.Director })
        {
            var office = Notices(place, stranger);
            Assert.Null(await office.ForCentreAsync(place.Maya));
            Assert.Equal(AttendanceNoticeService.CantRecord, await office.RecordAsync(place.Centre, ByPhone(Late(place.Maya, new(10, 0)), "Ana Santos")));
            Assert.Equal(AttendanceNoticeService.NotFound, await office.TakeBackAsync(place.Maya, sick.Id));
        }
        Assert.Equal(AttendanceNoticeService.NotFound, await Notices(elsewhere, elsewhere.Director).RecordAsync(elsewhere.Centre, ByPhone(Late(place.Maya, new(10, 0)), "Ana Santos")));
        Assert.Equal(new ClassroomSaveResult(false, AttendanceNoticeService.NotFound), await (await TabletAsync(elsewhere)).SaveNoticeAsync(NoAnswer(place.Maya, new(6, 0))));
        Assert.Single((await Notices(place, place.Director).ForCentreAsync(place.Maya))!.History);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(elsewhere.OrganisationId));
        Assert.Equal(0, await db.AttendanceNotices.IgnoreQueryFilters().CountAsync(n => n.ChildId == place.Maya));
        db.AttendanceNotices.Add(new AttendanceNotice
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, ChildId = place.Maya, Kind = AttendanceNoticeKind.Away, FirstDay = Today, LastDay = Today,
            Reason = AwayReason.Other, ToldBy = "Outsider", Heard = HeardBy.Phone, RecordedAtUtc = At(7), RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
