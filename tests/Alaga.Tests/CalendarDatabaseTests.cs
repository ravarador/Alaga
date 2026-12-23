using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Alaga.Web.Outings;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Schedule;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 7, against SQL Server: a director puts closed days and events in the calendar and
/// tells the families they are about, who also hear when one changes or is off; the tablets, Attendance, the
/// schedule and the claim go by it. Nobody else keeps a centre's calendar, and a parent sees what is about
/// their own children.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class CalendarDatabaseTests(AspireAppFixture fixture)
{
    // A Tuesday, in Calgary (UTC-6 all year).
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static DateTimeOffset At(int hour, int minute = 0, DateOnly? day = null) =>
        new DateTimeOffset((day ?? Today).ToDateTime(new(hour, minute)), TimeSpan.FromHours(-6)).ToUniversalTime();

    private const string LinkBase = "https://alaga.example/";

    /// <summary>A clock that moves on a little each time it is read, so what is written later is later.</summary>
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now = Now.AddMilliseconds(10);
    }

    private sealed class Outbox : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        /// <summary>A mailbox that takes nothing.</summary>
        public string? Broken { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (message.To == Broken)
            {
                throw new InvalidOperationException("Mailbox unavailable");
            }
            Sent.Add(message);
            return Task.CompletedTask;
        }

        /// <summary>Who got which subject since the last look, by address.</summary>
        public List<(string To, string Subject)> Take()
        {
            var sent = Sent.Select(m => (m.To.Split('@')[0], m.Subject)).Order().ToList();
            Sent.Clear();
            return sent;
        }
    }

    /// <summary>
    /// Two rooms: Maya, Leo and Theo are Foxes, Sofia and Nia are Bears, and Zoe has no room yet. Theo starts
    /// on February 1, and nobody's address is on file for Nia.
    /// </summary>
    /// <param name="Ana">Maya's and Sofia's mother. Maya also has a father who isn't on the pickup list, one who may never have her, and a grandmother who isn't a guardian.</param>
    /// <param name="Femi">Leo's father.</param>
    /// <param name="Kim">Zoe's parent.</param>
    /// <param name="Bob">Theo's father.</param>
    private sealed record Place(
        Guid OrganisationId, Guid Centre, Guid Foxes, Guid Bears, Guid Maya, Guid Sofia, Guid Grace,
        ClaimsPrincipal Ana, ClaimsPrincipal Omar, ClaimsPrincipal Daniel, ClaimsPrincipal Nana, ClaimsPrincipal Femi, ClaimsPrincipal Kim, ClaimsPrincipal Bob)
    {
        public Clock Clock { get; } = new(At(9));

        public ClassroomChanges Changes { get; } = new();

        /// <summary>The notifications that wait to go to families' phones.</summary>
        public FamilyPushQueue ToPhones { get; } = new();

        public Outbox Outbox { get; } = new();

        public ClaimsPrincipal Director { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, Centre, "Dana Director");
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var (now, id) = (At(6), Guid.NewGuid());
        var centre = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = $"{name} centre", Province = Provinces.Alberta, TimeZoneId = "America/Edmonton",
            OpensAt = new(7, 0), ClosesAt = new(18, 0), CreatedAtUtc = now,
        };
        Room Room(string named, AgeGroup group) => new() { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = named, AgeGroup = group, LicensedCapacity = 12, CreatedAtUtc = now };
        var (foxes, bears) = (Room("Foxes", AgeGroup.DayCare19MonthsTo2Years), Room("Bears", AgeGroup.DayCare3Years));
        Child Child(string first, string last, Room? room, DateOnly? starts = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room?.Id, FirstName = first, LastName = last,
            DateOfBirth = new(2024, 11, 1), StartDate = starts ?? new(2026, 9, 1), CreatedAtUtc = now,
        };
        var (maya, leo, theo) = (Child("Maya", "Santos", foxes), Child("Leo", "Okafor", foxes), Child("Theo", "Brandt", foxes, starts: new(2027, 2, 1)));
        var (sofia, nia, zoe) = (Child("Sofia", "Santos", bears), Child("Nia", "Bello", bears), Child("Zoe", "Lee", null));
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = now };
        // The two sisters come Monday to Friday, 8 hours a day.
        ChildSchedule Week(Child child)
        {
            var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = id, ChildId = child.Id, StartsOn = new(2026, 9, 1), RecordedAtUtc = now, RecordedByName = "Dana Director" };
            foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
            {
                week.Set(day, (new(8, 0), new(16, 0)));
            }
            return week;
        }

        var people = new List<object>();
        ClaimsPrincipal Person(string fullName, string relationship, Child[] children, bool guardian = true, PickupPermission pickup = PickupPermission.MayPickUp)
        {
            var user = new AlagaUser { Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@calendar.test", Email = $"{Guid.NewGuid():N}@calendar.test", DisplayName = fullName, CreatedAtUtc = now };
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = fullName, Email = $"{fullName.Split(' ')[0].ToLowerInvariant()}@calendar.test", UserId = user.Id, CreatedAtUtc = now };
            people.AddRange([user, contact, .. children.Select(child => new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = id, ChildId = child.Id, ContactId = contact.Id, Relationship = relationship, IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            })]);
            var person = SignedInDatabase.Person(id, Role.Parent, centreId: null, fullName);
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
            return person;
        }
        var place = new Place(id, centre.Id, foxes.Id, bears.Id, maya.Id, sofia.Id, grace.Id,
            Ana: Person("Ana Santos", "Mother", [maya, sofia]),
            Omar: Person("Omar Santos", "Father", [maya], pickup: PickupPermission.NotOnPickupList),
            Daniel: Person("Daniel Lind", "Father", [maya], pickup: PickupPermission.MayNotPickUp),
            Nana: Person("Nana Santos", "Grandmother", [maya], guardian: false),
            Femi: Person("Femi Okafor", "Father", [leo]),
            Kim: Person("Kim Lee", "Parent", [zoe]),
            Bob: Person("Bob Brandt", "Father", [theo]));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, foxes, bears, maya, leo, theo, sofia, nia, zoe, grace, Week(maya), Week(sofia));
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

    private CalendarService Calendar(Place place, ClaimsPrincipal? user = null, BothHaveLooked? together = null)
    {
        user ??= place.Director;
        return new(new SignedInDatabase(fixture, user, together), new CurrentUser { User = user }, place.Clock, place.Outbox, Family(place, user), place.Changes, place.ToPhones);
    }

    private AttendanceNoticeService Notices(Place place, ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, place.Clock, Family(place, user));

    /// <summary>The day a tablet at the centre has, unlocked by Grace.</summary>
    private async Task<ClassroomDay> OnTabletAsync(Place place)
    {
        async Task<TabletService> TabletsAsync(ClaimsPrincipal user) =>
            new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, new PasswordHasher<StaffMember>(), place.Clock);
        var tablets = await TabletsAsync(place.Director);
        var credential = await tablets.RegisterAsync(place.Centre, $"Tablet {Guid.NewGuid():N}");
        await tablets.SetPinAsync(place.Grace, "2468");
        var user = (await tablets.UnlockAsync((await tablets.IdentifyAsync(credential))!, place.Grace, "2468")).Principal!;
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        return await new ServerClassroomStore(database, person, new AttendanceService(database, person, place.Clock), await TabletsAsync(user), place.Changes).LoadDayAsync();
    }

    private static readonly CalendarInput Training = new(CalendarKind.Closed, new(2027, 1, 22), null, "Staff training");

    private static readonly CalendarInput Furnace = new(CalendarKind.ClosesEarly, new(2027, 1, 29), null, "Furnace repair", EndsAt: new(13, 0), Note: "Please bring a sweater");

    private static readonly CalendarInput Potluck = new(CalendarKind.Event, new(2027, 2, 3), null, "Potluck", new(17, 0), new(19, 0));

    private async Task<CentreCalendarView> ViewAsync(Place place) => (await Calendar(place).LoadAsync(place.Centre))!;

    /// <summary>Puts a day in the calendar, and gives it as the office then sees it.</summary>
    private async Task<CalendarRow> AddedAsync(Place place, CalendarInput input, params Guid[] rooms)
    {
        var before = (await ViewAsync(place)).Coming.Select(r => r.Entry.Id).ToHashSet();
        Assert.Null(await Calendar(place).AddAsync(place.Centre, input, rooms.Length == 0 ? null : rooms));
        return (await ViewAsync(place)).Coming.Single(r => !before.Contains(r.Entry.Id));
    }

    /// <summary>Tells the families everything they don't know yet.</summary>
    private async Task<CalendarTold> ToldAsync(Place place, string? words = null)
    {
        var (told, problem) = await Calendar(place).TellAsync(place.Centre, [.. (await ViewAsync(place)).ToTell.Select(r => r.Entry.Id)], words, LinkBase);
        Assert.Null(problem);
        return told!;
    }

    private static List<(FamilyNews Kind, int Children, string Text)> Pushed(Place place)
    {
        var notes = new List<(FamilyNews, int, string)>();
        while (place.ToPhones.Reader.TryRead(out var push))
        {
            Assert.Equal((place.OrganisationId, "/app/family/calendar"), (push.OrganisationId, push.Note().Path));
            notes.Add((push.Kind, push.ChildIds.Count, push.Note().Text));
        }
        return [.. notes.OrderBy(n => n.Item3, StringComparer.Ordinal)];
    }

    [Fact]
    public async Task ADayInTheCalendar_ReachesTheFamiliesItIsAbout_TheirPage_AndTheTablets()
    {
        var place = await SavedPlaceAsync("Calendar told");
        var office = Calendar(place);
        Assert.Equal([new ManagedCentre(place.Centre, "Calendar told centre")], await office.CentresAsync());
        var view = await ViewAsync(place);
        Assert.Equal((Today, new TimeOnly(7, 0), new TimeOnly(18, 0)), (view.Centre.Today, view.Centre.OpensAt, view.Centre.ClosesAt));
        Assert.Equal(["Bears", "Foxes"], view.Centre.Rooms.Select(r => r.Name));
        Assert.Equal((0, 0, 0), (view.Coming.Count, view.ToTell.Count, view.Past.Count));

        // Written down: the tablets hear of it at once.
        var heard = new SemaphoreSlim(0);
        using (place.Changes.Watch(place.Centre, () => Task.FromResult(heard.Release())))
        {
            Assert.Null(await office.AddAsync(place.Centre, Training with { Title = " Staff training " }, null));
            Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        // Sent twice, or with every room ticked, it is the same day.
        Assert.Null(await office.AddAsync(place.Centre, Training, null));
        Assert.Null(await office.AddAsync(place.Centre, Training, [place.Foxes, place.Bears]));
        Assert.Null(await office.AddAsync(place.Centre, Furnace, [place.Foxes]));
        Assert.Null(await office.AddAsync(place.Centre, Potluck, null));
        view = await ViewAsync(place);
        Assert.Equal(
            ["Closed on Friday, January 22: Staff training", "Closes at 1:00 PM on Friday, January 29: Furnace repair", "Wednesday, February 3: Potluck, 5:00 PM to 7:00 PM"],
            view.Coming.Select(r => CalendarWords.Line(r.Entry, Today)));
        Assert.Equal(["", "Foxes", ""], view.Coming.Select(r => string.Join(", ", r.RoomNames)));
        Assert.All(view.Coming, r => Assert.Equal(("Dana Director", null, CalendarChange.Added), (r.By, r.ToldAt, r.ToTell!.Change)));
        Assert.Equal(view.Coming.Select(r => r.Entry.Id), view.ToTell.Select(r => r.Entry.Id));
        Assert.Empty(place.Outbox.Sent);

        // Told: one email to each parent who may hear about the child, with what is about any of theirs.
        var told = await ToldAsync(place, " See you there. ");
        Assert.Equal((6, 5, 0), (told.Children, told.Emails, told.Problems.Count));
        Assert.Equal(["Nia Bello"], told.WithoutEmail);
        var toAna = place.Outbox.Sent.Single(m => m.To == "ana@calendar.test");
        Assert.Equal(
            """
            This is new in the calendar of Calendar told centre:

            Closed on Friday, January 22: Staff training

            Closes at 1:00 PM on Friday, January 29: Furnace repair (Only for: Foxes)
            Please bring a sweater

            Wednesday, February 3: Potluck, 5:00 PM to 7:00 PM

            See you there.

            See all closed days and events in Alaga:
            """.ReplaceLineEndings("\n"),
            toAna.Body);
        Assert.Equal("https://alaga.example/app/family/calendar", toAna.Link);
        // Zoe has no room, so the Foxes' day isn't about her, and Theo starts after both closings.
        Assert.DoesNotContain("Furnace", place.Outbox.Sent.Single(m => m.To == "kim@calendar.test").Body, StringComparison.Ordinal);
        const string several = "Closed days and events at Calendar told centre";
        Assert.Equal(
            [("ana", several), ("bob", "Calendar told centre: Wednesday, February 3: Potluck, 5:00 PM to 7:00 PM"), ("femi", several), ("kim", several), ("omar", several)],
            place.Outbox.Take());
        Assert.Equal(
            [
                (FamilyNews.Closing, 3, "Closed on Friday, January 22: Staff training"),
                (FamilyNews.Closing, 2, "The calendar has 2 new days or changes."),
                (FamilyNews.Announcement, 1, "Wednesday, February 3: Potluck, 5:00 PM to 7:00 PM"),
            ], Pushed(place));

        // They know it now, and hear nothing twice.
        view = await ViewAsync(place);
        Assert.Empty(view.ToTell);
        Assert.All(view.Coming, r => Assert.Equal((new DateTime(2027, 1, 12, 9, 0, 0), null), (r.ToldAt!.Value.DateTime.AddTicks(-(r.ToldAt.Value.Ticks % TimeSpan.TicksPerMinute)), r.ToTell)));
        Assert.Equal((null, CalendarService.ChangedMeanwhile), await office.TellAsync(place.Centre, [view.Coming[0].Entry.Id], null, LinkBase));
        Assert.Equal((null, "Tick at least one day."), await office.TellAsync(place.Centre, [], null, LinkBase));
        Assert.Empty(place.Outbox.Sent);

        // Each parent's own page has what is about their children.
        async Task<IReadOnlyList<FamilyCalendarLine>> LinesOfAsync(ClaimsPrincipal parent) => (await Calendar(place, parent).ForFamilyAsync()).SelectMany(c => c.Lines).ToList();
        var mine = Assert.Single(await Calendar(place, place.Ana).ForFamilyAsync());
        Assert.Equal((place.Centre, "Calendar told centre", Today), (mine.CentreId, mine.CentreName, mine.Today));
        Assert.Equal(
            [
                new(new(2027, 1, 22), new(2027, 1, 22), "Friday, January 22", "Closed: Staff training"),
                new(new(2027, 1, 29), new(2027, 1, 29), "Friday, January 29", "Closes at 1:00 PM: Furnace repair", "Please bring a sweater", "Only for: Foxes"),
                new(new(2027, 2, 3), new(2027, 2, 3), "Wednesday, February 3", "Potluck, 5:00 PM to 7:00 PM"),
            ], mine.Lines);
        Assert.Equal(["Closed: Staff training", "Potluck, 5:00 PM to 7:00 PM"], (await LinesOfAsync(place.Kim)).Select(l => l.What));
        Assert.Equal(["Potluck, 5:00 PM to 7:00 PM"], (await LinesOfAsync(place.Bob)).Select(l => l.What));
        Assert.Empty(await LinesOfAsync(place.Daniel));
        Assert.Empty(await LinesOfAsync(place.Nana));

        // The tablet has the next two weeks, also for when it is offline.
        var tablet = await OnTabletAsync(place);
        Assert.Empty(tablet.CalendarLines());
        Assert.Equal(["Closed on Friday, January 22: Staff training"], tablet.ComingClosings(place.Foxes));
        place.Clock.Now = At(9, 0, new(2027, 1, 29));
        tablet = await OnTabletAsync(place);
        Assert.Equal(["Closes at 1:00 PM today: Furnace repair (Only for: Foxes)"], tablet.CalendarLines());
        Assert.Equal(["Closes at 1:00 PM today: Furnace repair"], tablet.CalendarLines(place.Foxes));
        Assert.Empty(tablet.CalendarLines(place.Bears));

        // What is over moves to the days that are past, and off the parents' page.
        view = await ViewAsync(place);
        Assert.Equal(["Furnace repair", "Potluck"], view.Coming.Select(r => r.Entry.Title));
        Assert.Equal(["Staff training"], view.Past.Select(r => r.Entry.Title));
        Assert.Equal(["Closes at 1:00 PM: Furnace repair", "Potluck, 5:00 PM to 7:00 PM"], (await LinesOfAsync(place.Ana)).Select(l => l.What));

        // The log says what was put in and who, and that families know.
        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        const string furnace = "Closes at 1:00 PM on Friday, January 29, 2027: Furnace repair";
        var put = lines.Single(l => l.Summary == $"Put in the calendar: {furnace}");
        Assert.Equal(["Good to know: Please bring a sweater"], put.Details);
        Assert.Equal(("Dana Director", "America/Edmonton"), (put.Who, put.Zone.Id));
        Assert.Contains(lines, l => l.Summary == $"Families know what the calendar says: {furnace}");
        Assert.Equal([$"Day: {furnace}"], lines.Single(l => l.Summary == "Room added to a day in the calendar: Foxes").Details);
    }

    [Fact]
    public async Task AnOuting_StandsInTheCalendar_OfTheOffice_AndOfTheFamiliesWhoseRoomGoes()
    {
        var place = await SavedPlaceAsync("Calendar outings");
        Outing Outing(string to, DateOnly? day, bool isOff = false)
        {
            var outing = new Outing
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = day is null ? OutingKind.Regular : OutingKind.OneDay, Place = to, Activity = "Story time",
                Day = day, LeavesAt = day is null ? null : new(9, 30), BackAt = day is null ? null : new(11, 15), HowOften = day is null ? "Most mornings" : null,
                Transportation = "On foot", Supervision = "2 staff", Contact = "403 555 0140", CreatedAtUtc = At(8), CreatedByName = "Dana Director",
                EndedAtUtc = isOff ? At(9) : null, EndedByName = isOff ? "Dana Director" : null,
            };
            outing.Rooms.Add(new() { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, OutingId = outing.Id, RoomId = place.Foxes });
            return outing;
        }
        var library = Outing("Public library", new(2027, 1, 22));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            // One that is off, one that is over and a place they go to every week are left out.
            db.AddRange(library, Outing("Zoo", new(2027, 1, 25), isOff: true), Outing("Museum", new(2027, 1, 11)), Outing("Playground", null));
            await db.SaveChangesAsync();
        }
        await AddedAsync(place, Training with { Kind = CalendarKind.Event, Title = "Picture day" });

        var shown = Assert.Single((await ViewAsync(place)).Outings);
        Assert.Equal((library.Id, new DateOnly(2027, 1, 22), "Public library, 9:30 AM to 11:15 AM", "Foxes"), (shown.Id, shown.Day, shown.What, Assert.Single(shown.RoomNames)));
        // Maya is a Fox and her sister a Bear, so only Maya goes. The day's own entry comes first.
        Assert.Equal(
            [
                new(new(2027, 1, 22), new(2027, 1, 22), "Friday, January 22", "Picture day"),
                new(new(2027, 1, 22), new(2027, 1, 22), "Friday, January 22", "Outing: Public library, 9:30 AM to 11:15 AM", null, "Maya", OutingService.FamilyPathOf(place.Maya)),
            ], Assert.Single(await Calendar(place, place.Ana).ForFamilyAsync()).Lines);
        Assert.Equal(["Picture day"], Assert.Single(await Calendar(place, place.Kim).ForFamilyAsync()).Lines.Select(l => l.What));
    }

    [Fact]
    public async Task WhoeverWasTold_HearsOfAChange_AlsoWhenItIsAboutOtherRoomsNow_AndThatItIsOff()
    {
        var place = await SavedPlaceAsync("Calendar changed");
        var office = Calendar(place);
        var day = await AddedAsync(place, Training, place.Foxes);
        Assert.Equal(3, (await ToldAsync(place)).Emails);
        const string subject = "Calendar changed centre: ";
        Assert.Equal(["ana", "femi", "omar"], place.Outbox.Take().Select(m => m.To));
        Pushed(place);
        async Task<CalendarRow> RowAsync() => Assert.Single((await ViewAsync(place)).Coming);

        // Nothing changed: nobody has to hear anything, and the version stays.
        day = await RowAsync();
        Assert.Null(await office.ChangeAsync(day.Entry.Id, day.Version, Training with { Note = " " }, [place.Foxes]));
        Assert.Equal((day.Version, null), ((await RowAsync()).Version, (await RowAsync()).ToTell));

        // It is the Bears' day after all. The Foxes would stay home for nothing, so they hear it too.
        Assert.Null(await office.ChangeAsync(day.Entry.Id, day.Version, Training, [place.Bears]));
        var toTell = Assert.Single((await ViewAsync(place)).ToTell).ToTell!;
        Assert.Equal((CalendarChange.Changed, null), (toTell.Change, toTell.Before));
        var told = await ToldAsync(place);
        Assert.Equal((4, 3), (told.Children, told.Emails));
        const string bears = "Closed on Friday, January 22: Staff training (Only for: Bears)";
        Assert.Equal([("ana", $"{subject}Changed: {bears}"), ("femi", $"{subject}Changed: {bears}"), ("omar", $"{subject}Changed: {bears}")], place.Outbox.Take());
        Assert.Equal([(FamilyNews.Closing, 2, $"Changed: {bears}"), (FamilyNews.Closing, 2, bears)], Pushed(place));

        // A week later: the Foxes were told it isn't theirs, so only the Bears hear, with what it was.
        day = await RowAsync();
        Assert.Null(await office.ChangeAsync(day.Entry.Id, day.Version, Training with { FirstDay = new(2027, 1, 29) }, [place.Bears]));
        told = await ToldAsync(place);
        Assert.Equal((2, 1), (told.Children, told.Emails));
        Assert.Contains(
            "\nChanged: Closed on Friday, January 29: Staff training (Only for: Bears)\nBefore: Closed on Friday, January 22: Staff training (Only for: Bears)\n",
            Assert.Single(place.Outbox.Sent).Body, StringComparison.Ordinal);
        place.Outbox.Take();
        Pushed(place);

        // Someone who saw it as it was before can't change it now; what they want may not fit any more.
        Assert.Equal(CalendarService.ChangedMeanwhile, await office.ChangeAsync(day.Entry.Id, day.Version, Training, [place.Bears]));
        Assert.Equal(CalendarService.ChangedMeanwhile, await office.RemoveAsync(day.Entry.Id, day.Version));

        // It is off: those who were told hear that, and it is nowhere any more.
        day = await RowAsync();
        Assert.Null(await office.RemoveAsync(day.Entry.Id, day.Version));
        var view = await ViewAsync(place);
        Assert.Equal((0, CalendarChange.Removed), (view.Coming.Count, Assert.Single(view.ToTell).ToTell!.Change));
        Assert.Empty((await Calendar(place, place.Ana).ForFamilyAsync()).SelectMany(c => c.Lines));
        Assert.Equal((2, 1), ((told = await ToldAsync(place)).Children, told.Emails));
        Assert.Equal([("ana", $"{subject}No longer planned: Closed on Friday, January 29: Staff training (Only for: Bears)")], place.Outbox.Take());
        Assert.Empty((await ViewAsync(place)).ToTell);
        Assert.Equal(CalendarService.NotFound, await office.ChangeAsync(day.Entry.Id, day.Version, Training, [place.Bears]));
        Assert.Equal(CalendarService.NotFound, await office.RemoveAsync(day.Entry.Id, day.Version));

        // A day taken out before anybody was told is no news, and one they know from a letter goes out to nobody.
        var mistake = await AddedAsync(place, Potluck);
        Assert.Null(await office.RemoveAsync(mistake.Entry.Id, mistake.Version));
        Assert.Empty((await ViewAsync(place)).ToTell);
        var letter = await AddedAsync(place, Potluck);
        Assert.Null(await office.KnownAlreadyAsync(place.Centre, [letter.Entry.Id]));
        Assert.Empty((await ViewAsync(place)).ToTell);
        Assert.Equal(CalendarService.ChangedMeanwhile, await office.KnownAlreadyAsync(place.Centre, [letter.Entry.Id]));
        Assert.Empty(place.Outbox.Take());

        // The log keeps what it said before.
        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        const string training = "Closed on Friday, January 29, 2027: Staff training";
        Assert.Contains(lines, l => l.Summary == $"Changed in the calendar: {training}" && l.Details.SequenceEqual(["Day: Friday, January 22, 2027 → Friday, January 29, 2027"]));
        Assert.Contains(lines, l => l.Summary == $"Taken out of the calendar: {training}" && l.Details.SequenceEqual(["By: Dana Director"]));
        Assert.Equal([$"Day: {training}"], lines.Single(l => l.Summary == "Room taken off a day in the calendar: Foxes").Details);
    }

    [Fact]
    public async Task AFullMailbox_AndParentsWhoWantNoEmailsAboutEvents_AreRespected()
    {
        var place = await SavedPlaceAsync("Calendar mail");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            // Femi reads French, and wants no announcements.
            var femi = Guid.Parse(place.Femi.FindFirstValue(ClaimTypes.NameIdentifier)!);
            await db.Users.Where(u => u.Id == femi).ExecuteUpdateAsync(users => users.SetProperty(u => u.Language, "fr"));
            await db.Contacts.Where(c => c.UserId == femi).ExecuteUpdateAsync(contacts => contacts.SetProperty(c => c.AnnouncementEmailsOff, true));
        }
        place.Outbox.Broken = "ana@calendar.test";
        await AddedAsync(place, Potluck, place.Foxes);
        var told = await ToldAsync(place);
        // Four children's worth of families, less Ana's mailbox and Femi, who wants none about events. It isn't that he has no address.
        Assert.Equal((3, 2, 0), (told.Children, told.Emails, told.WithoutEmail.Count));
        Assert.Equal(["The email to ana@calendar.test didn't go out."], told.Problems);
        Assert.Equal(["bob", "omar"], place.Outbox.Take().Select(m => m.To));
        Assert.Empty((await ViewAsync(place)).ToTell);

        // A closing reaches him all the same, in French.
        place.Outbox.Broken = null;
        await AddedAsync(place, Furnace with { Title = "Christmas Day" }, place.Foxes);
        await ToldAsync(place);
        Assert.Equal("Calendar mail centre : Ferme à 13 h 00 le vendredi 29 janvier : Jour de Noël (Seulement pour : Foxes)", place.Outbox.Sent.Single(m => m.To == "femi@calendar.test").Subject);
    }

    [Fact]
    public async Task TwoDirectorsAtOnce_OneIsTold_AndFamiliesHearOnce()
    {
        var place = await SavedPlaceAsync("Calendar at once");
        var day = await AddedAsync(place, Training);

        // Both change it: one of them has to look again, and nothing of theirs is kept.
        var together = new BothHaveLooked();
        var changed = await Task.WhenAll(
            Calendar(place, together: together).ChangeAsync(day.Entry.Id, day.Version, Training with { Title = "Painting" }, [place.Foxes]),
            Calendar(place, together: together).ChangeAsync(day.Entry.Id, day.Version, Training with { Title = "Cleaning" }, [place.Bears]));
        Assert.Equal([null, CalendarService.ChangedMeanwhile], changed.OrderBy(c => c));
        var row = Assert.Single((await ViewAsync(place)).Coming);
        Assert.Equal(changed[0] is null ? ("Painting", "Foxes") : ("Cleaning", "Bears"), (row.Entry.Title, Assert.Single(row.RoomNames)));

        // Both tell the families: they hear once.
        together = new BothHaveLooked();
        var told = await Task.WhenAll(
            Calendar(place, together: together).TellAsync(place.Centre, [day.Entry.Id], null, LinkBase),
            Calendar(place, together: together).TellAsync(place.Centre, [day.Entry.Id], null, LinkBase));
        Assert.Equal(CalendarService.ChangedMeanwhile, Assert.Single(told, t => t.Told is null).Problem);
        Assert.Equal(Assert.Single(told, t => t.Told is not null).Told!.Emails, place.Outbox.Take().Count);

        // One tells while the other takes it out: either they hear that it is on and it waits to be told that it is off, or they hear nothing.
        row = Assert.Single((await ViewAsync(place)).Coming);
        Assert.Null(await Calendar(place).ChangeAsync(day.Entry.Id, row.Version, Training, null));
        row = Assert.Single((await ViewAsync(place)).Coming);
        together = new BothHaveLooked();
        var telling = Calendar(place, together: together).TellAsync(place.Centre, [day.Entry.Id], null, LinkBase);
        var removing = Calendar(place, together: together).RemoveAsync(day.Entry.Id, row.Version);
        await Task.WhenAll(telling, removing);
        Assert.True((await telling).Problem is null != await removing is null, $"{(await telling).Problem} / {await removing}");
        Assert.Equal((await removing is null ? 0 : 1, await removing is null ? 1 : 0), ((await ViewAsync(place)).Coming.Count, (await ViewAsync(place)).ToTell.Count));
    }

    [Fact]
    public async Task TheHolidays_OfTheProvince_GoInTogether_AndReadInEachLanguage()
    {
        var place = await SavedPlaceAsync("Calendar holidays");
        var office = Calendar(place);
        var holidays = (await ViewAsync(place)).Holidays;
        Assert.Equal((new Holiday(new(2027, 2, 15), "Family Day", true), new Holiday(new(2027, 3, 26), "Good Friday", true)), (holidays[0], holidays[1]));
        Assert.Equal(new Holiday(new(2028, 1, 3), "New Year's Day (observed)", true), holidays[^1]);

        Assert.Equal("Tick at least one holiday.", await office.AddHolidaysAsync(place.Centre, []));
        // Nor does a day that is no holiday.
        Assert.Equal("Tick at least one holiday.", await office.AddHolidaysAsync(place.Centre, [new(2027, 2, 16)]));
        Assert.Null(await office.AddHolidaysAsync(place.Centre, [new(2027, 2, 15), new(2027, 3, 26), new(2027, 2, 16)]));
        Assert.Null(await office.AddHolidaysAsync(place.Centre, [new(2027, 2, 15)]));
        var view = await ViewAsync(place);
        Assert.Equal(["Closed on Monday, February 15: Family Day", "Closed on Friday, March 26: Good Friday"], view.Coming.Select(r => CalendarWords.Line(r.Entry, Today)));
        Assert.Equal(holidays.Skip(2), view.Holidays);

        // A director who works in French sees its French name, and keeps the holiday when they add a note.
        var family = view.Coming[0];
        await Languages.In("fr", async () =>
        {
            var name = CalendarWords.Title(family.Entry);
            Assert.Equal("Jour de la Famille", name);
            Assert.Null(await office.ChangeAsync(family.Entry.Id, family.Version, new(CalendarKind.Closed, family.Entry.FirstDay, null, name, Note: "Bon congé"), null));
            return true;
        });
        Assert.Equal(("Family Day", "Bon congé"), ((await ViewAsync(place)).Coming[0].Entry.Title, (await ViewAsync(place)).Coming[0].Entry.Note));
    }

    [Fact]
    public async Task Attendance_WordFromParents_TheSchedule_AndTheClaim_GoByIt()
    {
        var place = await SavedPlaceAsync("Calendar followed");
        var office = Calendar(place);
        var (database, person) = (new SignedInDatabase(fixture, place.Director), new CurrentUser { User = place.Director });
        // The Foxes' room is flooded today, and the centre has a training day next week.
        await AddedAsync(place, new(CalendarKind.Closed, Today, null, "Burst pipe", IsUnplanned: true), place.Foxes);
        await AddedAsync(place, Training);

        // At ten nobody waits for the Foxes. The Bears are late.
        place.Clock.Now = At(10);
        var today = (await new CentreTodayService(database, person, place.Clock, new AttendanceService(database, person, place.Clock), new ReportService(database, person, place.Clock)).LoadAsync(place.Centre))!;
        Assert.Equal(["Closed today: Burst pipe (Only for: Foxes)"], today.Calendar);
        Assert.Equal(["Nia Bello", "Sofia Santos"], today.Children.Select(c => c.Name));

        // Their mother can't say when Maya comes on a day nobody does, and what she writes is meant for the next day there.
        AttendanceNoticeRecord Late(Guid child) => new(Guid.NewGuid(), child, AttendanceNoticeKind.Late, Today, Today, At: new(11, 0));
        var ana = Notices(place, place.Ana);
        Assert.Equal("The centre is closed that day: Burst pipe.", await ana.TellAsync(place.Maya, Late(place.Maya)));
        Assert.Null(await ana.TellAsync(place.Sofia, Late(place.Sofia)));
        Assert.Equal((Today.AddDays(1), Today), ((await ana.ForFamilyAsync(place.Maya))!.NextDay, (await ana.ForFamilyAsync(place.Sofia))!.NextDay));
        place.Clock.Now = At(19, 0, new(2027, 1, 21));
        Assert.Equal((new(2027, 1, 25), new(2027, 1, 25)), ((await ana.ForFamilyAsync(place.Maya))!.NextDay, (await ana.ForFamilyAsync(place.Sofia))!.NextDay));

        // The week's schedule expects no Foxes on the Tuesday, and nobody on the Friday after.
        place.Clock.Now = At(10);
        var schedule = new ScheduleService(database, person, place.Clock);
        async Task<IEnumerable<string>> ExpectedAsync(DateOnly week) =>
            (await schedule.WeekAsync(place.Centre, week))!.Checks.Select(c => string.Join("+", c.Rooms.Where(r => r.Hours.Any(h => h.Children > 0)).Select(r => r.RoomName).Order()));
        Assert.Equal(["Bears+Foxes", "Bears", "Bears+Foxes", "Bears+Foxes", "Bears+Foxes"], await ExpectedAsync(Today));
        Assert.Equal(["Bears+Foxes", "Bears+Foxes", "Bears+Foxes", "Bears+Foxes", ""], await ExpectedAsync(Training.FirstDay!.Value));
        Assert.Equal(["Staff training"], (await schedule.WeekAsync(place.Centre, Training.FirstDay.Value))!.Calendar.Entries.Select(e => e.Title));
        // Copying this week plans nobody for it: who comes to the training is up to the director.
        foreach (var day in Enumerable.Range(0, 5).Select(new DateOnly(2027, 1, 11).AddDays))
        {
            if (day >= Today)
            {
                Assert.Empty(await schedule.AddAsync(place.Centre, new(place.Grace, day, place.Bears, new(8, 0), new(16, 0), 30)));
            }
        }
        var copied = (await schedule.CopyWeekBeforeAsync(place.Centre, new(2027, 1, 18)))!;
        Assert.Equal(3, copied.Count);
        Assert.Equal([Training.FirstDay.Value], copied.ClosedDays);

        // 20 weekdays without New Year's Day, less the training: 19 of 8 hours. The flood nobody saw coming lowers nothing.
        var claims = new ClaimService(database, person, new TimesheetService(database, person, place.Clock), place.Clock);
        var sheet = (await claims.SheetAsync(place.Centre, Today))!;
        Assert.Equal(["Closed on Tuesday, January 12: Burst pipe (Only for: Foxes)", "Closed on Friday, January 22: Staff training"], sheet.Closings);
        Assert.False(sheet.ClosedUnplanned);
        Assert.Equal([19 * 8 * 60, 19 * 8 * 60], sheet.Children.Where(c => c.Id == place.Maya || c.Id == place.Sofia).Select(c => c.UsualMinutes));
        Assert.Null(await office.AddAsync(place.Centre, new(CalendarKind.Closed, new(2027, 1, 14), null, "Storm", IsUnplanned: true), null));
        Assert.True((await claims.SheetAsync(place.Centre, Today))!.ClosedUnplanned);
    }

    [Fact]
    public async Task WhatDoesntFit_IsRefused_ByTheRules_AndByTheDatabase()
    {
        var place = await SavedPlaceAsync("Calendar kept");
        var office = Calendar(place);
        Assert.Equal("Tick the rooms it is about.", await office.AddAsync(place.Centre, Training, []));
        Assert.Equal("That room isn't at this centre.", await office.AddAsync(place.Centre, Training, [place.Foxes, Guid.NewGuid()]));
        Assert.Equal("Choose the day.", await office.AddAsync(place.Centre, Training with { FirstDay = null }, null));
        Assert.Equal("The centre is open from 7:00 AM to 6:00 PM: enter a time in between.", await office.AddAsync(place.Centre, Furnace with { EndsAt = new(18, 0) }, null));
        var day = await AddedAsync(place, Training);
        Assert.Equal("Say why, such as the name of the holiday.", await office.ChangeAsync(day.Entry.Id, day.Version, Training with { Title = " " }, null));
        Assert.Equal("The note is longer than 500 characters.", (await office.TellAsync(place.Centre, [day.Entry.Id], new string('x', 501), LinkBase)).Problem);
        Assert.Empty(place.Outbox.Sent);

        CalendarDay Row(CalendarKind kind, Action<CalendarDay>? change = null)
        {
            var row = new CalendarDay
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = kind, FirstDay = Today, LastDay = Today, Title = "Test",
                CreatedAtUtc = At(8), CreatedByName = "Test",
            };
            change?.Invoke(row);
            return row;
        }
        foreach (var (wrong, constraint) in new (object, string)[]
        {
            (Row(CalendarKind.Closed, r => r.LastDay = Today.AddDays(-1)), "CK_CalendarDays_Days"),
            (Row(CalendarKind.Closed, r => r.EndsAt = new(13, 0)), "CK_CalendarDays_Shape"),
            (Row(CalendarKind.ClosesEarly), "CK_CalendarDays_Shape"),
            (Row(CalendarKind.NoSchool, r => r.IsUnplanned = true), "CK_CalendarDays_Shape"),
            (Row(CalendarKind.Event, r => r.EndsAt = new(13, 0)), "CK_CalendarDays_Shape"),
            (Row(CalendarKind.Event, r => (r.StartsAt, r.EndsAt) = (new(13, 0), new(13, 0))), "CK_CalendarDays_Shape"),
            (Row(CalendarKind.Closed, r => r.Title = " "), "CK_CalendarDays_Words"),
            (Row(CalendarKind.Closed, r => r.Note = ""), "CK_CalendarDays_Words"),
            (Row(CalendarKind.Closed, r => r.CreatedByName = ""), "CK_CalendarDays_CreatedByName"),
            (Row(CalendarKind.Closed, r => r.ChangedAtUtc = At(9)), "CK_CalendarDays_Changed"),
            (Row(CalendarKind.Closed, r => r.RemovedByName = "Dana"), "CK_CalendarDays_Removed"),
            (new CalendarDayRoom { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, CalendarDayId = day.Entry.Id, RoomId = Guid.NewGuid() }, "FK_CalendarDayRooms_Rooms"),
        })
        {
            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
            db.Add(wrong);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains(constraint, error.InnerException!.Message);
        }
    }

    [Fact]
    public async Task NobodyElse_KeepsACentresCalendar_OrSeesIt()
    {
        var (place, elsewhere) = (await SavedPlaceAsync("Calendar guarded"), await SavedPlaceAsync("Calendar stranger"));
        var day = await AddedAsync(place, Training, place.Foxes);
        // Parents, educators, a billing admin, another centre's director and another organisation's.
        foreach (var stranger in new[]
        {
            place.Ana, SignedInDatabase.Person(place.OrganisationId, Role.Educator, place.Centre), SignedInDatabase.Person(place.OrganisationId, Role.BillingAdmin, null),
            SignedInDatabase.Person(place.OrganisationId, Role.Director, elsewhere.Centre), elsewhere.Director,
        })
        {
            var office = Calendar(place, stranger);
            Assert.DoesNotContain(place.Centre, (await office.CentresAsync()).Select(c => c.Id));
            Assert.Null(await office.LoadAsync(place.Centre));
            Assert.Equal(CalendarService.NotAllowed, await office.AddAsync(place.Centre, Potluck, null));
            Assert.Equal(CalendarService.NotAllowed, await office.AddHolidaysAsync(place.Centre, [new(2027, 2, 15)]));
            Assert.Equal((null, CalendarService.NotAllowed), await office.TellAsync(place.Centre, [day.Entry.Id], null, LinkBase));
            Assert.Equal(CalendarService.NotAllowed, await office.KnownAlreadyAsync(place.Centre, [day.Entry.Id]));
            Assert.Equal(CalendarService.NotFound, await office.ChangeAsync(day.Entry.Id, day.Version, Potluck, null));
            Assert.Equal(CalendarService.NotFound, await office.RemoveAsync(day.Entry.Id, day.Version));
        }
        // Another centre's director can't name this one's days or rooms at their own.
        Assert.Equal((null, CalendarService.ChangedMeanwhile), await Calendar(elsewhere).TellAsync(elsewhere.Centre, [day.Entry.Id], null, LinkBase));
        Assert.Equal("That room isn't at this centre.", await Calendar(elsewhere).AddAsync(elsewhere.Centre, Training, [place.Foxes]));
        Assert.Empty((await ViewAsync(elsewhere)).Coming);
        Assert.Empty((await Calendar(elsewhere, elsewhere.Ana).ForFamilyAsync()).SelectMany(c => c.Lines));
        Assert.Empty((await OnTabletAsync(elsewhere)).Calendar!);
        Assert.Equal(day.Version, Assert.Single((await ViewAsync(place)).Coming).Version);
        // Those who run several centres keep all of theirs.
        foreach (var (role, centre) in new[] { (Role.Owner, (Guid?)null), (Role.RegionalManager, place.Centre) })
        {
            Assert.Single((await Calendar(place, SignedInDatabase.Person(place.OrganisationId, role, centre)).LoadAsync(place.Centre))!.Coming);
        }

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(elsewhere.OrganisationId));
        Assert.Equal((0, 0), (
            await db.CalendarDays.IgnoreQueryFilters().CountAsync(d => d.CentreId == place.Centre), await db.CalendarDayRooms.IgnoreQueryFilters().CountAsync(r => r.CentreId == place.Centre)));
        foreach (var row in new object[]
        {
            new CalendarDay
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = CalendarKind.Closed, FirstDay = Today, LastDay = Today, Title = "Outsider",
                CreatedAtUtc = At(8), CreatedByName = "Outsider",
            },
            new CalendarDayRoom { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, CalendarDayId = day.Entry.Id, RoomId = place.Bears },
        })
        {
            db.Add(row);
            await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
        }
        // Even past the app's own check, the database refuses another organisation's row (33504: a security policy's block predicate).
        var blocked = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO CalendarDayRooms (Id, OrganisationId, CentreId, CalendarDayId, RoomId) VALUES (NEWID(), {0}, {1}, {2}, {3})", place.OrganisationId, place.Centre, day.Entry.Id, place.Bears));
        Assert.Equal(33504, blocked.Number);
        blocked = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO CalendarDays (Id, OrganisationId, CentreId, Kind, FirstDay, LastDay, Title, IsUnplanned, CreatedAtUtc, CreatedByName) VALUES (NEWID(), {0}, {1}, 'Closed', '2027-01-12', '2027-01-12', 'Outsider', 0, SYSUTCDATETIME(), 'Outsider')",
            place.OrganisationId, place.Centre));
        Assert.Equal(33504, blocked.Number);
    }
}
