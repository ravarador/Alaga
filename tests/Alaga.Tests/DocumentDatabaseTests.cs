using System.Security.Claims;
using System.Text;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Documents;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Setup;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.6, task 2: the parent handbook and program statement against SQL Server. A centre's
/// managers publish each as a PDF, and a change is a new version; families sign that they read the
/// current version, once per version; the managers see, child by child, who signed and who hasn't;
/// the database keeps every version and signature as it was; another organisation sees nothing.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DocumentDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private static readonly byte[] Handbook = Encoding.ASCII.GetBytes("%PDF-1.4\n% Handbook, first edition\n%%EOF\n");

    private static readonly byte[] HandbookTwo = Encoding.ASCII.GetBytes("%PDF-1.4\n% Handbook, second edition\n%%EOF\n");

    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    private sealed record Place(Organisation Organisation, Centre Centre, Child Ava, Child Ben, Child Cal, Child Dee, Guid AvaParent, Guid CalParent);

    /// <summary>
    /// A centre with four children: Ava, whose mother has an account; Ben, whose only guardian
    /// hasn't; Cal, whose father has an account; and Dee, who starts in a month.
    /// </summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        Child NewChild(string first, DateOnly? start) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = "Test",
            DateOfBirth = new DateOnly(2025, 1, 1), StartDate = start, CreatedAtUtc = now,
        };
        var ava = NewChild("Ava", null);
        var ben = NewChild("Ben", null);
        var cal = NewChild("Cal", null);
        var dee = NewChild("Dee", DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30));
        var users = new List<AlagaUser>();
        foreach (var person in new[] { "Ana Test", "Carl Test" })
        {
            var email = $"doc-parent-{Guid.NewGuid():N}@family.example";
            var user = new AlagaUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = person, CreatedAtUtc = now };
            Assert.True((await identity.CreateScope().ServiceProvider.GetRequiredService<UserManager<AlagaUser>>().CreateAsync(user)).Succeeded);
            users.Add(user);
        }

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room, ava, ben, cal, dee);
        void Guardian(Child child, string fullName, Guid? userId)
        {
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = fullName, UserId = userId, CreatedAtUtc = now };
            db.Add(contact);
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id, Relationship = "Parent",
                IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
            });
        }
        Guardian(ava, "Ana Test", users[0].Id);
        Guardian(ben, "Bea Test", null);
        Guardian(cal, "Carl Test", users[1].Id);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, ava, ben, cal, dee, users[0].Id, users[1].Id);
    }

    private DocumentService Documents(ClaimsPrincipal user)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        return new DocumentService(database, currentUser, TimeProvider.System, new FamilyService(database, currentUser, children, Links, TimeProvider.System));
    }

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director");

    private static ClaimsPrincipal Parent(Place place, Guid userId, string name) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(AlagaClaims.DisplayName, name),
            new Claim(AlagaClaims.OrganisationId, place.Organisation.Id.ToString()),
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.Parent, place.Centre.Id)),
        ],
        authenticationType: "Test"));

    [Fact]
    public async Task TheManagers_PublishVersions_AndTheDatabaseKeepsEachAsItWas()
    {
        var place = await SavedPlaceAsync("Documents publish");
        var educator = SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id);
        Assert.Equal([DocumentService.NotAllowed], await Documents(educator).PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, "Handbook", null, "h.pdf", Handbook));
        await Assert.ThrowsAsync<SetupRefusedException>(() => Documents(educator).ForCentreAsync(place.Centre.Id));
        Assert.Empty(await Documents(educator).CentresAsync());

        var director = Documents(Director(place));
        Assert.Equal([place.Centre.Name], (await director.CentresAsync()).Select(c => c.Name));
        Assert.Equal(["Give the document a title.", "handbook.docx isn't a PDF. Save the document as PDF and choose it again."],
            await director.PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, " ", null, "handbook.docx", Encoding.ASCII.GetBytes("PK\u0003\u0004")));
        Assert.Empty((await director.ForCentreAsync(place.Centre.Id)).Current);

        Assert.Empty(await director.PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, " Parent handbook 2027 ", null, "C:\\Users\\dana\\handbook.pdf", Handbook));
        Assert.Empty(await director.PublishAsync(place.Centre.Id, DocumentKind.ProgramStatement, "Program statement", null, "program.pdf", Handbook));
        Assert.Empty(await director.PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, "Parent handbook 2027", "New pickup times", "handbook v2.pdf", HandbookTwo));

        var view = await director.ForCentreAsync(place.Centre.Id);
        Assert.Equal(
            [(DocumentKind.ParentHandbook, 2, "Parent handbook 2027", "New pickup times", "handbook v2.pdf"), (DocumentKind.ProgramStatement, 1, "Program statement", null, "program.pdf")],
            view.Current.Select(d => (d.Current.Kind, d.Current.Version, d.Current.Title, d.Current.Note, d.Current.FileName)).ToList());
        var earlier = Assert.Single(view.Earlier);
        Assert.Equal((DocumentKind.ParentHandbook, 1, "handbook.pdf", "Dana Director"), (earlier.Kind, earlier.Version, earlier.FileName, earlier.PublishedByName));

        // Each version's file is kept, for the managers, the centre's staff and its families.
        Assert.Equal(Handbook, (await director.FileAsync(earlier.Id))!.Content);
        Assert.Equal(HandbookTwo, (await Documents(educator).FileAsync(view.Current[0].Current.Id))!.Content);
        var file = await Documents(Parent(place, place.AvaParent, "Ana Test")).FileAsync(view.Current[0].Current.Id);
        Assert.Equal("handbook v2.pdf", file!.FileName);
        Assert.Equal(HandbookTwo, file.Content);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var first = await db.CentreDocuments.SingleAsync(d => d.Id == earlier.Id);
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(Handbook), first.Sha256);
        var audit = await db.AuditLog.SingleAsync(e => e.EntityType == "CentreDocument" && e.EntityId == first.Id.ToString());
        Assert.Equal("Dana Director", audit.ActorName);
        var (summary, details) = AuditWords.Describe(audit.EntityType, audit.Action, audit.Changes, null);
        Assert.Equal("Document published to families: Parent handbook, version 1", summary);
        Assert.Equal(["Title: Parent handbook 2027"], details);
        Assert.DoesNotContain("%PDF", audit.Changes);
        foreach (var sql in new[] { "UPDATE CentreDocuments SET Title = 'Changed' WHERE Id = {0}", "DELETE FROM CentreDocuments WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, first.Id));
            Assert.Equal(51000, error.Number);
        }
        // The same version number can't be published twice.
        db.CentreDocuments.Add(new CentreDocument
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Kind = DocumentKind.ParentHandbook, Version = 2,
            Title = "Clash", FileName = "clash.pdf", Content = Handbook, Sha256 = first.Sha256, PublishedAtUtc = DateTimeOffset.UtcNow, PublishedByName = "Test",
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Families_SignEachVersionOnce_AndTheManagersSeeWhoHasnt()
    {
        var place = await SavedPlaceAsync("Documents sign");
        var director = Documents(Director(place));
        Assert.Empty(await director.PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, "Parent handbook", null, "handbook.pdf", Handbook));
        var ana = Documents(Parent(place, place.AvaParent, "Ana Test"));

        var mine = Assert.Single(await ana.MineAsync());
        Assert.Equal((place.Centre.Name, DocumentKind.ParentHandbook, 1, (DateTimeOffset?)null), (mine.CentreName, mine.Kind, mine.Version, mine.SignedAt));
        Assert.Equal(["Tick the box to say you read the Parent handbook.", "Type your full name to sign."], await ana.SignAsync(mine.Id, "  ", confirmed: false));
        Assert.Empty(await ana.SignAsync(mine.Id, " Ana Test ", confirmed: true));
        // Signing again, from another tab, changes nothing.
        Assert.Empty(await ana.SignAsync(mine.Id, "Ana T.", confirmed: true));
        mine = Assert.Single(await ana.MineAsync());
        Assert.Equal("Ana Test", mine.SignedByName);
        Assert.NotNull(mine.SignedAt);

        var status = Assert.Single((await director.ForCentreAsync(place.Centre.Id)).Current);
        Assert.Equal(1, status.Signed);
        Assert.Equal(
        [
            // Who hasn't signed comes first: Ben's guardian has no account; Dee starts in a month.
            ("Ben Test", false, (string?)null, ""),
            ("Cal Test", false, null, "Carl Test"),
            ("Dee Test", true, null, ""),
            ("Ava Test", false, "Ana Test", ""),
        ], status.Families.Select(f => (f.ChildName, f.StartsOn is not null, f.SignedByName, string.Join(", ", f.Unsigned))).ToList());

        // A new version is signed afresh; the earlier one can't be signed any more.
        Assert.Empty(await director.PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, "Parent handbook", "Fees", "handbook.pdf", HandbookTwo));
        var second = Assert.Single(await ana.MineAsync());
        Assert.Equal((2, (DateTimeOffset?)null), (second.Version, second.SignedAt));
        Assert.Equal([DocumentService.NotYours], await ana.SignAsync(mine.Id, "Ana Test", confirmed: true));
        Assert.Equal(0, (await director.ForCentreAsync(place.Centre.Id)).Current.Single().Signed);

        var carl = Documents(Parent(place, place.CalParent, "Carl Test"));
        Assert.Empty(await carl.SignAsync(second.Id, "Carl Test", confirmed: true));
        Assert.Equal(["Cal Test"], (await director.ForCentreAsync(place.Centre.Id)).Current.Single().Families.Where(f => f.SignedAt is not null).Select(f => f.ChildName));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var signature = await db.DocumentAcknowledgements.SingleAsync(a => a.DocumentId == mine.Id);
        Assert.Equal((place.AvaParent, "Ana Test"), (signature.UserId, signature.SignedByName));
        var audit = await db.AuditLog.SingleAsync(e => e.EntityType == "DocumentAcknowledgement" && e.EntityId == signature.Id.ToString());
        var (summary, details) = AuditWords.Describe(audit.EntityType, audit.Action, audit.Changes, "Parent handbook, version 1");
        Assert.Equal("Document signed by a family: Parent handbook, version 1", summary);
        Assert.Equal(["Signed by: Ana Test"], details);
        foreach (var sql in new[] { "UPDATE DocumentAcknowledgements SET SignedByName = 'Someone' WHERE Id = {0}", "DELETE FROM DocumentAcknowledgements WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, signature.Id));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task SomeoneWhoIsntAParentHere_SeesNoDocuments_AndCantSignOrOpenThem()
    {
        var place = await SavedPlaceAsync("Documents strangers");
        Assert.Empty(await Documents(Director(place)).PublishAsync(place.Centre.Id, DocumentKind.ProgramStatement, "Program statement", null, "p.pdf", Handbook));
        var id = (await Documents(Director(place)).ForCentreAsync(place.Centre.Id)).Current.Single().Current.Id;

        // A parent role at the centre, but no child linked to the account.
        var stranger = Documents(SignedInDatabase.Person(place.Organisation.Id, Role.Parent, place.Centre.Id));
        Assert.Empty(await stranger.MineAsync());
        Assert.Equal([DocumentService.NotYours], await stranger.SignAsync(id, "Stranger", confirmed: true));
        Assert.Null(await stranger.FileAsync(id));
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoDocuments_AndCantPublishOrSignHere()
    {
        var place = await SavedPlaceAsync("Documents guarded");
        var other = await SavedPlaceAsync("Documents elsewhere");
        Assert.Empty(await Documents(Director(place)).PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, "Parent handbook", null, "h.pdf", Handbook));
        var id = (await Documents(Director(place)).ForCentreAsync(place.Centre.Id)).Current.Single().Current.Id;

        var outsider = Documents(Director(other));
        Assert.Equal([DocumentService.NotAllowed], await outsider.PublishAsync(place.Centre.Id, DocumentKind.ParentHandbook, "Mine", null, "h.pdf", Handbook));
        await Assert.ThrowsAsync<SetupRefusedException>(() => outsider.ForCentreAsync(place.Centre.Id));
        Assert.Null(await outsider.FileAsync(id));
        var otherParent = Documents(Parent(other, other.AvaParent, "Ana Test"));
        Assert.Empty(await otherParent.MineAsync());
        Assert.Equal([DocumentService.NotYours], await otherParent.SignAsync(id, "Ana Test", confirmed: true));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.CentreDocuments.CountAsync(d => d.Id == id));
        db.DocumentAcknowledgements.Add(new DocumentAcknowledgement
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, DocumentId = id, UserId = other.AvaParent, SignedByName = "Outsider", SignedAtUtc = DateTimeOffset.UtcNow,
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
