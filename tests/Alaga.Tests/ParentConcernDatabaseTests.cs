using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Concerns;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 11, against SQL Server: a parent raises a concern, whoever runs the centre answers
/// by the day its policy says, and both sides read what is theirs to read. One about someone who runs the
/// centre is for the owner alone. What was said never changes.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ParentConcernDatabaseTests(AspireAppFixture fixture)
{
    // A Tuesday, in Toronto (UTC-5 in winter).
    private static readonly DateOnly Today = new(2027, 1, 12);

    private const string LinkBase = "https://alaga.example/";

    private const string Coat = "Maya came home without her coat on Monday, and it was minus 15.";

    private static DateTimeOffset At(int hour, int minute = 0, DateOnly? day = null) =>
        new DateTimeOffset((day ?? Today).ToDateTime(new(hour, minute)), TimeSpan.FromHours(-5)).ToUniversalTime();

    /// <summary>A clock that moves on a little each time it is read, so what is written later is later.</summary>
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now = Now.AddMilliseconds(10);
    }

    private sealed class Outbox : IEmailSender
    {
        private readonly List<EmailMessage> sent = [];

        /// <summary>A mailbox that takes nothing.</summary>
        public string? Broken { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (message.To == Broken)
            {
                throw new InvalidOperationException("Mailbox unavailable");
            }
            // None says who raised it, about whom, or what anybody wrote.
            Assert.All(new[] { "Ana", "Santos", "Maya", "coat", "gate", "cubby", "Dana" }, w => Assert.DoesNotContain(w, message.Subject + message.Body, StringComparison.OrdinalIgnoreCase));
            sent.Add(message);
            return Task.CompletedTask;
        }

        /// <summary>Who got which subject and link since the last look, in order.</summary>
        public List<(string To, string Subject, string? Link)> Take()
        {
            var taken = sent.Select(m => (m.To, m.Subject, m.Link)).Order().ToList();
            sent.Clear();
            return taken;
        }
    }

    /// <summary>
    /// Maya goes to the main centre with Leo, and Wes to the one in the west. Each centre has a director, and
    /// a regional manager has the main one alone.
    /// </summary>
    /// <param name="Ana">Maya's mother. Maya also has a father, one who may never have her, and a grandmother who isn't a guardian.</param>
    private sealed record Place(
        Guid OrganisationId, Guid Centre, Guid West, Guid Maya, Guid Leo, Guid Wes, Guid AnaContact, Guid NanaContact,
        ClaimsPrincipal Ana, ClaimsPrincipal Omar, ClaimsPrincipal Daniel, ClaimsPrincipal Nana, ClaimsPrincipal Femi)
    {
        public Clock Clock { get; } = new(At(9));

        public FamilyPushQueue ToPhones { get; } = new();

        public Outbox Outbox { get; } = new();

        public ClaimsPrincipal Director { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, Centre, "Dana Director");

        public ClaimsPrincipal Manager { get; } = SignedInDatabase.Person(OrganisationId, Role.RegionalManager, Centre, "Remy Region");

        public ClaimsPrincipal WestDirector { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, West, "Wilma West");

        public ClaimsPrincipal Owner { get; } = SignedInDatabase.Person(OrganisationId, Role.Owner, null, "Olivia Owner");

        public ClaimsPrincipal Educator { get; } = SignedInDatabase.Person(OrganisationId, Role.Educator, Centre, "Grace Mensah");
    }

    private async Task<Place> SavedPlaceAsync(string name, bool withDirectors = true)
    {
        var (now, id) = (At(6), Guid.NewGuid());
        Centre Centre(string named) => new() { Id = Guid.NewGuid(), OrganisationId = id, Name = named, TimeZoneId = "America/Toronto", CreatedAtUtc = now };
        var (centre, west) = (Centre($"{name} main"), Centre($"{name} west"));
        Child Child(string first, string last, Centre at) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = at.Id, FirstName = first, LastName = last, DateOfBirth = new(2023, 11, 1), StartDate = new(2026, 9, 1), CreatedAtUtc = now,
        };
        var (maya, leo, wes) = (Child("Maya", "Santos", centre), Child("Leo", "Okafor", centre), Child("Wes", "Webb", west));
        var people = new List<object>();
        AlagaUser User(string fullName, string email, string? language = null) =>
            new() { Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@concern.test", Email = email, DisplayName = fullName, Language = language, CreatedAtUtc = now };
        (ClaimsPrincipal Person, Guid Contact) Parent(string fullName, Child child, string relationship, bool guardian = true, PickupPermission pickup = PickupPermission.MayPickUp)
        {
            var user = User(fullName, $"{fullName.Split(' ')[0].ToLowerInvariant()}.{id:N}@concern.test");
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = fullName, UserId = user.Id, CreatedAtUtc = now };
            people.AddRange([user, contact, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = id, ChildId = child.Id, ContactId = contact.Id, Relationship = relationship, IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            }]);
            var person = SignedInDatabase.Person(id, Role.Parent, centreId: null, fullName);
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
            return (person, contact.Id);
        }
        void Staff(string mailbox, Role role, Centre? at, string? language = null)
        {
            var user = User(mailbox, $"{mailbox}@{name.Replace(' ', '-').ToLowerInvariant()}.test", language);
            people.AddRange([user, new RoleAssignment { Id = Guid.NewGuid(), OrganisationId = id, UserId = user.Id, Role = role, CentreId = at?.Id, CreatedAtUtc = now }]);
        }
        Staff("owner", Role.Owner, null);
        Staff("teacher", Role.Educator, centre);
        Staff("west", Role.Director, west);
        if (withDirectors)
        {
            Staff("director", Role.Director, centre);
            Staff("region", Role.RegionalManager, centre, "fr");
        }
        var (ana, nana) = (Parent("Ana Santos", maya, "Mother"), Parent("Nana Santos", maya, "Grandmother", guardian: false));
        var place = new Place(id, centre.Id, west.Id, maya.Id, leo.Id, wes.Id, ana.Contact, nana.Contact, ana.Person,
            Omar: Parent("Omar Santos", maya, "Father", pickup: PickupPermission.NotOnPickupList).Person,
            Daniel: Parent("Daniel Lind", maya, "Father", pickup: PickupPermission.MayNotPickUp).Person,
            nana.Person,
            Femi: Parent("Femi Okafor", leo, "Father").Person);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, west, maya, leo, wes);
        db.AddRange(people);
        await db.SaveChangesAsync();
        return place;
    }

    private ParentConcernService Concerns(Place place, ClaimsPrincipal? user = null)
    {
        user ??= place.Director;
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        var family = new FamilyService(database, person, new ChildrenService(database, person, place.Clock, links, new FileSystemPhotoStore(Path.GetTempPath())), links, place.Clock);
        return new(database, person, place.Clock, place.Outbox, NullLogger<ParentConcernService>.Instance, family, place.ToPhones);
    }

    /// <summary>Ana raises a concern on her page. Returns its id.</summary>
    private async Task<Guid> RaisedAsync(Place place, string text = Coat, bool ownerOnly = false, Guid? child = null)
    {
        var id = Guid.NewGuid();
        Assert.Null(await Concerns(place, place.Ana).RaiseAsync(id, place.Centre, child, ownerOnly, text, LinkBase));
        return id;
    }

    private async Task<FamilyConcern> AtHomeAsync(Place place, Guid id) => (await Concerns(place, place.Ana).MineAsync())!.Concerns.Single(c => c.Id == id);

    private async Task<string[]> OpenAsync(Place place, ClaimsPrincipal? user = null) =>
        [.. (await Concerns(place, user).ListAsync(place.Centre))!.Open.Select(c => $"{c.RaisedBy}: {c.StandingText}")];

    private async Task<IReadOnlyList<AuditLine>> LogAsync(Place place, ClaimsPrincipal user) =>
        (await new AuditLogReader(new SignedInDatabase(fixture, user), new CurrentUser { User = user }).PageAsync(null)).Lines
            .Where(l => l.Summary.Contains("concern", StringComparison.Ordinal)).ToList();

    private async Task<InspectionDashboard> InspectionAsync(Place place, ClaimsPrincipal user, DateOnly day) =>
        (await new InspectionService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, place.Clock).DashboardAsync(place.Centre, day, day))!;

    private static List<string> Pushed(Place place)
    {
        var notes = new List<string>();
        while (place.ToPhones.Reader.TryRead(out var push))
        {
            Assert.Equal((place.OrganisationId, FamilyNews.Concern), (push.OrganisationId, push.Kind));
            var note = push.Note();
            Assert.Equal("/app/family/concerns", note.Path);
            notes.Add(note.Text);
        }
        return notes;
    }

    private async Task ChangeAsync(Func<Alaga.Data.AlagaDbContext, Task> change)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        await change(db);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task AParentRaisesAConcern_TheDirectorAnswers_AndEachReadsWhatIsTheirs()
    {
        var place = await SavedPlaceAsync("Concern told");
        var (ana, director) = (Concerns(place, place.Ana), Concerns(place));
        const string domain = "concern-told.test";

        // What she can raise it about, and when she hears.
        var page = (await ana.MineAsync())!;
        Assert.Equal([("Concern told main", Provinces.Ontario, 2)], page.Centres);
        Assert.Equal([(place.Centre, (Guid?)place.Maya, "Maya Santos"), (place.Centre, null, null)], page.Subjects.Select(s => (s.CentreId, s.ChildId, s.ChildName)));
        Assert.Empty(page.Concerns);

        Assert.Equal("Write what you want the centre to know.", await ana.RaiseAsync(Guid.NewGuid(), place.Centre, place.Maya, false, "  ", LinkBase));
        var id = Guid.NewGuid();
        Assert.Null(await ana.RaiseAsync(id, place.Centre, place.Maya, false, $"  {Coat} ", LinkBase));
        // The same form sent twice counts once.
        Assert.Null(await ana.RaiseAsync(id, place.Centre, place.Maya, false, Coat, LinkBase));

        // Those who run her centre hear of it, each in their language; not the owner, the educator or the other centre.
        Assert.Equal(
            [
                ($"director@{domain}", "A parent raised a concern: Concern told main", $"https://alaga.example/app/concerns/{id}"),
                ($"region@{domain}", "Un parent a soulevé une préoccupation : Concern told main", $"https://alaga.example/app/concerns/{id}"),
            ],
            place.Outbox.Take());

        var concern = Assert.Single((await director.ListAsync(place.Centre))!.Open);
        Assert.Equal((id, "Ana Santos", "Maya Santos", ConcernWay.InAlaga, Coat, null, true), (concern.Id, concern.RaisedBy, concern.Child!.Name, concern.Way, concern.Text, concern.RecordedBy, concern.ReachesThem));
        Assert.Equal((new DateOnly(2027, 1, 14), false, "No answer yet. The first one is due by Thursday, January 14."), (concern.AnswerDueOn, concern.IsLate, concern.StandingText));
        Assert.Equal([id], (await director.AwaitedAsync()).Select(c => c.Id));
        Assert.Equal([id], (await Concerns(place, place.Manager).AwaitedAsync()).Select(c => c.Id));
        Assert.Equal([id], (await Concerns(place, place.Owner).AwaitedAsync()).Select(c => c.Id));

        // What the centre does meanwhile is its own, and it can't be done with a parent who has no answer.
        Assert.Equal("Write down what was done.", await director.AddStepAsync(id, " "));
        Assert.Null(await director.AddStepAsync(id, "Asked Grace: the coat was in the cubby."));
        Assert.Equal("Answer the parent first, or write down what they were told.", await director.CloseAsync(id, null));
        var atHome = await AtHomeAsync(place, id);
        Assert.Equal((Coat, "Maya Santos", "The centre gives you a first answer by Thursday, January 14."), (atHome.Text, atHome.ChildName, atHome.StandingText));
        Assert.Empty(atHome.Lines);
        Assert.Empty(place.Outbox.Take());
        Assert.Empty(Pushed(place));

        // The answer is on her page, and she hears that it is.
        Assert.Equal(("Write your answer.", null), await director.AnswerAsync(id, "", ConcernWay.InAlaga, null, LinkBase));
        Assert.Equal((null, null), await director.AnswerAsync(id, "It was in the cubby. We check each hook now.", ConcernWay.InAlaga, null, LinkBase));
        Assert.Equal([($"ana.{place.OrganisationId:N}@concern.test", "There is an answer to the concern you raised", "https://alaga.example/app/family/concerns")], place.Outbox.Take());
        Assert.Equal(["There is an answer to the concern you raised"], Pushed(place));
        atHome = await AtHomeAsync(place, id);
        Assert.Equal([new FamilyConcernLine("Dana Director", "It was in the cubby. We check each hook now.", Today)], atHome.Lines);
        Assert.Equal((ConcernStanding.Answered, "The centre answered you."), (atHome.Standing, atHome.StandingText));
        Assert.Empty(await director.AwaitedAsync());
        Assert.Equal(["Ana Santos: Answered on Tuesday, January 12, and still open."], await OpenAsync(place));

        // Closed with a note of the centre's own; she writes back, and it is open again.
        Assert.Null(await director.CloseAsync(id, "Settled."));
        Assert.Equal("This concern is closed already.", await director.CloseAsync(id, null));
        Assert.Equal("This concern is closed. Open it again first.", await director.AddStepAsync(id, "More"));
        Assert.Equal(("This concern is closed. Open it again first.", null), await director.AnswerAsync(id, "More", ConcernWay.InAlaga, null, LinkBase));
        var list = (await director.ListAsync(place.Centre))!;
        Assert.Equal((0, 1, "Closed on Tuesday, January 12."), (list.Open.Count, list.DoneCount, Assert.Single(list.Done).StandingText));
        Assert.Equal("The centre closed this on Tuesday, January 12. If it isn't settled for you, write back and it opens again.", (await AtHomeAsync(place, id)).StandingText);

        place.Clock.Now = At(18);
        var reply = Guid.NewGuid();
        Assert.Equal("Write what you want the centre to know.", await ana.WriteBackAsync(id, reply, "\n", LinkBase));
        Assert.Null(await ana.WriteBackAsync(id, reply, "It happened again today.", LinkBase));
        Assert.Null(await ana.WriteBackAsync(id, reply, "It happened again today.", LinkBase));
        Assert.Equal([$"director@{domain}", $"region@{domain}"], place.Outbox.Take().Select(m => m.To));
        Assert.Equal(["Ana Santos: The parent wrote back on Tuesday, January 12."], await OpenAsync(place));
        Assert.Equal([id], (await director.AwaitedAsync()).Select(c => c.Id));

        // Told by phone the next morning: her page says that, and not what the centre wrote down about the call.
        place.Clock.Now = At(9, day: Today.AddDays(1));
        Assert.Equal(("The day can't be before January 12, 2027.", null), await director.AnswerAsync(id, "Called her.", ConcernWay.ByPhone, Today.AddDays(-1), LinkBase));
        Assert.Equal(("The day can't be after today.", null), await director.AnswerAsync(id, "Called her.", ConcernWay.ByPhone, Today.AddDays(2), LinkBase));
        Assert.Equal((null, null), await director.AnswerAsync(id, "Called her: she is upset about Grace.", ConcernWay.ByPhone, Today, LinkBase));
        Assert.Empty(place.Outbox.Take());
        Assert.Empty(Pushed(place));
        atHome = await AtHomeAsync(place, id);
        Assert.Equal(
            [
                new("Dana Director", "It was in the cubby. We check each hook now.", Today), new(null, "It happened again today.", Today),
                new FamilyConcernLine("Dana Director", "The centre spoke with you about this by phone.", Today),
            ],
            atHome.Lines);

        // Closed again, and opened by the centre.
        Assert.Null(await director.CloseAsync(id, " "));
        Assert.Null(await director.ReopenAsync(id));
        Assert.Equal("This concern isn't closed.", await director.ReopenAsync(id));
        Assert.Equal("A parent raised this on their own page, so it can't be taken back. You can close it.", await director.TakeBackAsync(id));
        var entries = (await director.FindAsync(id))!.Entries;
        Assert.Equal(
            [
                ConcernEntryKind.Step, ConcernEntryKind.Answer, ConcernEntryKind.Closed, ConcernEntryKind.Reply,
                ConcernEntryKind.Answer, ConcernEntryKind.Closed, ConcernEntryKind.Reopened,
            ],
            entries.Select(e => e.Kind));
        Assert.Equal([null, null], entries.Where(e => e.Kind is ConcernEntryKind.Reopened || (e.Kind == ConcernEntryKind.Closed && e.On != Today)).Select(e => e.Text));
        Assert.Equal((Today, Today.AddDays(1)), (entries[4].On, DateOnly.FromDateTime(entries[4].RecordedAt.DateTime)));

        // The log has all of it, for whoever runs the centre.
        var log = await LogAsync(place, place.Director);
        Assert.Equal(8, log.Count);
        Assert.Equal(("Parent's concern: Ana Santos", "Ana Santos"), (log[^1].Summary, log[^1].Who));
        Assert.Equal(["About: Maya Santos", "How they raised it: On their page", $"What they said: {Coat}"], log[^1].Details);
        Assert.Equal(("Added to a parent's concern: Ana Santos", "Dana Director"), (log[0].Summary, log[0].Who));
        Assert.Equal(["Opened again"], log[0].Details);
        Assert.Empty(await LogAsync(place, place.WestDirector));
    }

    [Fact]
    public async Task AConcernForTheOwner_IsHiddenFromEverybodyElse()
    {
        var place = await SavedPlaceAsync("Concern owner");
        var id = await RaisedAsync(place, "Dana shouted at Maya by the gate.", ownerOnly: true, place.Maya);
        Assert.Equal([("owner@concern-owner.test", $"https://alaga.example/app/concerns/{id}")], place.Outbox.Take().Select(m => (m.To, m.Link!)));

        place.Clock.Now = At(9, day: new(2027, 1, 18));
        foreach (var other in new[] { place.Director, place.Manager, place.WestDirector, place.Educator })
        {
            var concerns = Concerns(place, other);
            Assert.Null(await concerns.FindAsync(id));
            Assert.Empty(await concerns.AwaitedAsync());
            Assert.Empty((await concerns.ListAsync(place.Centre))?.Open ?? []);
            Assert.Equal("That concern wasn't found.", await concerns.AddStepAsync(id, "I looked"));
            Assert.Equal(("That concern wasn't found.", null), await concerns.AnswerAsync(id, "I looked", ConcernWay.InAlaga, null, LinkBase));
            Assert.Equal("That concern wasn't found.", await concerns.CloseAsync(id, null));
            Assert.Empty(await LogAsync(place, other));
        }
        // Six days on it is late, which only the owner's Inspection says.
        Assert.Empty((await InspectionAsync(place, place.Director, new(2027, 1, 18))).LateConcerns);
        var inspection = await InspectionAsync(place, place.Owner, new(2027, 1, 18));
        Assert.Equal(["No answer yet. The first one was due by Thursday, January 14."], inspection.LateConcerns.Select(c => c.StandingText));

        var owner = Concerns(place, place.Owner);
        Assert.Equal([id], (await owner.AwaitedAsync()).Select(c => c.Id));
        Assert.Equal((null, null), await owner.AnswerAsync(id, "I spoke with her today.", ConcernWay.InAlaga, null, LinkBase));
        var atHome = await AtHomeAsync(place, id);
        Assert.Equal((true, "Olivia Owner"), (atHome.OwnerOnly, Assert.Single(atHome.Lines).By));
        // What she writes back goes to the owner alone, too.
        place.Outbox.Take();
        Assert.Null(await Concerns(place, place.Ana).WriteBackAsync(id, Guid.NewGuid(), "Thank you.", LinkBase));
        Assert.Equal(["owner@concern-owner.test"], place.Outbox.Take().Select(m => m.To));
        var log = await LogAsync(place, place.Owner);
        Assert.Equal(3, log.Count);
        Assert.Contains("Only the owner sees it.", log[^1].Details);
        Assert.Empty(await LogAsync(place, place.Director));
    }

    [Fact]
    public async Task WhatAParentSaidSomeOtherWay_IsWrittenDown()
    {
        var place = await SavedPlaceAsync("Concern spoken");
        var director = Concerns(place);
        var centre = Assert.Single(await director.CentresAsync());
        Assert.Equal((place.Centre, 2, false, At(9).AddHours(-5).DateTime.Date), (centre.Id, centre.AnswerDays, centre.IsOwner, centre.NowLocal.Date));
        // Every guardian on file, with their children: also one who may never pick the child up, and no grandmother.
        Assert.Equal(["Ana Santos (Maya)", "Daniel Lind (Maya)", "Femi Okafor (Leo)", "Omar Santos (Maya)"], centre.Parents.Select(p => $"{p.Name} ({string.Join(", ", p.Children.Select(c => c.Name))})"));
        Assert.Equal(["Leo Okafor", "Maya Santos"], centre.Children.Select(c => c.Name));

        var said = new ConcernToWriteDown(place.AnaContact, null, place.Maya, ConcernWay.InPerson, Today, new(8, 5), Coat, null, OwnerOnly: true);
        async Task<string?> WrongAsync(ConcernToWriteDown input)
        {
            var (problem, id) = await director.WriteDownAsync(place.Centre, input);
            Assert.Null(id);
            return problem;
        }
        Assert.Equal("Say who raised it.", await WrongAsync(said with { ContactId = null }));
        Assert.Equal("Say who raised it.", await WrongAsync(said with { ContactId = place.NanaContact }));
        Assert.Equal("Keep the name to 200 characters.", await WrongAsync(said with { ContactId = null, Name = new string('a', 201) }));
        Assert.Equal("Choose a child of this centre.", await WrongAsync(said with { ChildId = place.Wes }));
        Assert.Equal("Say how they raised it.", await WrongAsync(said with { Way = ConcernWay.InAlaga }));
        Assert.Equal("Choose the day.", await WrongAsync(said with { Day = null }));
        Assert.Equal("The day can't be before January 11, 2026.", await WrongAsync(said with { Day = new(2026, 1, 10) }));
        Assert.Equal("The day can't be after today.", await WrongAsync(said with { Day = Today.AddDays(1) }));
        Assert.Equal("Choose about what time it was.", await WrongAsync(said with { At = null }));
        Assert.Equal("The time can't be after now.", await WrongAsync(said with { At = new(9, 30) }));
        Assert.Equal("Write down what they said.", await WrongAsync(said with { Text = "" }));
        Assert.Equal("Keep it to 4000 characters.", await WrongAsync(said with { Answer = new string('a', 4001) }));
        Assert.Empty((await director.ListAsync(place.Centre))!.Open);

        // On Friday, so that two business days end on Tuesday. A director can't keep one to the owner.
        var (none, first) = await director.WriteDownAsync(place.Centre, said with { Day = new(2027, 1, 8) });
        Assert.Null(none);
        var concern = (await director.FindAsync(first!.Value))!;
        Assert.Equal(
            ("Ana Santos", "Maya Santos", ConcernWay.InPerson, new DateTime(2027, 1, 8, 8, 5, 0), new DateOnly(2027, 1, 12), "Dana Director", false, false),
            (concern.RaisedBy, concern.Child!.Name, concern.Way, concern.RaisedAt.DateTime, concern.AnswerDueOn, concern.RecordedBy, concern.OwnerOnly, concern.ReachesThem));
        // It is the office's own: she doesn't read it, so nobody can answer it there, and nobody is told of it.
        Assert.Empty((await Concerns(place, place.Ana).MineAsync())!.Concerns);
        Assert.Equal(("Say how you answered.", null), await director.AnswerAsync(concern.Id, "We looked.", ConcernWay.InAlaga, null, LinkBase));
        Assert.Equal((null, null), await director.AnswerAsync(concern.Id, "We looked.", ConcernWay.InWriting, Today, LinkBase));
        Assert.Empty(place.Outbox.Take());

        // Someone who isn't on file, about the centre in general, answered on the spot.
        var (_, second) = await director.WriteDownAsync(place.Centre, new(null, " Nana Santos ", null, ConcernWay.ByPhone, Today, new(8, 30), "The gate sticks.", "We will oil it.", OwnerOnly: false));
        concern = (await director.FindAsync(second!.Value))!;
        Assert.Equal(("Nana Santos", null, ConcernStanding.Answered), (concern.RaisedBy, concern.Child, concern.Standing));
        Assert.Equal((ConcernEntryKind.Answer, "We will oil it.", ConcernWay.ByPhone, Today), Assert.Single(concern.Entries.Select(e => (e.Kind, e.Text, e.Way, e.On))));

        // Written down by mistake, it stays, marked as one.
        Assert.Null(await director.TakeBackAsync(concern.Id));
        Assert.Equal("This concern was taken back already.", await director.TakeBackAsync(concern.Id));
        Assert.Equal("This concern isn't closed.", await director.ReopenAsync(concern.Id));
        Assert.Equal("Taken back on Tuesday, January 12: it was written down by mistake.", Assert.Single((await director.ListAsync(place.Centre))!.Done).StandingText);

        // The owner can keep one to themselves.
        var (_, third) = await Concerns(place, place.Owner).WriteDownAsync(place.Centre, said);
        Assert.True((await Concerns(place, place.Owner).FindAsync(third!.Value))!.OwnerOnly);
        Assert.Null(await director.FindAsync(third.Value));
    }

    [Fact]
    public async Task TheFirstAnswer_IsDueByTheCentresOwnDays_AndInspectionSaysWhichAreLate()
    {
        var place = await SavedPlaceAsync("Concern days");
        var director = Concerns(place);
        var before = await RaisedAsync(place);
        Assert.Equal("Choose from 1 to 10 business days.", await director.SetAnswerDaysAsync(place.Centre, 0));
        Assert.Null(await director.SetAnswerDaysAsync(place.Centre, 3));
        Assert.Equal([3], (await director.CentresAsync()).Select(c => c.AnswerDays));

        // Three business days from Tuesday the 12th, with a closing on the 14th and one that was taken off again.
        CalendarDay Closing(DateOnly day, bool removed = false) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = CalendarKind.Closed, FirstDay = day, LastDay = day, Title = "Training",
            CreatedAtUtc = At(6), CreatedByName = "Dana Director", RemovedAtUtc = removed ? At(7) : null, RemovedByName = removed ? "Dana Director" : null,
        };
        await ChangeAsync(db =>
        {
            db.AddRange(Closing(new(2027, 1, 14)), Closing(new(2027, 1, 13), removed: true));
            return Task.CompletedTask;
        });
        var after = await RaisedAsync(place, "The gate sticks.");
        Assert.Equal((new DateOnly(2027, 1, 14), new DateOnly(2027, 1, 18)), ((await director.FindAsync(before))!.AnswerDueOn, (await director.FindAsync(after))!.AnswerDueOn));

        // On its day a concern isn't late yet; from the next day Inspection counts it, until there is an answer.
        place.Clock.Now = At(17, day: new(2027, 1, 14));
        var onTheDay = await InspectionAsync(place, place.Director, new(2027, 1, 14));
        Assert.Empty(onTheDay.LateConcerns);
        place.Clock.Now = At(8, day: new(2027, 1, 15));
        var late = await InspectionAsync(place, place.Director, new(2027, 1, 14));
        Assert.Equal([before], late.LateConcerns.Select(c => c.Id));
        Assert.Equal(onTheDay.Count + 1, late.Count);
        // The one that is late comes first, and her page tells her to call.
        Assert.Equal([before, after], (await director.AwaitedAsync()).Select(c => c.Id));
        Assert.Equal("You were to have a first answer by Thursday, January 14. If you haven't heard from the centre, call it.", (await AtHomeAsync(place, before)).StandingText);
        Assert.Equal((null, null), await director.AnswerAsync(before, "It was in the cubby.", ConcernWay.ByPhone, new(2027, 1, 15), LinkBase));
        Assert.Equal(onTheDay.Count, (await InspectionAsync(place, place.Director, new(2027, 1, 14))).Count);
        // What she writes back waits for an answer again, before one that is due later, and isn't late.
        Assert.Null(await Concerns(place, place.Ana).WriteBackAsync(before, Guid.NewGuid(), "Not settled.", LinkBase));
        Assert.Equal([before, after], (await director.AwaitedAsync()).Select(c => c.Id));
        Assert.Empty((await InspectionAsync(place, place.Director, new(2027, 1, 14))).LateConcerns);
    }

    [Fact]
    public async Task NobodyElse_SeesOrAddsToAConcern_AndWhatWasSaidStays()
    {
        var place = await SavedPlaceAsync("Concern closed off");
        var id = await RaisedAsync(place, child: place.Maya);
        Assert.Null(await Concerns(place).AddStepAsync(id, "Asked Grace."));

        // Maya's father doesn't read what her mother raised, and can raise his own.
        Assert.Empty((await Concerns(place, place.Omar).MineAsync())!.Concerns);
        Assert.Equal("That concern wasn't found.", await Concerns(place, place.Omar).WriteBackAsync(id, Guid.NewGuid(), "Me too", LinkBase));
        var gate = Guid.NewGuid();
        Assert.Null(await Concerns(place, place.Omar).RaiseAsync(gate, place.Centre, place.Maya, false, "The gate sticks.", LinkBase));
        // One who may never have her, a grandmother and an educator have no such page.
        foreach (var other in new[] { place.Daniel, place.Nana, place.Educator })
        {
            Assert.Null(await Concerns(place, other).MineAsync());
            Assert.Equal("Choose what it is about.", await Concerns(place, other).RaiseAsync(Guid.NewGuid(), place.Centre, place.Maya, false, "Hello", LinkBase));
        }
        // Another child's father can't say anything about Maya, nor about a centre his child doesn't go to.
        Assert.Equal("Choose what it is about.", await Concerns(place, place.Femi).RaiseAsync(Guid.NewGuid(), place.Centre, place.Maya, false, "Hello", LinkBase));
        Assert.Equal("Choose what it is about.", await Concerns(place, place.Femi).RaiseAsync(Guid.NewGuid(), place.West, null, false, "Hello", LinkBase));

        // The office's side is for whoever runs this centre.
        var stranger = SignedInDatabase.Person((await SavedPlaceAsync("Concern strangers")).OrganisationId, Role.Owner, null);
        foreach (var other in new[] { place.WestDirector, place.Educator, place.Ana, stranger })
        {
            var concerns = Concerns(place, other);
            Assert.Null(await concerns.ListAsync(place.Centre));
            Assert.Null(await concerns.FindAsync(id));
            Assert.DoesNotContain(await concerns.CentresAsync(), c => c.Id == place.Centre);
            Assert.DoesNotContain(await concerns.AwaitedAsync(), c => c.Id == id);
            Assert.Equal("You can't handle parents' concerns at this centre.", await concerns.SetAnswerDaysAsync(place.Centre, 5));
            Assert.Equal(("You can't handle parents' concerns at this centre.", null),
                await concerns.WriteDownAsync(place.Centre, new(null, "Someone", null, ConcernWay.ByPhone, Today, new(8, 0), "Hello", null, false)));
            Assert.Equal("That concern wasn't found.", await concerns.AddStepAsync(id, "Hello"));
        }
        // The database itself shows another organisation nothing.
        await using (var theirs = await new SignedInDatabase(fixture, stranger).CreateDbContextAsync())
        {
            Assert.False(await theirs.ParentConcerns.IgnoreQueryFilters().AnyAsync(c => c.Id == id));
            Assert.False(await theirs.ParentConcernEntries.IgnoreQueryFilters().AnyAsync(e => e.ConcernId == id));
        }

        // What was said stays as it was said.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        foreach (var change in new Func<Task<int>>[]
        {
            () => db.ParentConcerns.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Text, "Nothing")),
            () => db.ParentConcernEntries.Where(e => e.ConcernId == id).ExecuteUpdateAsync(s => s.SetProperty(e => e.Text, "Nothing")),
            () => db.ParentConcernEntries.Where(e => e.ConcernId == id).ExecuteDeleteAsync(),
            () => db.ParentConcerns.Where(c => c.Id == gate).ExecuteDeleteAsync(),
        })
        {
            Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(change)).Number);
        }
        Assert.Equal(Coat, (await db.ParentConcerns.AsNoTracking().SingleAsync(c => c.Id == id)).Text);
    }

    [Fact]
    public async Task WhoHearsOfIt_FollowsWhoIsThere()
    {
        // With no director or regional manager, the owner hears of it.
        var place = await SavedPlaceAsync("Concern alone", withDirectors: false);
        var id = await RaisedAsync(place, child: place.Maya);
        Assert.Equal(["owner@concern-alone.test"], place.Outbox.Take().Select(m => m.To));

        // A mailbox that takes nothing keeps neither side's words from being saved.
        place.Outbox.Broken = "owner@concern-alone.test";
        Assert.Null(await Concerns(place, place.Ana).WriteBackAsync(id, Guid.NewGuid(), "One more thing.", LinkBase));
        place.Outbox.Broken = $"ana.{place.OrganisationId:N}@concern.test";
        Assert.Equal(
            (null, $"Your answer is on their page, but the email about it to {place.Outbox.Broken} didn't go out."),
            await Concerns(place).AnswerAsync(id, "We looked.", ConcernWay.InAlaga, null, LinkBase));
        Assert.Equal(["One more thing.", "We looked."], (await AtHomeAsync(place, id)).Lines.Select(l => l.Text));
        Assert.Single(Pushed(place));
        place.Outbox.Broken = null;

        // Maya moves to the other centre: her mother still reads and answers what she raised at the first.
        await ChangeAsync(async db => (await db.Children.SingleAsync(c => c.Id == place.Maya)).CentreId = place.West);
        var page = (await Concerns(place, place.Ana).MineAsync())!;
        Assert.Equal(["Concern alone west"], page.Centres.Select(c => c.Name));
        Assert.Equal("Concern alone main", Assert.Single(page.Concerns).CentreName);
        Assert.Null(await Concerns(place, place.Ana).WriteBackAsync(id, Guid.NewGuid(), "Thank you.", LinkBase));
        Assert.Equal(["owner@concern-alone.test"], place.Outbox.Take().Select(m => m.To));
        Assert.True((await Concerns(place).FindAsync(id))!.ReachesThem);

        // Once she may no longer have Maya, it is off her page, and the centre answers some other way.
        await ChangeAsync(async db => (await db.ChildContacts.SingleAsync(l => l.ContactId == place.AnaContact)).Pickup = PickupPermission.MayNotPickUp);
        Assert.Null(await Concerns(place, place.Ana).MineAsync());
        Assert.False((await Concerns(place).FindAsync(id))!.ReachesThem);
        Assert.Equal(("Say how you answered.", null), await Concerns(place).AnswerAsync(id, "Hello", ConcernWay.InAlaga, null, LinkBase));
        Assert.Equal((null, null), await Concerns(place).AnswerAsync(id, "Called her.", ConcernWay.ByPhone, Today, LinkBase));
    }
}
