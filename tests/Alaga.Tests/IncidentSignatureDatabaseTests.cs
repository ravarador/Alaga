using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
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
using Alaga.Web.Incidents;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 2: the family reads and signs an incident report, against SQL Server. A
/// report logged on the tablet is emailed to the child's guardians whatever their email settings;
/// a guardian who may pick the child up reads it and signs it by typing their name; a PDF of it as
/// signed is kept, once, and neither the PDF nor the signed report can be changed or deleted, even
/// in the database; only the centre's staff and the child's guardians download the PDF; another
/// organisation sees and writes none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class IncidentSignatureDatabaseTests(AspireAppFixture fixture)
{
    private const string Pin = "2468";
    private const string BaseUrl = "https://alaga.test";
    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    /// <summary>
    /// Maya's guardians: Ana (her mother, with an account and every family email turned off),
    /// Carlos (no account), Daniel (may not pick her up, so neither emailed nor allowed to sign) and
    /// Kim (with an account). Tunde is Leo's guardian only.
    /// </summary>
    private sealed record Place(
        Organisation Organisation, Centre Centre, Centre West, Room Room, Child Maya, Child Leo, StaffMember Grace,
        AlagaUser Ana, AlagaUser Daniel, AlagaUser Kim, AlagaUser Tunde, string CarlosEmail);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah",
            Kind = StaffKind.Employee, CreatedAtUtc = now,
        };
        AlagaUser User(string displayName)
        {
            var email = $"{Guid.NewGuid():N}@incidents.test";
            return new() { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = displayName, CreatedAtUtc = now };
        }
        var (maya, leo) = (Child("Maya", "Santos"), Child("Leo", "Okafor"));
        var (ana, daniel, kim, tunde) = (User("Ana Santos"), User("Daniel Santos"), User("Kim Lee"), User("Tunde Okafor"));
        var place = new Place(organisation, centre, west, room, maya, leo, grace, ana, daniel, kim, tunde, $"{Guid.NewGuid():N}@incidents.test");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(ana, daniel, kim, tunde);
        db.AddRange(organisation, centre, west, room, maya, leo, grace);
        Contact Contact(string fullName, string email, Guid? userId, bool emailsOff = false) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = fullName, Email = email, UserId = userId, CreatedAtUtc = now,
            ReportEmailsOff = emailsOff, MessageEmailsOff = emailsOff, AnnouncementEmailsOff = emailsOff, PhotoEmailsOff = emailsOff,
        };
        var anaContact = Contact("Ana Santos", ana.Email!, ana.Id, emailsOff: true);
        var carlos = Contact("Carlos Santos", place.CarlosEmail, null);
        var danielContact = Contact("Daniel Santos", daniel.Email!, daniel.Id);
        var kimContact = Contact("Kim Lee", kim.Email!, kim.Id);
        var tundeContact = Contact("Tunde Okafor", tunde.Email!, tunde.Id);
        db.AddRange(anaContact, carlos, danielContact, kimContact, tundeContact);
        foreach (var (child, contact, relationship, pickup) in new[]
        {
            (maya, anaContact, "Mother", PickupPermission.MayPickUp), (maya, carlos, "Father", PickupPermission.MayPickUp),
            (maya, danielContact, "Uncle", PickupPermission.MayNotPickUp), (maya, kimContact, "Aunt", PickupPermission.MayPickUp),
            (leo, tundeContact, "Father", PickupPermission.MayPickUp),
        })
        {
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
                Relationship = relationship, IsGuardian = true, Pickup = pickup, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Staff(Place place, Role role, Guid? centreId = null, string? name = null) =>
        SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner ? null : centreId ?? place.Centre.Id, name);

    /// <summary>A parent signed in to the organisation, as <paramref name="user"/>, with their email as the account name.</summary>
    private static ClaimsPrincipal Parent(Organisation organisation, AlagaUser user)
    {
        var person = SignedInDatabase.Person(organisation.Id, Role.Parent, centreId: null, user.DisplayName);
        var identity = (ClaimsIdentity)person.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.Email!));
        return person;
    }

    /// <summary>The notifications that wait to go to families' phones.</summary>
    private readonly FamilyPushQueue toPhones = new();

    private IncidentService IncidentsFor(ClaimsPrincipal user, IEmailSender? email = null, ClassroomChanges? changes = null)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        var family = new FamilyService(database, currentUser, children, Links, TimeProvider.System);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new(ScheduledReportSender.PublicBaseUrlSetting, BaseUrl)])
            .Build();
        return new IncidentService(database, currentUser, TimeProvider.System, changes, family, email, configuration, toFamilies: toPhones);
    }

    private async Task<TabletService> TabletsForAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Hasher, TimeProvider.System);

    /// <summary>Grace unlocks a tablet at the centre, which checks in the children named and sends its reports through <paramref name="email"/>.</summary>
    private async Task<ServerClassroomStore> TabletAsync(Place place, IEmailSender email, params Child[] checkedIn)
    {
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director");
        var tablets = await TabletsForAsync(director);
        var credential = await tablets.RegisterAsync(place.Centre.Id, "Busy Bees tablet");
        await tablets.SetPinAsync(place.Grace.Id, Pin);
        var unlocked = await tablets.UnlockAsync((await tablets.IdentifyAsync(credential))!, place.Grace.Id, Pin);
        Assert.True(unlocked.Succeeded);
        var tablet = unlocked.Principal!;

        var database = new SignedInDatabase(fixture, tablet);
        var currentUser = new CurrentUser { User = tablet };
        var store = new ServerClassroomStore(
            database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System), await TabletsForAsync(tablet),
            null, Links, new ReportService(database, currentUser, TimeProvider.System), incidents: IncidentsFor(tablet, email));
        foreach (var child in checkedIn)
        {
            var checkIn = await store.SaveAsync(new ClassroomEntry(
                Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow, ChildId: child.Id, RoomId: place.Room.Id));
            Assert.True(checkIn.Saved, checkIn.Reason);
        }
        return store;
    }

    private static IncidentRecord Fall(Guid childId) => new(
        Guid.NewGuid(), childId, DateTimeOffset.UtcNow.AddSeconds(-1), "Playground, by the slide", "Slipped on the wet slide and fell.",
        Injury: "Scraped left palm", FirstAid: "Washed and covered with a bandage", WhoWasTold: "Sam, the room lead");

    /// <summary>A report on Maya, logged on the tablet.</summary>
    private async Task<IncidentRecord> LoggedFallAsync(Place place, IEmailSender? email = null)
    {
        var store = await TabletAsync(place, email ?? new DevelopmentOutbox(), place.Maya);
        var fall = Fall(place.Maya.Id);
        var saved = await store.SaveIncidentAsync(fall);
        Assert.True(saved.Saved, saved.Reason);
        return fall;
    }

    private static string PdfText(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
    }

    /// <summary>An email sender that refuses one address, as a mail server can.</summary>
    private sealed class RefusingSender(string refused) : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (message.To == refused)
            {
                throw new InvalidOperationException("Mailbox unavailable");
            }
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task ALoggedReport_IsEmailedToTheGuardiansWhoMayPickUp_WhateverTheirSettings_Once()
    {
        var place = await SavedPlaceAsync("Incidents emailed");
        var outbox = new DevelopmentOutbox();
        var store = await TabletAsync(place, outbox, place.Maya, place.Leo);

        var fall = Fall(place.Maya.Id);
        Assert.True((await store.SaveIncidentAsync(fall)).Saved);
        // Sent again, as a tablet does when it didn't hear the answer: nobody is emailed twice.
        Assert.True((await store.SaveIncidentAsync(fall)).Saved);

        var emails = outbox.Newest().Where(e => e.Link?.Contains(fall.Id.ToString(), StringComparison.Ordinal) == true).ToList();
        // Ana turned every family email off, and still gets this one; Daniel may not pick Maya up.
        Assert.Equal(
            new[] { place.Ana.Email!, place.CarlosEmail, place.Kim.Email! }.Order(),
            emails.Select(e => e.To).Order());
        Assert.All(emails, e =>
        {
            Assert.Equal("Incident report for Maya: please read and sign", e.Subject);
            Assert.Equal($"{BaseUrl}/app/family/{place.Maya.Id}/incidents/{fall.Id}", e.Link);
            Assert.Contains("Where: Playground, by the slide\nWhat happened: Slipped on the wet slide and fell.", e.Body, StringComparison.Ordinal);
        });
        Assert.DoesNotContain(outbox.Newest(), e => e.To == place.Tunde.Email);
        // On their phones too, once, and without what happened: others may see the screen.
        Assert.True(toPhones.Reader.TryRead(out var push));
        Assert.Equal((FamilyNews.Incident, place.Maya.Id), (push.Kind, Assert.Single(push.ChildIds)));
        Assert.Equal(
            new FamilyNote(place.Centre.Name, "Incident report for Maya: please read and sign", $"/app/family/{place.Maya.Id}/incidents/{fall.Id}", $"incident-{fall.Id:N}"), push.Note());
        Assert.False(toPhones.Reader.TryRead(out _));

        // The office sees how many it went to; a mail server refusing one is counted out.
        var view = Assert.Single((await IncidentsFor(Staff(place, Role.Educator)).ForChildAsync(place.Maya.Id))!.Incidents);
        Assert.Equal((3, (string?)null, false), (view.FamilyEmailCount, view.SignedByName, view.HasPdf));

        var refusing = new RefusingSender(place.CarlosEmail);
        var second = await TabletAsync(place, refusing);
        var bump = Fall(place.Maya.Id) with { Injury = null, FirstAid = null };
        Assert.True((await second.SaveIncidentAsync(bump)).Saved);
        Assert.Equal(2, refusing.Sent.Count);
        var views = (await IncidentsFor(Staff(place, Role.Educator)).ForChildAsync(place.Maya.Id))!.Incidents;
        Assert.Equal(2, views.Single(v => v.Id == bump.Id).FamilyEmailCount);

        // Leo's father is emailed about Leo's report only.
        var leoFall = Fall(place.Leo.Id);
        Assert.True((await store.SaveIncidentAsync(leoFall)).Saved);
        Assert.Equal(place.Tunde.Email, Assert.Single(outbox.Newest(), e => e.Link?.Contains(leoFall.Id.ToString(), StringComparison.Ordinal) == true).To);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var sent = await db.AuditLog
            .Where(a => a.EntityType == "Incident" && a.EntityId == fall.Id.ToString() && a.Action == AuditAction.Modified)
            .SingleAsync();
        Assert.Contains("\"FamilyEmailCount\":{\"old\":null,\"new\":3}", sent.Changes, StringComparison.Ordinal);
        var director = Staff(place, Role.Director, name: "Dana Director");
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);
        // Newest first: the second report, then the first.
        Assert.Equal(
            [["Emailed to 2 guardians"], ["Emailed to 3 guardians"]],
            lines.Where(l => l.Summary == "Incident report sent to the family: Maya Santos").Select(l => l.Details));
    }

    [Fact]
    public async Task AGuardianSignsTheReport_ItsPdfIsKept_AndNobodyChangesItAfterwards()
    {
        var place = await SavedPlaceAsync("Incidents signed");
        var fall = await LoggedFallAsync(place);
        var ana = IncidentsFor(Parent(place.Organisation, place.Ana));

        // Ana reads it on her family pages, waiting for her signature.
        var listed = Assert.Single((await ana.ForFamilyAsync(place.Maya.Id))!);
        Assert.Equal((fall.Id, "Maya", "Playground, by the slide", "Grace Mensah", (string?)null, false),
            (listed.Id, listed.ChildName, listed.Location, listed.RecordedByName, listed.SignedByName, listed.HasPdf));
        Assert.Equal(TimeZoneInfo.ConvertTime(fall.OccurredAtUtc, Toronto).Offset, listed.OccurredAt.Offset);
        Assert.NotNull(await ana.ForFamilyAsync(place.Maya.Id, fall.Id));
        Assert.Null(await ana.FamilyPdfAsync(place.Maya.Id, fall.Id));

        Assert.Equal("Type your full name to sign.", await ana.SignAsync(place.Maya.Id, fall.Id, "  ", haveRead: true));
        Assert.Equal("The name is longer than 200 characters.", await ana.SignAsync(place.Maya.Id, fall.Id, new string('A', 201), haveRead: true));
        Assert.Equal("Tick the box to say you have read the report.", await ana.SignAsync(place.Maya.Id, fall.Id, "Ana Santos", haveRead: false));
        Assert.Equal(IncidentService.NotFound, await ana.SignAsync(place.Maya.Id, Guid.NewGuid(), "Ana Santos", haveRead: true));

        // Daniel may not pick Maya up, and Tunde is Leo's father: neither sees nor signs it.
        foreach (var other in new[] { place.Daniel, place.Tunde })
        {
            var them = IncidentsFor(Parent(place.Organisation, other));
            Assert.Null(await them.ForFamilyAsync(place.Maya.Id));
            Assert.Equal(IncidentService.CantSee, await them.SignAsync(place.Maya.Id, fall.Id, other.DisplayName, haveRead: true));
        }
        // Staff don't sign for the family.
        Assert.Equal(IncidentService.CantSee, await IncidentsFor(Staff(place, Role.Director)).SignAsync(place.Maya.Id, fall.Id, "Dana", haveRead: true));

        var before = DateTimeOffset.UtcNow;
        Assert.Null(await ana.SignAsync(place.Maya.Id, fall.Id, "  Ana Santos ", haveRead: true));

        var signed = (await ana.ForFamilyAsync(place.Maya.Id, fall.Id))!;
        Assert.Equal(("Ana Santos", true), (signed.SignedByName, signed.HasPdf));
        Assert.InRange(signed.SignedAt!.Value, before, DateTimeOffset.UtcNow);
        var signedAt = TimeZoneInfo.ConvertTime(signed.SignedAt.Value, Toronto).ToString("MMMM d 'at' h:mm tt", CultureInfo.InvariantCulture);
        var already = $"This report is already signed, by Ana Santos on {signedAt}.";
        Assert.Equal(already, await ana.SignAsync(place.Maya.Id, fall.Id, "Ana Santos", haveRead: true));
        Assert.Equal(already, await IncidentsFor(Parent(place.Organisation, place.Kim)).SignAsync(place.Maya.Id, fall.Id, "Kim Lee", haveRead: true));

        // The director can no longer correct it.
        var local = TimeZoneInfo.ConvertTime(fall.OccurredAtUtc, Toronto).DateTime;
        Assert.Equal(IncidentService.SignedAlready, await IncidentsFor(Staff(place, Role.Director)).CorrectAsync(fall.Id,
            new IncidentCorrection(local.AddTicks(-(local.Ticks % TimeSpan.TicksPerMinute)), "Gym", fall.WhatHappened, null, null, null)));

        // The PDF says what the report said, who signed it as what, and from which account.
        var pdf = (await ana.FamilyPdfAsync(place.Maya.Id, fall.Id))!;
        Assert.Equal($"incident-report-Maya-Santos-{fall.OccurredAtUtc:yyyy-MM-dd}.pdf", pdf.FileName);
        var text = PdfText(pdf.Content);
        foreach (var expected in new[]
        {
            "Incident report", "Incidents signed centre", "Maya Santos, born September 14, 2024", "Playground, by the slide",
            "Slipped on the wet slide and fell.", "Scraped left palm", "Washed and covered with a bandage", "Sam, the room lead",
            $"Ana Santos (Mother) read this report and signed it electronically in Alaga on {Alaga.Shared.DisplayTime.Format(signed.SignedAt.Value, Toronto)}, signed in as {place.Ana.Email}.",
            $"Report {fall.Id}.",
        })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
        Assert.Null(await IncidentsFor(Parent(place.Organisation, place.Tunde)).FamilyPdfAsync(place.Maya.Id, fall.Id));
        Assert.Null(await ana.FamilyPdfAsync(place.Leo.Id, fall.Id));

        // The centre's staff download the same file; staff at another centre, and parents, don't.
        Assert.Equal(pdf.Content, (await IncidentsFor(Staff(place, Role.Educator)).PdfAsync(fall.Id))!.Content);
        Assert.Null(await IncidentsFor(Staff(place, Role.Director, place.West.Id)).PdfAsync(fall.Id));
        Assert.Null(await ana.PdfAsync(fall.Id));
        var office = Assert.Single((await IncidentsFor(Staff(place, Role.Educator)).ForChildAsync(place.Maya.Id))!.Incidents);
        Assert.Equal(("Ana Santos", true), (office.SignedByName, office.HasPdf));

        // The audit log says who signed, and keeps the PDF's fingerprint, not the file.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.Incidents.SingleAsync(i => i.Id == fall.Id);
        Assert.Equal(place.Ana.Id, stored.SignedByUserId);
        Assert.NotNull(stored.SignedByContactId);
        var pdfEntry = await db.AuditLog.SingleAsync(a => a.EntityType == "IncidentPdf");
        Assert.Contains($"SHA-256 {Convert.ToHexStringLower(SHA256.HashData(pdf.Content))}, {pdf.Content.Length} bytes", pdfEntry.Changes, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(pdf.Content)[..40], pdfEntry.Changes, StringComparison.Ordinal);
        Assert.Equal("Ana Santos", pdfEntry.ActorName);
        var director = Staff(place, Role.Director, name: "Dana Director");
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);
        Assert.Equal(["Signed by: Ana Santos"], lines.First(l => l.Summary == "Incident report signed by the family: Maya Santos").Details);
        Assert.Contains(lines, l => l.Summary == "Signed incident report kept as a PDF: Maya Santos");
    }

    [Fact]
    public async Task AGuardianSigningInFrench_KeepsTheReportInFrench_ForTheCentreToo()
    {
        // Milestone 4.4, task 4: the PDF is made in the language of the page the guardian signs on,
        // so the kept copy is the one they read. The director, in English, downloads the same file.
        var place = await SavedPlaceAsync("Incidents signed in French");
        var fall = await LoggedFallAsync(place);
        var ana = IncidentsFor(Parent(place.Organisation, place.Ana));

        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = Alaga.Web.Localization.Languages.FrenchCulture;
        try
        {
            Assert.Equal("Entrez votre nom complet pour signer.", await ana.SignAsync(place.Maya.Id, fall.Id, "  ", haveRead: true));
            Assert.Null(await ana.SignAsync(place.Maya.Id, fall.Id, "Ana Santos", haveRead: true));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = before;
        }

        var signed = (await ana.ForFamilyAsync(place.Maya.Id, fall.Id))!;
        var pdf = (await IncidentsFor(Staff(place, Role.Director)).PdfAsync(fall.Id))!;
        var text = PdfText(pdf.Content);
        // The PDF is read word by word, so the no-break spaces of its times come back as plain ones.
        var signedAt = Alaga.Web.Localization.Languages.In("fr", () => Alaga.Shared.DisplayTime.Format(signed.SignedAt!.Value, Toronto)).Replace('\u00a0', ' ');
        foreach (var expected in new[]
        {
            "Rapport d'incident", "Maya Santos, né(e) le 14 septembre 2024", "Où Playground, by the slide", "Blessure Scraped left palm",
            $"Ana Santos (Mother) a lu ce rapport et l'a signé électroniquement dans Alaga le {signedAt}, connecté(e) en tant que {place.Ana.Email}.",
            "Maya Santos, rapport d'incident, page 1 sur 1",
        })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
        Assert.Contains(" HNE", signedAt, StringComparison.Ordinal);
        Assert.DoesNotContain("Incident report", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASignedReport_AndItsPdf_CantBeChangedOrDeleted_EvenInTheDatabase()
    {
        var place = await SavedPlaceAsync("Incidents kept");
        var fall = await LoggedFallAsync(place);
        var unsigned = await LoggedFallAsync(place);
        Assert.Null(await IncidentsFor(Parent(place.Organisation, place.Kim)).SignAsync(place.Maya.Id, fall.Id, "Kim Lee", haveRead: true));

        async Task<SqlException> RefusedAsync(string sql)
        {
            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
            return await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql));
        }
        var id = fall.Id.ToString();
        foreach (var (sql, number) in new[]
        {
            ($"UPDATE [Incidents] SET [Location] = 'Gym' WHERE [Id] = '{id}'", 51000),
            ($"UPDATE [Incidents] SET [SignedAtUtc] = NULL, [SignedByName] = NULL WHERE [Id] = '{id}'", 51000),
            // Its PDF refers to it, so the foreign key refuses first (547); the trigger is tried below.
            ($"DELETE FROM [Incidents] WHERE [Id] = '{id}'", 547),
            ($"UPDATE [IncidentPdfs] SET [Content] = 0x25504446 WHERE [IncidentId] = '{id}'", 51000),
            ($"DELETE FROM [IncidentPdfs] WHERE [IncidentId] = '{id}'", 51000),
        })
        {
            Assert.Equal((sql, number), (sql, (await RefusedAsync(sql)).Number));
        }
        // A signed report is kept even without a PDF referring to it.
        var bare = Guid.NewGuid();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            db.Incidents.Add(new Incident
            {
                Id = bare, OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
                OccurredAtUtc = DateTimeOffset.UtcNow, Location = "Hall", WhatHappened = "Tripped", RecordedByName = "Grace Mensah",
                RecordedAtUtc = DateTimeOffset.UtcNow, SignedAtUtc = DateTimeOffset.UtcNow, SignedByName = "Kim Lee",
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(51000, (await RefusedAsync($"DELETE FROM [Incidents] WHERE [Id] = '{bare}'")).Number);
        // A signature needs the name typed: a time alone is refused (547, a check constraint).
        var unnamed = await RefusedAsync(
            $"INSERT INTO [Incidents] ([Id], [OrganisationId], [CentreId], [ChildId], [OccurredAtUtc], [Location], [WhatHappened], [RecordedAtUtc], [RecordedByName], [SignedAtUtc]) " +
            $"VALUES ('{Guid.NewGuid()}', '{place.Organisation.Id}', '{place.Centre.Id}', '{place.Maya.Id}', SYSDATETIMEOFFSET(), 'Hall', 'Tripped', SYSDATETIMEOFFSET(), 'Grace Mensah', SYSDATETIMEOFFSET())");
        Assert.Equal(547, unnamed.Number);
        Assert.Contains("CK_Incidents_Signed", unnamed.Message);
        // A second PDF for the report isn't kept either.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            db.IncidentPdfs.Add(new IncidentPdf
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, IncidentId = fall.Id, CreatedAtUtc = DateTimeOffset.UtcNow, Content = [1, 2, 3],
            });
            var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains(((SqlException)duplicate.InnerException!).Number, new[] { 2601, 2627 });
        }
        // Through the app's own context, a change to the signed report fails as the signing code expects.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            (await db.Incidents.SingleAsync(i => i.Id == fall.Id)).Location = "Gym";
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(51000, ((SqlException)refused.InnerException!).Number);
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var kept = await db.Incidents.SingleAsync(i => i.Id == fall.Id);
            Assert.Equal(("Playground, by the slide", "Kim Lee"), (kept.Location, kept.SignedByName));
            Assert.Equal(1, await db.IncidentPdfs.CountAsync(p => p.IncidentId == fall.Id));
            // A report not yet signed is still corrected as before.
            Assert.Equal(1, await db.Database.ExecuteSqlRawAsync($"UPDATE [Incidents] SET [WhoWasTold] = 'Sam' WHERE [Id] = '{unsigned.Id}'"));
        }

        // Two guardians signing at the same moment: one signature and one PDF stand.
        var race = await LoggedFallAsync(place);
        var results = await Task.WhenAll(
            IncidentsFor(Parent(place.Organisation, place.Ana)).SignAsync(place.Maya.Id, race.Id, "Ana Santos", haveRead: true),
            IncidentsFor(Parent(place.Organisation, place.Kim)).SignAsync(place.Maya.Id, race.Id, "Kim Lee", haveRead: true));
        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r?.StartsWith("This report is already signed, by ", StringComparison.Ordinal) == true);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Equal(1, await db.IncidentPdfs.CountAsync(p => p.IncidentId == race.Id));
        }
    }

    [Fact]
    public async Task AnotherOrganisation_SeesSignsAndWritesNoneOfIt()
    {
        var place = await SavedPlaceAsync("Signatures mine");
        var other = await SavedPlaceAsync("Signatures theirs");
        var fall = await LoggedFallAsync(place);
        Assert.Null(await IncidentsFor(Parent(place.Organisation, place.Ana)).SignAsync(place.Maya.Id, fall.Id, "Ana Santos", haveRead: true));

        // A parent of theirs, and the same parent's account signed in to their organisation, see none of it.
        var theirParent = IncidentsFor(Parent(other.Organisation, other.Ana));
        Assert.Null(await theirParent.ForFamilyAsync(place.Maya.Id));
        Assert.Null(await theirParent.FamilyPdfAsync(place.Maya.Id, fall.Id));
        var anaElsewhere = IncidentsFor(Parent(other.Organisation, place.Ana));
        Assert.Null(await anaElsewhere.ForFamilyAsync(place.Maya.Id));
        Assert.Equal(IncidentService.CantSee, await anaElsewhere.SignAsync(place.Maya.Id, fall.Id, "Ana Santos", haveRead: true));
        Assert.Null(await IncidentsFor(SignedInDatabase.Person(other.Organisation.Id, Role.Owner, centreId: null)).PdfAsync(fall.Id));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.IncidentPdfs.IgnoreQueryFilters().CountAsync(p => p.OrganisationId == place.Organisation.Id));
        theirs.IncidentPdfs.Add(new IncidentPdf
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, IncidentId = fall.Id, CreatedAtUtc = DateTimeOffset.UtcNow, Content = [1],
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }
}
