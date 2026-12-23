using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Outings;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 5, against SQL Server: a director plans an outing, every family of its rooms is
/// asked, and what they sign reaches the office and the tablets. What a parent signed never changes: a
/// change asks everybody again. Nobody else sees any of it or adds to it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OutingDatabaseTests(AspireAppFixture fixture)
{
    // A Tuesday, in Calgary (UTC-6 all year).
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static DateTimeOffset At(int hour, int minute = 0, DateOnly? day = null) =>
        new DateTimeOffset((day ?? Today).ToDateTime(new(hour, minute)), TimeSpan.FromHours(-6)).ToUniversalTime();

    private const string LinkBase = "https://alaga.example/";

    /// <summary>A clock that moves on a little each time it is read, so what is signed later is later.</summary>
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

        /// <summary>Who got which subject since the last look, in order.</summary>
        public List<(string To, string Subject)> Take()
        {
            var sent = Sent.Select(m => (m.To, m.Subject)).ToList();
            Sent.Clear();
            return sent;
        }
    }

    /// <summary>Two rooms: Maya and Leo are Foxes, Nia is a Bear with no email address on file, and Zoe has no room.</summary>
    /// <param name="Ana">Maya's mother. Maya also has a father who isn't on the pickup list, one who may never have her, and a grandmother who isn't a guardian.</param>
    /// <param name="Femi">Leo's father.</param>
    private sealed record Place(
        Guid OrganisationId, Guid Centre, Guid Foxes, Guid Bears, Guid Maya, Guid Leo, Guid Nia, Guid Zoe, Guid Grace,
        ClaimsPrincipal Ana, ClaimsPrincipal Omar, ClaimsPrincipal Daniel, ClaimsPrincipal Nana, ClaimsPrincipal Femi)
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
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = id, Name = $"{name} centre", Province = Provinces.Alberta, TimeZoneId = "America/Edmonton", CreatedAtUtc = now };
        Room Room(string named, AgeGroup group) => new() { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = named, AgeGroup = group, LicensedCapacity = 12, CreatedAtUtc = now };
        var (foxes, bears) = (Room("Foxes", AgeGroup.DayCare19MonthsTo2Years), Room("Bears", AgeGroup.DayCare3Years));
        Child Child(string first, string last, Room? room) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room?.Id, FirstName = first, LastName = last,
            DateOfBirth = new(2024, 11, 1), StartDate = new(2026, 9, 1), CreatedAtUtc = now,
        };
        var (maya, leo, nia, zoe) = (Child("Maya", "Santos", foxes), Child("Leo", "Okafor", foxes), Child("Nia", "Bello", bears), Child("Zoe", "Lee", null));
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = now };

        var people = new List<object>();
        ClaimsPrincipal Person(string fullName, Child child, string relationship, bool guardian = true, PickupPermission pickup = PickupPermission.MayPickUp)
        {
            var user = new AlagaUser { Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@outing.test", Email = $"{Guid.NewGuid():N}@outing.test", DisplayName = fullName, CreatedAtUtc = now };
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = fullName, Email = $"{fullName.Split(' ')[0].ToLowerInvariant()}@outing.test", UserId = user.Id, CreatedAtUtc = now };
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
        var place = new Place(id, centre.Id, foxes.Id, bears.Id, maya.Id, leo.Id, nia.Id, zoe.Id, grace.Id,
            Ana: Person("Ana Santos", maya, "Mother"),
            Omar: Person("Omar Santos", maya, "Father", pickup: PickupPermission.NotOnPickupList),
            Daniel: Person("Daniel Lind", maya, "Father", pickup: PickupPermission.MayNotPickUp),
            Nana: Person("Nana Santos", maya, "Grandmother", guardian: false),
            Femi: Person("Femi Okafor", leo, "Father"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, foxes, bears, maya, leo, nia, zoe, grace);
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

    private OutingService Outings(Place place, ClaimsPrincipal? user = null, BothHaveLooked? together = null)
    {
        user ??= place.Director;
        return new(new SignedInDatabase(fixture, user, together), new CurrentUser { User = user }, place.Clock, place.Outbox, Family(place, user), place.Changes, place.ToPhones);
    }

    /// <summary>The outings a tablet at the centre has, unlocked by Grace.</summary>
    private async Task<IReadOnlyList<ClassroomOuting>> OnTabletAsync(Place place)
    {
        async Task<TabletService> TabletsAsync(ClaimsPrincipal user) =>
            new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, new PasswordHasher<StaffMember>(), place.Clock);
        var tablets = await TabletsAsync(place.Director);
        var credential = await tablets.RegisterAsync(place.Centre, $"Tablet {Guid.NewGuid():N}");
        await tablets.SetPinAsync(place.Grace, "2468");
        var user = (await tablets.UnlockAsync((await tablets.IdentifyAsync(credential))!, place.Grace, "2468")).Principal!;
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        var store = new ServerClassroomStore(database, person, new AttendanceService(database, person, place.Clock), await TabletsAsync(user), place.Changes);
        return (await store.LoadDayAsync()).Outings!;
    }

    private static readonly OutingPlan Library = new(
        OutingKind.OneDay, "Public library", "Story time", new(2027, 1, 15), new(9, 30), new(11, 0), null, "On foot, 10 minutes", "3 staff for 14 children", "403-555-0140");

    private static readonly OutingPlan Playground = new(
        OutingKind.Regular, "Playground", "Free play", null, null, null, "Most mornings", "On foot, 5 minutes", "The usual staff", "403-555-0140", "Bring a hat");

    private async Task<OutingView> PlannedAsync(Place place, OutingPlan plan, params Guid[] rooms)
    {
        var saved = await Outings(place).PlanAsync(place.Centre, plan, rooms, LinkBase);
        Assert.Null(saved.Problem);
        return (await Outings(place).FindAsync(saved.Id!.Value))!;
    }

    private async Task<string> StandingAsync(Place place, Guid outing) =>
        string.Join(", ", (await Outings(place).FindAsync(outing))!.Children.Select(c => $"{c.Name}: {c.Standing}"));

    private static List<string> Pushed(Place place)
    {
        var notes = new List<string>();
        while (place.ToPhones.Reader.TryRead(out var push))
        {
            Assert.Equal((place.OrganisationId, FamilyNews.Outing), (push.OrganisationId, push.Kind));
            var note = push.Note();
            Assert.Equal($"/app/family/{Assert.Single(push.ChildIds)}/outings", note.Path);
            notes.Add(note.Text);
        }
        return notes;
    }

    [Fact]
    public async Task AnOuting_IsAskedOfEveryFamily_AndWhatTheySign_ReachesTheOfficeAndTheTablets()
    {
        var place = await SavedPlaceAsync("Outing asked");
        var (ana, omar, femi) = (Outings(place, place.Ana), Outings(place, place.Omar), Outings(place, place.Femi));
        var centre = Assert.Single(await Outings(place).CentresAsync());
        Assert.Equal([("Bears", 1), ("Foxes", 2)], centre.Rooms.Select(r => (r.Name, r.Children)));
        Assert.Null(centre.LastContact);

        var saved = await Outings(place).PlanAsync(place.Centre, Library with { Place = " Public library " }, [place.Foxes, place.Bears], LinkBase);

        // Both of Maya's parents who may see her records; not one who may never have her, nor her grandmother. Nobody's address is on file for Nia.
        Assert.Equal((3, 3, 0), (saved.Asked!.Children, saved.Asked.Emails, saved.Asked.Problems.Count));
        const string askAboutMaya = "Outing for Maya: Public library, Friday, January 15. Please answer.";
        Assert.Equal(
            [("ana@outing.test", askAboutMaya), ("femi@outing.test", "Outing for Leo: Public library, Friday, January 15. Please answer."), ("omar@outing.test", askAboutMaya)],
            place.Outbox.Sent.Select(m => (m.To, m.Subject)).Order());
        Assert.Contains($"https://alaga.example/app/family/{place.Maya}/outings", place.Outbox.Sent.Select(m => m.Link));
        place.Outbox.Take();
        Assert.Equal(3, Pushed(place).Count);
        Assert.Equal("403-555-0140", Assert.Single(await Outings(place).CentresAsync()).LastContact);

        // It waits on each parent's own page.
        var outing = saved.Id!.Value;
        Assert.Equal([new(place.Maya, 1)], await ana.AwaitedAsync());
        var page = (await ana.ForFamilyAsync(place.Maya))!;
        Assert.Equal(("Maya", "Outing asked centre", Today), (page.ChildName, page.CentreName, page.Today));
        var shown = Assert.Single(page.Outings);
        Assert.Equal((Library, null, true, true), (shown.Plan, shown.Answer, shown.IsAwaited, shown.TakesAnswers));

        // Signed: the office and the tablets hear of it at once.
        var heard = new SemaphoreSlim(0);
        using (place.Changes.Watch(place.Centre, () => Task.FromResult(heard.Release())))
        {
            Assert.Null(await ana.AnswerAsync(place.Maya, outing, true, "  Ana Santos "));
            Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        // Sent twice, it is kept once.
        Assert.Null(await ana.AnswerAsync(place.Maya, outing, true, "Ana Santos"));
        Assert.Empty(await ana.AwaitedAsync());
        Assert.Equal("Leo Okafor: NoAnswer, Maya Santos: MayGo, Nia Bello: NoAnswer", await StandingAsync(place, outing));
        var view = (await Outings(place).FindAsync(outing))!;
        Assert.Equal(("1 may go, 2 still to answer", 2, true, "Dana Director"), (view.CountsText, view.Awaited, view.TakesAnswers, view.PlannedBy));
        var maya = view.Children.Single(c => c.ChildId == place.Maya);
        Assert.Equal(("Ana Santos (Mother), in the app on January 12, 2027", 1, true), (OutingWords.Signed(maya.Answer!), maya.Answers.Count, maya.HasEmail));
        Assert.False(view.Children.Single(c => c.ChildId == place.Nia).HasEmail);
        // On the first page of the list it waits; the tablet has it from a week before.
        Assert.Equal([outing], (await Outings(place).ListAsync(place.Centre))!.Coming.Select(o => o.Id));
        var onTablet = Assert.Single(await OnTabletAsync(place));
        Assert.Equal((outing, true, false, false), (onTablet.Id, onTablet.MayGo(place.Maya, Today), onTablet.MayGo(place.Leo, Today), onTablet.MayGo(place.Nia, Today)));
        Assert.Equal(new[] { place.Bears, place.Foxes }.Order(), onTablet.RoomIds.Order());

        // Her father says no afterwards: the last word counts, and the first stays on record.
        Assert.Null(await omar.AnswerAsync(place.Maya, outing, false, "Omar Santos"));
        maya = (await Outings(place).FindAsync(outing))!.Children.Single(c => c.ChildId == place.Maya);
        Assert.Equal((OutingStanding.Stays, false), (maya.Standing, maya.IsAwaited));
        Assert.Equal(["Omar Santos (Father), in the app on January 12, 2027", "Ana Santos (Mother), in the app on January 12, 2027"], maya.Answers.Select(OutingWords.Signed));
        Assert.False(Assert.Single(await OnTabletAsync(place)).MayGo(place.Maya, Today));
        Assert.Equal(OutingStanding.Stays, Assert.Single((await ana.ForFamilyAsync(place.Maya))!.Outings).Standing);
        Assert.Equal([new(place.Leo, 1)], await femi.AwaitedAsync());

        // The log says what was planned, who goes, and who signed.
        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        const string title = "Public library, Friday, January 15";
        Assert.Contains("How they get there: On foot, 10 minutes", lines.Single(l => l.Summary == $"Outing planned: {title}").Details);
        Assert.Equal([$"Outing: {title}"], lines.Single(l => l.Summary == "Room goes on an outing: Bears").Details);
        var yes = lines.Single(l => l.Summary == "May go on an outing: Maya Santos");
        Assert.Equal([$"Outing: {title}", "Signed by: Ana Santos", "Signed on: 2027-01-12"], yes.Details);
        Assert.Equal(("Ana Santos", "America/Edmonton"), (yes.Who, yes.Zone.Id));
        Assert.Equal("Omar Santos", lines.Single(l => l.Summary == "Stays behind on an outing: Maya Santos").Who);
    }

    [Fact]
    public async Task AnAnswer_HasToSayYesOrNo_BeSigned_AndComeBeforeTheChildrenLeave()
    {
        var place = await SavedPlaceAsync("Outing answers");
        var ana = Outings(place, place.Ana);
        var foxes = await PlannedAsync(place, Library, place.Foxes);
        var bears = await PlannedAsync(place, Library with { Place = "Museum" }, place.Bears);

        Assert.Equal("Choose whether Maya may go.", await ana.AnswerAsync(place.Maya, foxes.Id, null, "Ana Santos"));
        Assert.Equal("Type your full name to sign.", await ana.AnswerAsync(place.Maya, foxes.Id, true, "  "));
        Assert.Equal("The name is longer than 200 characters.", await ana.AnswerAsync(place.Maya, foxes.Id, true, new string('x', 201)));
        // Another room's isn't on Maya's page, and can't be answered for her.
        Assert.Equal([foxes.Id], (await ana.ForFamilyAsync(place.Maya))!.Outings.Select(o => o.Id));
        Assert.Equal("The centre changed or called off this outing. Here is what is planned now.", await ana.AnswerAsync(place.Maya, bears.Id, true, "Ana Santos"));

        place.Clock.Now = At(9, 29, Library.Day);
        Assert.Null(await ana.AnswerAsync(place.Maya, foxes.Id, true, "Ana Santos"));
        // The children are gone: what she said stands for that day, and only the centre can be told otherwise.
        place.Clock.Now = At(9, 30, Library.Day);
        Assert.Equal("The children have left already, so this can't be answered here any more. Please call the centre.", await ana.AnswerAsync(place.Maya, foxes.Id, false, "Ana Santos"));
        var gone = Assert.Single((await ana.ForFamilyAsync(place.Maya))!.Outings);
        Assert.Equal((false, false, OutingStanding.MayGo), (gone.TakesAnswers, gone.IsAwaited, gone.Standing));
        Assert.Equal(OutingService.HasLeft, (await Outings(place).ChangeAsync(foxes.Id, Library with { Place = "Zoo" }, [place.Foxes], LinkBase)).Problem);
        Assert.Equal(OutingService.HasLeft, (await Outings(place).EndAsync(foxes.Id, LinkBase)).Problem);
        Assert.Equal(OutingService.HasLeft, (await Outings(place).RemindAsync(foxes.Id, LinkBase)).Problem);
        var view = (await Outings(place).FindAsync(foxes.Id))!;
        Assert.Equal((true, false), (view.IsOpen, view.TakesAnswers));
        // A parent who signed a form at the door: the director types it in while they are out.
        Assert.Null(await Outings(place).RecordPaperAsync(foxes.Id, place.Leo, true, "Femi Okafor", Library.Day));

        // The day after it is over: the page keeps those whose family answered, and families see it no more.
        place.Clock.Now = At(9, 0, Library.Day!.Value.AddDays(1));
        Assert.Empty((await ana.ForFamilyAsync(place.Maya))!.Outings);
        Assert.Empty((await Outings(place).ListAsync(place.Centre))!.Coming);
        Assert.Equal([foxes.Id, bears.Id], (await Outings(place).ListAsync(place.Centre))!.Past.Select(o => o.Id).OrderBy(id => id == bears.Id));
        view = (await Outings(place).FindAsync(foxes.Id))!;
        Assert.Equal((false, "2 may go"), (view.IsOpen, view.CountsText));
        Assert.Empty((await Outings(place).FindAsync(bears.Id))!.Children);
        Assert.Empty(await OnTabletAsync(place));
    }

    [Fact]
    public async Task AChildWhoStartsAfterTheDay_IsNotAskedAbout_ButIsForAPlaceTheyGoToRegularly()
    {
        var place = await SavedPlaceAsync("Outing starts");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Children.SingleAsync(c => c.Id == place.Maya)).StartDate = Library.Day!.Value.AddDays(1);
            await db.SaveChangesAsync();
        }
        var ana = Outings(place, place.Ana);

        var library = await PlannedAsync(place, Library, place.Foxes);
        Assert.Equal(["femi@outing.test"], place.Outbox.Take().Select(m => m.To));
        Assert.Equal(["Leo Okafor"], library.Children.Select(c => c.Name));
        Assert.Empty((await ana.ForFamilyAsync(place.Maya))!.Outings);
        Assert.Empty(await ana.AwaitedAsync());

        // The playground is for the weeks after she starts too.
        var playground = await PlannedAsync(place, Playground, place.Foxes);
        Assert.Equal(3, place.Outbox.Take().Count);
        Assert.Equal([playground.Id], (await ana.ForFamilyAsync(place.Maya))!.Outings.Select(o => o.Id));
        // On her first day she could go to the library as well.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Children.SingleAsync(c => c.Id == place.Maya)).StartDate = Library.Day!.Value;
            await db.SaveChangesAsync();
        }
        Assert.Equal([library.Id, playground.Id], (await ana.ForFamilyAsync(place.Maya))!.Outings.Select(o => o.Id));
    }

    [Fact]
    public async Task WhatParentsSigned_NeverChanges_SoAChangeAsksEveryoneAgain()
    {
        var place = await SavedPlaceAsync("Outing changed");
        var ana = Outings(place, place.Ana);
        var first = await PlannedAsync(place, Library, place.Foxes);
        Assert.Null(await ana.AnswerAsync(place.Maya, first.Id, true, "Ana Santos"));
        place.Outbox.Take();
        Pushed(place);

        // Nothing changed: nobody is asked.
        Assert.Equal(new OutingSaved(null, first.Id), await Outings(place).ChangeAsync(first.Id, Library with { Note = " " }, [place.Foxes], LinkBase));
        // Another room goes too: its families are asked, and Maya's answer stays.
        var more = await Outings(place).ChangeAsync(first.Id, Library, [place.Foxes, place.Bears], LinkBase);
        Assert.Equal((first.Id, 1, 0), (more.Id!.Value, more.Asked!.Children, more.Asked.Emails));
        Assert.Equal("Leo Okafor: NoAnswer, Maya Santos: MayGo, Nia Bello: NoAnswer", await StandingAsync(place, first.Id));
        // The Bears stay behind after all, and are told.
        Assert.Equal(1, (await Outings(place).ChangeAsync(first.Id, Library, [place.Foxes], LinkBase)).Asked!.Children);
        Assert.Equal(["Outing for Nia: Public library, Friday, January 15. Please answer.", "Outing called off for Nia: Public library, Friday, January 15"], Pushed(place));
        Assert.Empty(place.Outbox.Take());

        // Another hour is something else than what Ana signed.
        var later = Library with { LeavesAt = new(10, 0) };
        var changed = await Outings(place).ChangeAsync(first.Id, later, [place.Foxes], LinkBase);
        Assert.NotEqual(first.Id, changed.Id);
        Assert.Equal((2, 3), (changed.Asked!.Children, changed.Asked.Emails));
        Assert.All(place.Outbox.Sent, m => Assert.Contains("It takes the place of one you were asked about before (Public library, Friday, January 15), so please answer again", m.Body, StringComparison.Ordinal));
        Assert.Equal("Leo Okafor: NoAnswer, Maya Santos: NoAnswer", await StandingAsync(place, changed.Id!.Value));
        var before = (await Outings(place).FindAsync(first.Id))!;
        Assert.Equal((false, "Dana Director", changed.Id), (before.IsOpen, before.EndedBy, before.ReplacedById));
        Assert.Equal(["Maya Santos"], before.Children.Select(c => c.Name));

        // On a page she had open, Ana can't sign the old one, and on hers now is the new one alone.
        Assert.Equal("The centre changed or called off this outing. Here is what is planned now.", await ana.AnswerAsync(place.Maya, first.Id, true, "Ana Santos"));
        Assert.Equal([changed.Id.Value], (await ana.ForFamilyAsync(place.Maya))!.Outings.Select(o => o.Id));
        Assert.Equal([changed.Id.Value], (await OnTabletAsync(place)).Select(o => o.Id));
        // And nobody changes the old one any more.
        Assert.Equal(OutingService.HasEnded, (await Outings(place).ChangeAsync(first.Id, later, [place.Foxes], LinkBase)).Problem);
        Assert.Equal(OutingService.HasEnded, (await Outings(place).EndAsync(first.Id, LinkBase)).Problem);
        Assert.Equal(OutingService.HasEnded, await Outings(place).RecordPaperAsync(first.Id, place.Leo, true, "Femi Okafor", Today));

        // A plan that isn't complete, and rooms that aren't there.
        Assert.Equal("Say how they get there.", (await Outings(place).ChangeAsync(changed.Id.Value, later with { Transportation = "" }, [place.Foxes], LinkBase)).Problem);
        Assert.Equal("Choose which rooms go.", (await Outings(place).PlanAsync(place.Centre, later, [], LinkBase)).Problem);
        Assert.Equal("That room isn't at this centre.", (await Outings(place).PlanAsync(place.Centre, later, [place.Foxes, Guid.NewGuid()], LinkBase)).Problem);
    }

    [Fact]
    public async Task TwoDirectorsAtOnce_LeaveOneOuting_AndTheOtherIsTold()
    {
        var place = await SavedPlaceAsync("Outing at once");
        var outing = await PlannedAsync(place, Library, place.Foxes);
        place.Outbox.Take();
        var together = new BothHaveLooked();

        var both = await Task.WhenAll(
            Outings(place, together: together).ChangeAsync(outing.Id, Library with { Place = "Zoo" }, [place.Foxes], LinkBase),
            Outings(place, together: together).ChangeAsync(outing.Id, Library with { Place = "Museum" }, [place.Foxes], LinkBase));

        var done = Assert.Single(both, s => s.Problem is null);
        Assert.Equal(OutingService.ChangedMeanwhile, both.Single(s => s != done).Problem);
        Assert.Equal([done.Id!.Value], (await Outings(place).ListAsync(place.Centre))!.Coming.Select(o => o.Id));
        // Families heard of one only.
        Assert.Single(place.Outbox.Sent.Select(m => m.Body.Split('\n').First(l => l.StartsWith("Where: ", StringComparison.Ordinal))).Distinct());
    }

    [Fact]
    public async Task CallingOffADay_TellsItsFamilies_AndEndingARegularPlaceTellsNobody()
    {
        var place = await SavedPlaceAsync("Outing off");
        var (library, playground) = (await PlannedAsync(place, Library, place.Foxes), await PlannedAsync(place, Playground, place.Foxes, place.Bears));
        Assert.Equal((1, 1), ((await Outings(place).ListAsync(place.Centre))!.Coming.Count, (await Outings(place).ListAsync(place.Centre))!.Regular.Count));
        place.Outbox.Take();
        Pushed(place);

        // One full mailbox doesn't keep the others from hearing.
        place.Outbox.Broken = "ana@outing.test";
        var off = await Outings(place).EndAsync(library.Id, LinkBase);
        Assert.Equal((2, 2), (off.Asked!.Children, off.Asked.Emails));
        Assert.Equal(["The email to ana@outing.test didn't go out."], off.Asked.Problems);
        Assert.Equal([("femi@outing.test", "Outing called off for Leo: Public library, Friday, January 15"), ("omar@outing.test", "Outing called off for Maya: Public library, Friday, January 15")], place.Outbox.Take().Order());
        Assert.Equal(["Outing called off for Leo: Public library, Friday, January 15", "Outing called off for Maya: Public library, Friday, January 15"], Pushed(place));

        Assert.Equal(new OutingSaved(null, playground.Id), await Outings(place).EndAsync(playground.Id, LinkBase));
        Assert.Empty(place.Outbox.Take());
        Assert.Empty(Pushed(place));
        var list = (await Outings(place).ListAsync(place.Centre))!;
        Assert.Equal((0, 0, 2), (list.Coming.Count, list.Regular.Count, list.Past.Count));
        Assert.Equal(["Called off by Dana Director on January 12, 2027 at 9:00 AM.", "Ended by Dana Director on January 12, 2027 at 9:00 AM."], list.Past.Select(OutingText.Ended).Order());
        Assert.Empty((await Outings(place, place.Ana).ForFamilyAsync(place.Maya))!.Outings);
        Assert.Empty(await OnTabletAsync(place));
    }

    [Fact]
    public async Task AConsentToARegularPlace_IsSignedAgainEachYear_AndTheCentreReminds()
    {
        var place = await SavedPlaceAsync("Outing yearly");
        var (ana, femi) = (Outings(place, place.Ana), Outings(place, place.Femi));
        var outing = await PlannedAsync(place, Playground, place.Foxes);
        Assert.Null(await ana.AnswerAsync(place.Maya, outing.Id, true, "Ana Santos"));
        place.Outbox.Take();

        // Leo's father hasn't answered: he alone is reminded, once a day.
        var reminded = await Outings(place).RemindAsync(outing.Id, LinkBase);
        Assert.Equal((1, 1), (reminded.Asked!.Children, reminded.Asked.Emails));
        Assert.Equal("Outing yearly centre still needs your answer about this outing for Leo.", Assert.Single(place.Outbox.Sent).Body.Split('\n')[0]);
        Assert.Equal("These families were already reminded today.", (await Outings(place).RemindAsync(outing.Id, LinkBase)).Problem);
        Assert.Null(await femi.AnswerAsync(place.Leo, outing.Id, false, "Femi Okafor"));
        place.Clock.Now = At(9, 0, Today.AddDays(1));
        Assert.Equal("Every family has answered.", (await Outings(place).RemindAsync(outing.Id, LinkBase)).Problem);
        place.Outbox.Take();

        // A month before Maya's year is over it can be signed again; a no stays a no.
        var last = new DateOnly(2028, 1, 11);
        place.Clock.Now = At(9, 0, last.AddDays(-31));
        Assert.Empty(await ana.AwaitedAsync());
        place.Clock.Now = At(9, 0, last.AddDays(-30));
        Assert.Equal([new(place.Maya, 1)], await ana.AwaitedAsync());
        Assert.Empty(await femi.AwaitedAsync());
        Assert.Equal("1 may go, 1 stays at the centre, 1 consent ends soon", (await Outings(place).FindAsync(outing.Id))!.CountsText);
        Assert.Equal(1, (await Outings(place).RemindAsync(outing.Id, LinkBase)).Asked!.Children);
        Assert.All(place.Outbox.Sent, m => Assert.StartsWith("Your consent to this outing for Maya is good until January 11, 2028.", m.Body, StringComparison.Ordinal));

        // The day after, she stays until her mother signs again.
        place.Clock.Now = At(9, 0, last);
        Assert.True(Assert.Single(await OnTabletAsync(place)).MayGo(place.Maya, last));
        place.Clock.Now = At(9, 0, last.AddDays(1));
        Assert.False(Assert.Single(await OnTabletAsync(place)).MayGo(place.Maya, last.AddDays(1)));
        Assert.Equal("Leo Okafor: Stays, Maya Santos: Ended", await StandingAsync(place, outing.Id));
        Assert.Null(await ana.AnswerAsync(place.Maya, outing.Id, true, "Ana Santos"));
        Assert.Equal("Leo Okafor: Stays, Maya Santos: MayGo", await StandingAsync(place, outing.Id));
        Assert.Empty(await ana.AwaitedAsync());

        // Ended a day later, it is shown as it stood then, also years after.
        place.Clock.Now = At(9, 0, last.AddDays(2));
        await Outings(place).EndAsync(outing.Id, LinkBase);
        place.Clock.Now = At(9, 0, last.AddYears(3));
        Assert.Equal("Leo Okafor: Stays, Maya Santos: MayGo", await StandingAsync(place, outing.Id));
    }

    [Fact]
    public async Task AFormOnPaper_IsTypedIn_AndNeverTakesThePlaceOfALaterAnswer()
    {
        var place = await SavedPlaceAsync("Outing paper");
        var office = Outings(place);
        var outing = await PlannedAsync(place, Playground, place.Foxes, place.Bears);
        var monthAgo = Today.AddMonths(-1);

        Assert.Equal("Choose the child.", await office.RecordPaperAsync(outing.Id, place.Zoe, true, "Kim Lee", Today));
        Assert.Equal("Choose what the form says.", await office.RecordPaperAsync(outing.Id, place.Nia, null, "Ada Bello", Today));
        Assert.Equal("Type the name of the parent who signed it.", await office.RecordPaperAsync(outing.Id, place.Nia, true, " ", Today));
        Assert.Equal("The name is longer than 200 characters.", await office.RecordPaperAsync(outing.Id, place.Nia, true, new string('x', 201), Today));
        Assert.Equal("Choose the day it was signed.", await office.RecordPaperAsync(outing.Id, place.Nia, true, "Ada Bello", null));
        Assert.Equal("The day it was signed can't be in the future.", await office.RecordPaperAsync(outing.Id, place.Nia, true, "Ada Bello", Today.AddDays(1)));
        Assert.Equal("That form is more than a year old, so it no longer counts.", await office.RecordPaperAsync(outing.Id, place.Nia, true, "Ada Bello", new(2026, 1, 12)));

        // Signed before Alaga knew of the place, it counts from the day on the form.
        Assert.Null(await office.RecordPaperAsync(outing.Id, place.Nia, true, " Ada Bello ", monthAgo));
        Assert.Null(await office.RecordPaperAsync(outing.Id, place.Nia, true, "Ada Bello", monthAgo));
        var nia = (await office.FindAsync(outing.Id))!.Children.Single(c => c.ChildId == place.Nia);
        Assert.Equal((OutingStanding.MayGo, 1), (nia.Standing, nia.Answers.Count));
        Assert.Equal("Ada Bello, on paper on December 12, 2026 (typed in by Dana Director)", OutingWords.Signed(nia.Answer!));
        // Corrected the same day, by another form or because it was typed in wrong: the one typed in last.
        Assert.Null(await office.RecordPaperAsync(outing.Id, place.Nia, false, "Ada Bello", monthAgo));
        Assert.Equal(OutingStanding.Stays, (await office.FindAsync(outing.Id))!.Children.Single(c => c.ChildId == place.Nia).Standing);

        // Maya's mother said no today in the app: no form from before, or from today, undoes that. One from tomorrow does.
        Assert.Null(await Outings(place, place.Ana).AnswerAsync(place.Maya, outing.Id, false, "Ana Santos"));
        foreach (var day in new[] { monthAgo, Today })
        {
            Assert.Equal("Ana Santos already answered on January 12, 2027, and that stands. A new form has to be signed after that day.",
                await office.RecordPaperAsync(outing.Id, place.Maya, true, "Omar Santos", day));
        }
        place.Clock.Now = At(9, 0, Today.AddDays(1));
        Assert.Null(await office.RecordPaperAsync(outing.Id, place.Maya, true, "Omar Santos", Today.AddDays(1)));
        Assert.Equal("Leo Okafor: NoAnswer, Maya Santos: MayGo, Nia Bello: Stays", await StandingAsync(place, outing.Id));
        // The parent sees who signed, and can take it back at once.
        Assert.Equal("Omar Santos, on paper on January 13, 2027 (typed in by Dana Director)", OutingWords.Signed(Assert.Single((await Outings(place, place.Ana).ForFamilyAsync(place.Maya))!.Outings).Answer!));
        Assert.Null(await Outings(place, place.Ana).AnswerAsync(place.Maya, outing.Id, false, "Ana Santos"));
        Assert.Equal("Leo Okafor: NoAnswer, Maya Santos: Stays, Nia Bello: Stays", await StandingAsync(place, outing.Id));
    }

    [Fact]
    public async Task TheDatabase_KeepsWhatAParentSigned_AndRefusesWhatDoesntFit()
    {
        var place = await SavedPlaceAsync("Outing kept");
        var outing = await PlannedAsync(place, Library, place.Foxes);
        Assert.Null(await Outings(place, place.Ana).AnswerAsync(place.Maya, outing.Id, true, "Ana Santos"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        async Task RefusedAsync(string sql)
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, outing.Id));
            Assert.Equal(51000, error.Number);
        }
        await RefusedAsync("UPDATE OutingConsents SET MayGo = 0 WHERE OutingId = {0}");
        await RefusedAsync("UPDATE OutingConsents SET SignedByName = 'Someone else' WHERE OutingId = {0}");
        await RefusedAsync("DELETE FROM OutingConsents WHERE OutingId = {0}");
        await RefusedAsync("UPDATE Outings SET Place = 'Zoo' WHERE Id = {0}");
        await RefusedAsync("UPDATE Outings SET Supervision = '1 staff' WHERE Id = {0}");
        await RefusedAsync("UPDATE Outings SET Note = 'Something else' WHERE Id = {0}");
        const string end = "UPDATE Outings SET EndedAtUtc = SYSUTCDATETIME(), EndedByName = 'Dana' WHERE Id = {0}";
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE Outings SET RemindedAtUtc = SYSUTCDATETIME() WHERE Id = {0}", outing.Id));
        // Ended once, and never again or taken back.
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(end, outing.Id));
        await RefusedAsync(end);
        await RefusedAsync("UPDATE Outings SET EndedAtUtc = NULL, EndedByName = NULL WHERE Id = {0}");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM OutingRooms WHERE OutingId = {0}", outing.Id);

        Outing Row(OutingPlan plan, Action<Outing>? change = null)
        {
            var row = new Outing
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = plan.Kind, Place = plan.Place, Activity = plan.Activity, Day = plan.Day,
                LeavesAt = plan.LeavesAt, BackAt = plan.BackAt, HowOften = plan.HowOften, Transportation = plan.Transportation, Supervision = plan.Supervision, Contact = plan.Contact,
                CreatedAtUtc = At(8), CreatedByName = "Test",
            };
            change?.Invoke(row);
            return row;
        }
        OutingConsent Signed(Action<OutingConsent> change)
        {
            var row = new OutingConsent
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, OutingId = outing.Id, ChildId = place.Maya, MayGo = true, SignedByName = "Ana Santos", SignedOn = Today,
                RecordedAtUtc = At(8), RecordedByName = "Test",
            };
            change(row);
            return row;
        }
        foreach (var (wrong, constraint) in new (object, string)[]
        {
            (Row(Library with { Day = null }), "CK_Outings_Shape"),
            (Row(Library with { BackAt = Library.LeavesAt }), "CK_Outings_Shape"),
            (Row(Library with { HowOften = "Every week" }), "CK_Outings_Shape"),
            (Row(Playground with { HowOften = null }), "CK_Outings_Shape"),
            (Row(Playground with { Day = Today }), "CK_Outings_Shape"),
            (Row(Library with { Supervision = "" }), "CK_Outings_Words"),
            (Row(Library, r => r.Note = ""), "CK_Outings_Words"),
            (Row(Library, r => r.CreatedByName = ""), "CK_Outings_CreatedByName"),
            (Row(Library, r => r.EndedAtUtc = At(9)), "CK_Outings_Ended"),
            (Row(Library, r => r.EndedByName = "Dana"), "CK_Outings_Ended"),
            (Signed(r => r.SignedByName = " "), "CK_OutingConsents_Signed"),
            // In the app with the parent's account, or typed in by somebody: never both, never neither.
            (Signed(r => r.RecordedByName = null), "CK_OutingConsents_RecordedBy"),
            (Signed(r => r.SignedByUserId = Guid.NewGuid()), "CK_OutingConsents_RecordedBy"),
        })
        {
            await using var other = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
            other.Add(wrong);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
            Assert.Contains(constraint, error.InnerException!.Message);
        }
    }

    [Fact]
    public async Task NobodyElse_SeesAnOuting_PlansOne_OrAnswersForAChild()
    {
        var (place, elsewhere) = (await SavedPlaceAsync("Outing guarded"), await SavedPlaceAsync("Outing stranger"));
        var outing = await PlannedAsync(place, Library, place.Foxes);
        Assert.Null(await Outings(place, place.Ana).AnswerAsync(place.Maya, outing.Id, true, "Ana Santos"));

        // Another child's father, one who may not have Maya, a grandmother who isn't a guardian, another organisation's mother, and staff.
        const string notTheirs = "There's no child here that you can see.";
        foreach (var stranger in new[] { place.Femi, place.Daniel, place.Nana, elsewhere.Ana, place.Director })
        {
            Assert.Null(await Outings(place, stranger).ForFamilyAsync(place.Maya));
            Assert.Equal(notTheirs, await Outings(place, stranger).AnswerAsync(place.Maya, outing.Id, false, "Somebody"));
        }
        // Parents, educators, a billing admin, another centre's director and another organisation's plan nothing here and see no answers.
        foreach (var stranger in new[]
        {
            place.Ana, SignedInDatabase.Person(place.OrganisationId, Role.Educator, place.Centre), SignedInDatabase.Person(place.OrganisationId, Role.BillingAdmin, null),
            SignedInDatabase.Person(place.OrganisationId, Role.Director, elsewhere.Centre), elsewhere.Director,
        })
        {
            var office = Outings(place, stranger);
            Assert.DoesNotContain(place.Centre, (await office.CentresAsync()).Select(c => c.Id));
            Assert.Null(await office.ListAsync(place.Centre));
            Assert.Null(await office.FindAsync(outing.Id));
            Assert.Equal(OutingService.NotAllowed, (await office.PlanAsync(place.Centre, Library, [place.Foxes], LinkBase)).Problem);
            Assert.Equal(OutingService.NotFound, (await office.ChangeAsync(outing.Id, Library with { Place = "Zoo" }, [place.Foxes], LinkBase)).Problem);
            Assert.Equal(OutingService.NotFound, (await office.EndAsync(outing.Id, LinkBase)).Problem);
            Assert.Equal(OutingService.NotFound, (await office.RemindAsync(outing.Id, LinkBase)).Problem);
            Assert.Equal(OutingService.NotFound, await office.RecordPaperAsync(outing.Id, place.Leo, true, "Femi Okafor", Today));
        }
        Assert.Equal("That room isn't at this centre.", (await Outings(elsewhere).PlanAsync(elsewhere.Centre, Library, [place.Foxes], LinkBase)).Problem);
        Assert.Empty(await OnTabletAsync(elsewhere));
        Assert.Equal("Leo Okafor: NoAnswer, Maya Santos: MayGo", await StandingAsync(place, outing.Id));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(elsewhere.OrganisationId));
        Assert.Equal((0, 0, 0), (
            await db.Outings.IgnoreQueryFilters().CountAsync(o => o.CentreId == place.Centre), await db.OutingRooms.IgnoreQueryFilters().CountAsync(r => r.CentreId == place.Centre),
            await db.OutingConsents.IgnoreQueryFilters().CountAsync(c => c.ChildId == place.Maya)));
        foreach (var row in new object[]
        {
            new Outing
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = OutingKind.Regular, Place = "Zoo", Activity = "Animals", HowOften = "Daily",
                Transportation = "Bus", Supervision = "Nobody", Contact = "None", CreatedAtUtc = At(8), CreatedByName = "Outsider",
            },
            new OutingRoom { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, OutingId = outing.Id, RoomId = place.Bears },
            new OutingConsent
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, OutingId = outing.Id, ChildId = place.Leo, MayGo = true, SignedByName = "Outsider", SignedOn = Today,
                RecordedAtUtc = At(8), RecordedByName = "Outsider",
            },
        })
        {
            db.Add(row);
            await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
        }
        // Even past the app's own check, the database refuses another organisation's row (33504: a security policy's block predicate).
        var blocked = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO OutingRooms (Id, OrganisationId, CentreId, OutingId, RoomId) VALUES (NEWID(), {0}, {1}, {2}, {3})", place.OrganisationId, place.Centre, outing.Id, place.Bears));
        Assert.Equal(33504, blocked.Number);
    }
}
