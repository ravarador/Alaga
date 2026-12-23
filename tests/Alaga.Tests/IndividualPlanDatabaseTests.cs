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
using Alaga.Web.IndividualPlans;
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
/// Gaps in the plan, task 6, against SQL Server: a director writes a child's individualized plan, the
/// parent agrees to it, and everyone who works at the centre reads it. What was agreed to and read never
/// changes: a change is another plan, agreed to and read again. Nobody else sees any of it or adds to it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class IndividualPlanDatabaseTests(AspireAppFixture fixture)
{
    // A Tuesday, in Toronto (UTC-5 in winter).
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static DateTimeOffset At(int hour, int minute = 0, DateOnly? day = null) =>
        new DateTimeOffset((day ?? Today).ToDateTime(new(hour, minute)), TimeSpan.FromHours(-5)).ToUniversalTime();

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
            var sent = Sent.Select(m => (m.To, m.Subject)).Order().ToList();
            Sent.Clear();
            return sent;
        }
    }

    /// <summary>
    /// Maya has a severe peanut allergy and mild asthma, Leo a mild milk allergy, and Nia, with no email
    /// address on file, a severe one to eggs. Grace and Tomas work here, Priya starts next week, and Sam
    /// left last week.
    /// </summary>
    /// <param name="Ana">Maya's mother. Maya also has a father who isn't on the pickup list, one who may never have her, and a grandmother who isn't a guardian.</param>
    private sealed record Place(
        Guid OrganisationId, Guid Centre, Guid Maya, Guid Leo, Guid Nia, Guid Grace, Guid Tomas, Guid Priya, Guid Sam,
        ClaimsPrincipal Ana, ClaimsPrincipal Omar, ClaimsPrincipal Daniel, ClaimsPrincipal Nana, ClaimsPrincipal Femi)
    {
        public Clock Clock { get; } = new(At(9));

        public ClassroomChanges Changes { get; } = new();

        /// <summary>The notifications that wait to go to families' phones.</summary>
        public FamilyPushQueue ToPhones { get; } = new();

        public Outbox Outbox { get; } = new();

        public ClaimsPrincipal Director { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, Centre, "Dana Director");
    }

    private async Task<Place> SavedPlaceAsync(string name, string province = Provinces.Ontario)
    {
        var (now, id) = (At(6), Guid.NewGuid());
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = id, Name = $"{name} centre", Province = province, TimeZoneId = "America/Toronto", CreatedAtUtc = now };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = "Foxes", AgeGroup = AgeGroup.Preschool, LicensedCapacity = 12, CreatedAtUtc = now };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = last,
            DateOfBirth = new(2023, 11, 1), StartDate = new(2026, 9, 1), CreatedAtUtc = now,
        };
        var (maya, leo, nia) = (Child("Maya", "Santos"), Child("Leo", "Okafor"), Child("Nia", "Bello"));
        HealthAlert Alert(Child child, HealthAlertKind kind, string named, bool severe, string? instructions = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, ChildId = child.Id, Kind = kind, Name = named, IsSevere = severe, Instructions = instructions, CreatedAtUtc = now,
        };
        StaffMember Staff(string fullName, DateOnly? start = null, DateOnly? end = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, FullName = fullName, Kind = StaffKind.Employee, StartDate = start, EndDate = end, CreatedAtUtc = now,
        };
        var (grace, tomas) = (Staff("Grace Mensah"), Staff("Tomas Cook", start: new(2025, 1, 6)));
        var (priya, sam) = (Staff("Priya Shah", start: Today.AddDays(7)), Staff("Sam Lee", end: Today.AddDays(-7)));

        var people = new List<object>();
        ClaimsPrincipal Person(string fullName, Child child, string relationship, bool guardian = true, PickupPermission pickup = PickupPermission.MayPickUp)
        {
            var user = new AlagaUser { Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@plan.test", Email = $"{Guid.NewGuid():N}@plan.test", DisplayName = fullName, CreatedAtUtc = now };
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = fullName, Email = $"{fullName.Split(' ')[0].ToLowerInvariant()}@plan.test", UserId = user.Id, CreatedAtUtc = now };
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
        var place = new Place(id, centre.Id, maya.Id, leo.Id, nia.Id, grace.Id, tomas.Id, priya.Id, sam.Id,
            Ana: Person("Ana Santos", maya, "Mother"),
            Omar: Person("Omar Santos", maya, "Father", pickup: PickupPermission.NotOnPickupList),
            Daniel: Person("Daniel Lind", maya, "Father", pickup: PickupPermission.MayNotPickUp),
            Nana: Person("Nana Santos", maya, "Grandmother", guardian: false),
            Femi: Person("Femi Okafor", leo, "Father"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, room, maya, leo, nia, grace, tomas, priya, sam);
        db.AddRange(people);
        db.AddRange(
            Alert(maya, HealthAlertKind.MedicalCondition, "Asthma", severe: false, "Blue inhaler in the office"),
            Alert(maya, HealthAlertKind.Allergy, "Peanuts", severe: true, "EpiPen in the red bag"),
            Alert(maya, HealthAlertKind.DietaryNeed, "No pork", severe: false),
            Alert(leo, HealthAlertKind.Allergy, "Milk", severe: false),
            Alert(nia, HealthAlertKind.Allergy, "Eggs", severe: true));
        await db.SaveChangesAsync();
        return place;
    }

    private FamilyService Family(Place place, ClaimsPrincipal user)
    {
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new(database, person, new ChildrenService(database, person, place.Clock, links, new FileSystemPhotoStore(Path.GetTempPath())), links, place.Clock);
    }

    private IndividualPlanService Plans(Place place, ClaimsPrincipal? user = null, BothHaveLooked? together = null)
    {
        user ??= place.Director;
        return new(new SignedInDatabase(fixture, user, together), new CurrentUser { User = user }, place.Clock, place.Outbox, Family(place, user), place.Changes, place.ToPhones);
    }

    /// <summary>What a tablet at the centre has, unlocked by Grace.</summary>
    private async Task<ServerClassroomStore> TabletAsync(Place place)
    {
        async Task<TabletService> TabletsAsync(ClaimsPrincipal user) =>
            new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, new PasswordHasher<StaffMember>(), place.Clock);
        var tablets = await TabletsAsync(place.Director);
        var credential = await tablets.RegisterAsync(place.Centre, $"Tablet {Guid.NewGuid():N}");
        await tablets.SetPinAsync(place.Grace, "2468");
        var user = (await tablets.UnlockAsync((await tablets.IdentifyAsync(credential))!, place.Grace, "2468")).Principal!;
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        return new(database, person, new AttendanceService(database, person, place.Clock), await TabletsAsync(user), place.Changes, plans: Plans(place, user));
    }

    private static readonly IndividualPlanContent Peanuts = new(
        SevereAllergy: true, MedicalNeed: false, "Anaphylactic allergy to peanuts", "Hives, swelling lips, trouble breathing",
        "1. Give the EpiPen Jr. in the thigh.\n2. Call 911.\n3. Call her parents.", "EpiPen Jr. 0.15 mg, in the red bag by the door", "Staff only");

    private static readonly DateOnly Expires = new(2027, 3, 31);

    private async Task<Guid> WrittenAsync(Place place, Guid child, IndividualPlanContent content, DateOnly? expires = null)
    {
        var before = (await Plans(place).FindAsync(child))!.Current?.Id;
        Assert.Null((await Plans(place).SaveAsync(child, content, expires, before, LinkBase)).Problem);
        return (await Plans(place).FindAsync(child))!.Current!.Id;
    }

    private static List<string> Pushed(Place place)
    {
        var notes = new List<string>();
        while (place.ToPhones.Reader.TryRead(out var push))
        {
            Assert.Equal((place.OrganisationId, FamilyNews.IndividualPlan), (push.OrganisationId, push.Kind));
            var note = push.Note();
            Assert.Equal($"/app/family/{Assert.Single(push.ChildIds)}/plan", note.Path);
            notes.Add(note.Text);
        }
        return notes;
    }

    [Fact]
    public async Task APlan_IsWritten_AgreedToByAParent_AndReadByEveryoneWhoWorksThere()
    {
        var place = await SavedPlaceAsync("Plan written");
        var (ana, omar) = (Plans(place, place.Ana), Plans(place, place.Omar));

        // A severe alert calls for a plan, and it starts with what the alerts say already.
        var page = (await Plans(place).FindAsync(place.Maya))!;
        Assert.Equal((PlanNeed.Yes, true, true, "Maya Santos", "Maya", Today), (page.Need, page.CanManage, page.HasEmail, page.ChildName, page.GoesBy, page.Today));
        Assert.Equal(new IndividualPlanContent(true, true, "Allergy: Peanuts; Asthma", "", "EpiPen in the red bag\nBlue inhaler in the office"), page.StartWith);
        Assert.Null(page.Current);
        Assert.Equal((PlanNeed.None, true), ((await Plans(place).FindAsync(place.Leo))!.Need, (await Plans(place).FindAsync(place.Leo))!.HasEmail));
        Assert.False((await Plans(place).FindAsync(place.Nia))!.HasEmail);
        Assert.Empty(await ana.AwaitedAsync());
        Assert.Null((await ana.ForFamilyAsync(place.Maya))!.PlanId);

        // Ontario asks who may carry the medication.
        var saved = await Plans(place).SaveAsync(place.Maya, Peanuts with { CarriedBy = " " }, Expires, null, LinkBase);
        Assert.Equal("Say who may carry the medication, or that nobody does. Ontario asks for it in the plan.", saved.Problem);
        saved = await Plans(place).SaveAsync(place.Maya, Peanuts with { Condition = "  Anaphylactic allergy to peanuts " }, Expires, null, LinkBase);

        // Both of Maya's parents who may see her records hear of it, and no more than that there is one.
        Assert.Equal((null, 2, 0), (saved.Problem, saved.Told!.Emails, saved.Told.Problems.Count));
        Assert.All(place.Outbox.Sent, m =>
        {
            Assert.Equal($"https://alaga.example/app/family/{place.Maya}/plan", m.Link);
            Assert.DoesNotContain("peanut", m.Subject + m.Body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("EpiPen", m.Subject + m.Body, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Equal([("ana@plan.test", "Please read Maya's individualized plan"), ("omar@plan.test", "Please read Maya's individualized plan")], place.Outbox.Take());
        Assert.Equal(["Please read Maya's individualized plan"], Pushed(place));

        // It waits on each parent's own page.
        Assert.Equal([place.Maya], await ana.AwaitedAsync());
        Assert.Equal([place.Maya], await omar.AwaitedAsync());
        var shown = (await ana.ForFamilyAsync(place.Maya))!;
        Assert.Equal((Peanuts, Expires, "Dana Director", true), (shown.Content, shown.MedicationExpiresOn, shown.WrittenBy, shown.IsAwaited));

        // The office waits for a parent, and for everyone who works here now.
        page = (await Plans(place).FindAsync(place.Maya))!;
        var plan = page.Current!;
        Assert.Equal((Peanuts, Expires, "Dana Director", null), (plan.Content, plan.MedicationExpiresOn, plan.WrittenBy, plan.Agreed));
        Assert.Equal(["Grace Mensah", "Tomas Cook"], plan.Unread.Select(r => r.FullName));

        // She agrees: the office and the tablets hear of it at once.
        var heard = new SemaphoreSlim(0);
        using (place.Changes.Watch(place.Centre, () => Task.FromResult(heard.Release())))
        {
            Assert.Null(await ana.AgreeAsync(place.Maya, plan.Id, "  Ana Santos "));
            Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        // Sent twice, it is kept once.
        Assert.Null(await ana.AgreeAsync(place.Maya, plan.Id, "Ana Santos"));
        Assert.Empty(await ana.AwaitedAsync());
        Assert.Empty(await omar.AwaitedAsync());
        plan = (await Plans(place).FindAsync(place.Maya))!.Current!;
        Assert.Equal("Ana Santos (Mother), in the app on January 12, 2027", IndividualPlanWords.Signed(Assert.Single(plan.Agreements)));
        Assert.False((await omar.ForFamilyAsync(place.Maya))!.IsAwaited);

        // The tablet has the whole plan, and Grace says on it that she read it.
        var tablet = await TabletAsync(place);
        var day = await tablet.LoadDayAsync();
        var onTablet = day.PlanOf(place.Maya)!;
        Assert.Equal((plan.Id, Peanuts, Expires, "Ana Santos", 0), (onTablet.Id, onTablet.Content, onTablet.MedicationExpiresOn, onTablet.Agreed!.SignedBy, onTablet.ReadBy.Count));
        Assert.Null(day.PlanOf(place.Leo));
        // The tablet's screen may still name whoever unlocked it before: nothing is recorded, for either of them.
        Assert.Equal(
            ClassroomSaveResult.Refuse("Someone else unlocked this tablet. Check the name on the button, then press it again."),
            await tablet.ReadPlanAsync(plan.Id, place.Tomas));
        Assert.Empty((await tablet.LoadDayAsync()).PlanOf(place.Maya)!.ReadBy);
        Assert.Equal(ClassroomSaveResult.Ok, await tablet.ReadPlanAsync(plan.Id, place.Grace));
        Assert.Equal(ClassroomSaveResult.Ok, await tablet.ReadPlanAsync(plan.Id, place.Grace));
        Assert.Equal([place.Grace], (await tablet.LoadDayAsync()).PlanOf(place.Maya)!.ReadBy);

        // The cook has no tablet, so the director writes it down. Who isn't here yet, or any more, doesn't have to.
        Assert.Null(await Plans(place).RecordReadingAsync(plan.Id, place.Tomas));
        Assert.Equal("That person doesn't work at this centre.", await Plans(place).RecordReadingAsync(plan.Id, place.Priya));
        Assert.Equal("That person doesn't work at this centre.", await Plans(place).RecordReadingAsync(plan.Id, place.Sam));
        plan = (await Plans(place).FindAsync(place.Maya))!.Current!;
        Assert.Empty(plan.Unread);
        Assert.Equal([("Grace Mensah", null), ("Tomas Cook", "Dana Director")], plan.Readers.Select(r => (r.FullName, r.RecordedBy)));

        // The log says all of it.
        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        var written = lines.Single(l => l.Summary == "Individualized plan written: Maya Santos").Details;
        Assert.Contains("What it is for: A severe allergy (anaphylaxis)", written);
        Assert.Contains("Medication: EpiPen Jr. 0.15 mg, in the red bag by the door\nIt expires on March 31, 2027.", written);
        var agreed = lines.Single(l => l.Summary == "A parent agreed to an individualized plan: Maya Santos");
        Assert.Equal(("Ana Santos", "America/Toronto"), (agreed.Who, agreed.Zone.Id));
        Assert.Equal(["Signed by: Ana Santos", "Signed on: 2027-01-12"], agreed.Details);
        Assert.Equal([["By: Tomas Cook", "Written down by: Dana Director"], ["By: Grace Mensah"]], lines.Where(l => l.Summary == "Individualized plan read: Maya Santos").Select(l => l.Details.ToArray()));
    }

    [Fact]
    public async Task WhatWasAgreedTo_NeverChanges_SoAChangeIsAnotherPlan()
    {
        var place = await SavedPlaceAsync("Plan changed");
        var ana = Plans(place, place.Ana);
        var first = await WrittenAsync(place, place.Maya, Peanuts, Expires);
        Assert.Null(await ana.AgreeAsync(place.Maya, first, "Ana Santos"));
        Assert.Null(await Plans(place).RecordReadingAsync(first, place.Grace));
        place.Outbox.Take();
        Pushed(place);

        // A new EpiPen is only a new date: it is the same plan, and nobody is asked.
        Assert.Equal(new PlanSaved(null), await Plans(place).SaveAsync(place.Maya, Peanuts with { Note = " " }, new(2028, 6, 30), first, LinkBase));
        Assert.Null(await Plans(place).SetExpiryAsync(first, new(2028, 7, 31)));
        var plan = (await Plans(place).FindAsync(place.Maya))!.Current!;
        Assert.Equal((first, new DateOnly(2028, 7, 31), "Ana Santos", 1), (plan.Id, plan.MedicationExpiresOn, plan.Agreed!.SignedBy, plan.Unread.Count));
        Assert.Empty(place.Outbox.Take());

        // Another dose is something else than what Ana agreed to and Grace read.
        var bigger = Peanuts with { Medication = "EpiPen 0.3 mg, in the red bag by the door" };
        var changed = await Plans(place).SaveAsync(place.Maya, bigger, new(2028, 7, 31), first, LinkBase);
        Assert.Equal((null, 2), (changed.Problem, changed.Told!.Emails));
        Assert.All(place.Outbox.Sent, m => Assert.StartsWith("Plan changed centre has changed Maya's individualized plan. Please read it as it is now, and agree to it again.", m.Body, StringComparison.Ordinal));
        place.Outbox.Take();
        var page = (await Plans(place).FindAsync(place.Maya))!;
        Assert.Equal((bigger, 0, 2), (page.Current!.Content, page.Current.Agreements.Count, page.Current.Unread.Count));
        var before = Assert.Single(page.Earlier);
        Assert.Equal((first, true, "Dana Director", "Ana Santos"), (before.Id, before.IsReplaced, before.EndedBy, before.Agreed!.SignedBy));
        Assert.Equal(["Grace Mensah"], before.Readers.Select(r => r.FullName));

        // On a page she had open, Ana can't agree to the old one; nor does anyone change it, or say they read it.
        Assert.Equal("The centre changed or ended this plan. Here is what holds now.", await ana.AgreeAsync(place.Maya, first, "Ana Santos"));
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, (await Plans(place).SaveAsync(place.Maya, Peanuts, null, first, LinkBase)).Problem);
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, await Plans(place).SetExpiryAsync(first, null));
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, (await Plans(place).EndAsync(first, LinkBase)).Problem);
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, (await Plans(place).RemindAsync(first, LinkBase)).Problem);
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, await Plans(place).RecordPaperAsync(first, "Ana Santos", Today));
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, await Plans(place).RecordReadingAsync(first, place.Tomas));
        var tablet = await TabletAsync(place);
        Assert.Equal(ClassroomSaveResult.Refuse("This plan has changed. Read it as it is now."), await tablet.ReadPlanAsync(first, place.Grace));

        // A plan that isn't complete, or a date for medication that isn't in it.
        var second = page.Current.Id;
        Assert.Equal("Say what staff do when it happens.", (await Plans(place).SaveAsync(place.Maya, bigger with { Steps = "" }, null, second, LinkBase)).Problem);
        Assert.Equal("Say which medication expires on that day, and where it is kept.", (await Plans(place).SaveAsync(place.Maya, bigger with { Medication = null }, Expires, second, LinkBase)).Problem);

        // She has grown out of it: the family is told, and nothing holds any more.
        Assert.Null((await Plans(place).EndAsync(second, LinkBase)).Problem);
        Assert.Equal([("ana@plan.test", "Maya's individualized plan has ended"), ("omar@plan.test", "Maya's individualized plan has ended")], place.Outbox.Take());
        Assert.Equal(["Please read Maya's individualized plan", "Maya's individualized plan has ended"], Pushed(place));
        page = (await Plans(place).FindAsync(place.Maya))!;
        Assert.Null(page.Current);
        Assert.Equal([(second, false), (first, true)], page.Earlier.Select(p => (p.Id, p.IsReplaced)));
        Assert.Null((await ana.ForFamilyAsync(place.Maya))!.PlanId);
        Assert.Empty(await ana.AwaitedAsync());
        Assert.Empty((await tablet.LoadDayAsync()).Plans!);
        // And another can be written later.
        await WrittenAsync(place, place.Maya, Peanuts);

        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        Assert.Equal(["It expires on July 31, 2028.", "It expires on June 30, 2028."], lines.Where(l => l.Summary == "New date for the medication in an individualized plan: Maya Santos").Select(l => l.Details.Single()));
        Assert.Contains("Medication: EpiPen 0.3 mg, in the red bag by the door\nIt expires on July 31, 2028.", lines.Single(l => l.Summary == "Individualized plan changed: Maya Santos").Details);
        Assert.Equal(2, lines.Count(l => l.Summary == "Individualized plan ended: Maya Santos" && l.Details.SequenceEqual(["By: Dana Director"])));
    }

    [Fact]
    public async Task TwoDirectorsAtOnce_LeaveOnePlan_AndTheOtherIsTold()
    {
        var place = await SavedPlaceAsync("Plan at once");
        async Task<PlanSaved[]> TogetherAsync(Guid? replaces, params string[] conditions)
        {
            var together = new BothHaveLooked();
            return await Task.WhenAll(conditions.Select(c => Plans(place, together: together).SaveAsync(place.Maya, Peanuts with { Condition = c }, null, replaces, LinkBase)));
        }

        // The first plan, written by two at the same time, and then a change to it.
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, Assert.Single(await TogetherAsync(null, "Peanuts", "Nuts"), s => s.Problem is not null).Problem);
        var first = (await Plans(place).FindAsync(place.Maya))!;
        Assert.Empty(first.Earlier);
        Assert.Equal(IndividualPlanService.ChangedMeanwhile, Assert.Single(await TogetherAsync(first.Current!.Id, "All nuts", "Sesame"), s => s.Problem is not null).Problem);
        Assert.Equal([first.Current.Id], (await Plans(place).FindAsync(place.Maya))!.Earlier.Select(p => p.Id));
        // The family heard of each plan that holds, and not of the others.
        Assert.Equal(4, place.Outbox.Take().Count);
    }

    [Fact]
    public async Task AnAgreementLastsAYear_AndTheCentreReminds()
    {
        var place = await SavedPlaceAsync("Plan yearly");
        var ana = Plans(place, place.Ana);
        var plan = await WrittenAsync(place, place.Maya, Peanuts);
        place.Outbox.Take();

        // Nobody has agreed: reminded once a day at most.
        var reminded = await Plans(place).RemindAsync(plan, LinkBase);
        Assert.Equal((null, 2), (reminded.Problem, reminded.Told!.Emails));
        Assert.All(place.Outbox.Sent, m => Assert.StartsWith("Plan yearly centre still needs a parent to read Maya's individualized plan and agree to it.", m.Body, StringComparison.Ordinal));
        place.Outbox.Take();
        Assert.Equal("The family was already reminded today.", (await Plans(place).RemindAsync(plan, LinkBase)).Problem);
        Assert.NotNull((await Plans(place).FindAsync(place.Maya))!.Current!.RemindedAt);
        place.Clock.Now = At(9, day: Today.AddDays(1));
        Assert.Null((await Plans(place).RemindAsync(plan, LinkBase)).Problem);
        Assert.Null(await ana.AgreeAsync(place.Maya, plan, "Ana Santos"));
        Assert.Equal("A parent has agreed to this plan already.", (await Plans(place).RemindAsync(plan, LinkBase)).Problem);
        place.Outbox.Take();

        // Agreed on January 13, 2027, so good to January 12, 2028: from a month before, it is time to go through it again.
        place.Clock.Now = At(9, day: new(2027, 12, 12));
        Assert.Empty(await ana.AwaitedAsync());
        place.Clock.Now = At(9, day: new(2027, 12, 13));
        Assert.Equal([place.Maya], await ana.AwaitedAsync());
        Assert.Null((await Plans(place).RemindAsync(plan, LinkBase)).Problem);
        Assert.All(place.Outbox.Sent, m => Assert.StartsWith("It is about a year since a parent agreed to Maya's individualized plan.", m.Body, StringComparison.Ordinal));
        Assert.Null(await ana.AgreeAsync(place.Maya, plan, "Ana Santos"));
        Assert.Empty(await ana.AwaitedAsync());
        Assert.Equal([new DateOnly(2027, 12, 13), new DateOnly(2027, 1, 13)], (await Plans(place).FindAsync(place.Maya))!.Current!.Agreements.Select(a => a.SignedOn));
    }

    [Fact]
    public async Task AFormOnPaper_IsTypedIn_AsItWasSigned()
    {
        var place = await SavedPlaceAsync("Plan on paper");
        var plan = await WrittenAsync(place, place.Nia, Peanuts with { Condition = "Eggs" });
        // Nobody's address is on file for Nia, so nothing went out.
        Assert.Empty(place.Outbox.Take());

        place.Clock.Now = At(9, day: Today.AddDays(3));
        Assert.Equal("Type the name of the parent who signed it.", await Plans(place).RecordPaperAsync(plan, " ", Today));
        Assert.Equal("Choose the day it was signed.", await Plans(place).RecordPaperAsync(plan, "Ife Bello", null));
        Assert.Equal("The day it was signed can't be in the future.", await Plans(place).RecordPaperAsync(plan, "Ife Bello", Today.AddDays(4)));
        Assert.Equal("This plan was written after that day. The parent has to sign it as it is now.", await Plans(place).RecordPaperAsync(plan, "Ife Bello", Today.AddDays(-1)));
        Assert.Null(await Plans(place).RecordPaperAsync(plan, " Ife Bello ", Today.AddDays(1)));
        Assert.Null(await Plans(place).RecordPaperAsync(plan, "Ife Bello", Today.AddDays(1)));
        var agreed = Assert.Single((await Plans(place).FindAsync(place.Nia))!.Current!.Agreements);
        Assert.Equal("Ife Bello, on paper on January 13, 2027 (typed in by Dana Director)", IndividualPlanWords.Signed(agreed));
    }

    [Fact]
    public async Task TheDatabase_KeepsWhatWasAgreedTo_AndRefusesWhatDoesntFit()
    {
        var place = await SavedPlaceAsync("Plan kept");
        var plan = await WrittenAsync(place, place.Maya, Peanuts, Expires);
        Assert.Null(await Plans(place, place.Ana).AgreeAsync(place.Maya, plan, "Ana Santos"));
        Assert.Null(await Plans(place).RecordReadingAsync(plan, place.Grace));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        async Task RefusedAsync(string sql)
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, plan));
            Assert.Equal(51000, error.Number);
        }
        await RefusedAsync("UPDATE IndividualPlanAgreements SET SignedByName = 'Someone else' WHERE PlanId = {0}");
        await RefusedAsync("DELETE FROM IndividualPlanAgreements WHERE PlanId = {0}");
        await RefusedAsync("UPDATE IndividualPlanReadings SET ReadAtUtc = SYSUTCDATETIME() WHERE PlanId = {0}");
        await RefusedAsync("DELETE FROM IndividualPlanReadings WHERE PlanId = {0}");
        await RefusedAsync("UPDATE IndividualPlans SET Steps = 'Wait' WHERE Id = {0}");
        await RefusedAsync("UPDATE IndividualPlans SET Medication = NULL, MedicationExpiresOn = NULL WHERE Id = {0}");
        await RefusedAsync("UPDATE IndividualPlans SET MedicalNeed = 1 WHERE Id = {0}");
        await RefusedAsync("UPDATE IndividualPlans SET Note = 'Something else' WHERE Id = {0}");
        const string end = "UPDATE IndividualPlans SET EndedAtUtc = SYSUTCDATETIME(), EndedByName = 'Dana' WHERE Id = {0}";
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE IndividualPlans SET MedicationExpiresOn = '2028-01-31', RemindedAtUtc = SYSUTCDATETIME() WHERE Id = {0}", plan));
        // Ended once, and nothing about it changes afterwards.
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(end, plan));
        await RefusedAsync(end);
        await RefusedAsync("UPDATE IndividualPlans SET EndedAtUtc = NULL, EndedByName = NULL WHERE Id = {0}");
        await RefusedAsync("UPDATE IndividualPlans SET MedicationExpiresOn = NULL WHERE Id = {0}");

        IndividualPlan Row(Action<IndividualPlan>? change = null)
        {
            var row = new IndividualPlan
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, ChildId = place.Nia, SevereAllergy = true, Condition = "Eggs", Signs = "Hives", Steps = "Call 911",
                CreatedAtUtc = At(8), CreatedByName = "Test",
            };
            change?.Invoke(row);
            return row;
        }
        IndividualPlanAgreement Signed(Action<IndividualPlanAgreement> change)
        {
            var row = new IndividualPlanAgreement
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, PlanId = plan, SignedByName = "Ana Santos", SignedOn = Today, RecordedAtUtc = At(8), RecordedByName = "Test",
            };
            change(row);
            return row;
        }
        await using (var own = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId)))
        {
            own.Add(Row(r => r.ChildId = place.Leo));
            await own.SaveChangesAsync();
        }
        foreach (var (wrong, constraint) in new (object, string)[]
        {
            (Row(r => r.SevereAllergy = false), "CK_IndividualPlans_For"),
            (Row(r => r.Steps = ""), "CK_IndividualPlans_Words"),
            (Row(r => r.Away = ""), "CK_IndividualPlans_Words"),
            (Row(r => r.MedicationExpiresOn = Today), "CK_IndividualPlans_Expires"),
            (Row(r => r.CreatedByName = ""), "CK_IndividualPlans_CreatedByName"),
            (Row(r => r.EndedAtUtc = At(9)), "CK_IndividualPlans_Ended"),
            (Row(r => r.EndedByName = "Dana"), "CK_IndividualPlans_Ended"),
            // One at a time, and none in the place of another child's.
            (Row(r => r.ChildId = place.Leo), "IX_IndividualPlans_OneAtATime"),
            (Row(r => (r.ReplacesId, r.EndedAtUtc, r.EndedByName) = (plan, At(9), "Dana")), "FK_IndividualPlans_IndividualPlans_ChildId_ReplacesId"),
            (Signed(r => r.SignedByName = " "), "CK_IndividualPlanAgreements_Signed"),
            // In the app with the parent's account, or typed in by somebody: never both, never neither.
            (Signed(r => r.RecordedByName = null), "CK_IndividualPlanAgreements_RecordedBy"),
            (Signed(r => r.SignedByUserId = Guid.NewGuid()), "CK_IndividualPlanAgreements_RecordedBy"),
            (new IndividualPlanReading { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, PlanId = plan, StaffMemberId = place.Tomas, ReadAtUtc = At(8), RecordedByName = "" }, "CK_IndividualPlanReadings_RecordedByName"),
            (new IndividualPlanReading { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, PlanId = plan, StaffMemberId = place.Grace, ReadAtUtc = At(8) }, "IX_IndividualPlanReadings_PlanId_StaffMemberId"),
        })
        {
            await using var other = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
            other.Add(wrong);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
            Assert.Contains(constraint, error.InnerException!.Message);
        }
    }

    [Fact]
    public async Task NobodyElse_SeesAPlan_WritesOne_OrAgreesToIt()
    {
        var (place, elsewhere) = (await SavedPlaceAsync("Plan guarded"), await SavedPlaceAsync("Plan stranger"));
        var plan = await WrittenAsync(place, place.Maya, Peanuts, Expires);

        // Another child's father, one who may not have Maya, a grandmother who isn't a guardian, another organisation's mother, and staff.
        foreach (var stranger in new[] { place.Femi, place.Daniel, place.Nana, elsewhere.Ana, place.Director })
        {
            Assert.Null(await Plans(place, stranger).ForFamilyAsync(place.Maya));
            Assert.Equal(IndividualPlanService.NotFound, await Plans(place, stranger).AgreeAsync(place.Maya, plan, "Somebody"));
            Assert.Empty(await Plans(place, stranger).AwaitedAsync());
        }
        // An educator at the centre reads it and changes nothing. A parent, a billing admin, another centre's director and another organisation's see nothing.
        var educator = SignedInDatabase.Person(place.OrganisationId, Role.Educator, place.Centre);
        var read = (await Plans(place, educator).FindAsync(place.Maya))!;
        Assert.Equal((false, plan), (read.CanManage, read.Current!.Id));
        foreach (var (stranger, answer) in new[]
        {
            (educator, IndividualPlanService.NotAllowed), (place.Ana, IndividualPlanService.NotFound),
            (SignedInDatabase.Person(place.OrganisationId, Role.BillingAdmin, null), IndividualPlanService.NotFound),
            (SignedInDatabase.Person(place.OrganisationId, Role.Director, elsewhere.Centre), IndividualPlanService.NotFound), (elsewhere.Director, IndividualPlanService.NotFound),
        })
        {
            var office = Plans(place, stranger);
            Assert.Equal(stranger == educator, await office.FindAsync(place.Maya) is not null);
            Assert.Equal(answer, (await office.SaveAsync(place.Maya, Peanuts with { Condition = "Nothing" }, null, plan, LinkBase)).Problem);
            Assert.Equal(answer, (await office.SaveAsync(place.Leo, Peanuts, null, null, LinkBase)).Problem);
            Assert.Equal(answer, await office.SetExpiryAsync(plan, null));
            Assert.Equal(answer, (await office.EndAsync(plan, LinkBase)).Problem);
            Assert.Equal(answer, (await office.RemindAsync(plan, LinkBase)).Problem);
            Assert.Equal(answer, await office.RecordPaperAsync(plan, "Ana Santos", Today));
            Assert.Equal(answer, await office.RecordReadingAsync(plan, place.Grace));
            // Only on a tablet, by who unlocked it.
            Assert.Equal("This can't be written down here.", await office.ReadOnTabletAsync(place.Centre, plan, place.Grace));
        }
        var tablet = await TabletAsync(elsewhere);
        Assert.Empty((await tablet.LoadDayAsync()).Plans!);
        Assert.Equal("This plan has changed. Read it as it is now.", (await tablet.ReadPlanAsync(plan, elsewhere.Grace)).Reason);
        var kept = (await Plans(place).FindAsync(place.Maya))!.Current!;
        Assert.Equal((plan, Expires, 0, 2), (kept.Id, kept.MedicationExpiresOn, kept.Agreements.Count, kept.Unread.Count));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(elsewhere.OrganisationId));
        Assert.Equal(0, await db.IndividualPlans.IgnoreQueryFilters().CountAsync(p => p.ChildId == place.Maya));
        foreach (var row in new object[]
        {
            new IndividualPlan
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, ChildId = place.Leo, SevereAllergy = true, Condition = "Milk", Signs = "None", Steps = "Nothing",
                CreatedAtUtc = At(8), CreatedByName = "Outsider",
            },
            new IndividualPlanAgreement { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, PlanId = plan, SignedByName = "Outsider", SignedOn = Today, RecordedAtUtc = At(8), RecordedByName = "Outsider" },
            new IndividualPlanReading { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, PlanId = plan, StaffMemberId = place.Grace, ReadAtUtc = At(8) },
        })
        {
            db.Add(row);
            await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
        }
        // Even past the app's own check, the database refuses another organisation's row (33504: a security policy's block predicate).
        foreach (var sql in new[]
        {
            "INSERT INTO IndividualPlanAgreements (Id, OrganisationId, PlanId, SignedByName, SignedOn, RecordedAtUtc, RecordedByName) VALUES (NEWID(), {0}, {1}, 'Outsider', '2027-01-12', SYSUTCDATETIME(), 'Outsider')",
            "INSERT INTO IndividualPlanReadings (Id, OrganisationId, PlanId, StaffMemberId, ReadAtUtc) VALUES (NEWID(), {0}, {1}, {2}, SYSUTCDATETIME())",
        })
        {
            Assert.Equal(33504, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, place.OrganisationId, plan, place.Grace))).Number);
        }
    }
}
