using System.Security.Claims;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 1: the public inquiry form against SQL Server. An inquiry lands in the
/// centre's own organisation, written as the inquiry form and audited; the family's email repeats
/// nothing they typed; a robot's form and a sender over the limit keep nothing; only the centre's
/// managers list its inquiries, and another organisation sees none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class InquiryDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west);
    }

    private const string BaseUri = "https://alaga.example/";

    private static readonly ClaimsPrincipal SignedOut = new(new ClaimsIdentity());

    private async Task<InquiryService> ServiceAsync(ClaimsPrincipal? user = null, IEmailSender? email = null, InquiryLimiter? limiter = null) =>
        new(new SignedInDatabase(fixture, user ?? SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user ?? SignedOut },
            TimeProvider.System, email ?? new DevelopmentOutbox(), limiter ?? new InquiryLimiter(), NullLogger<InquiryService>.Instance);

    private static InquiryInput Input(string childFirst = "Noah") => new(
        childFirst, "Tremblay", DateOnly.FromDateTime(DateTime.Today).AddYears(-2), DateOnly.FromDateTime(DateTime.Today).AddMonths(3),
        CareDays.Monday | CareDays.Tuesday | CareDays.Wednesday, "  Claire Tremblay ", " claire@example.ca ", null,
        "Visit https://spam.example now", Consent: true);

    [Fact]
    public async Task AnInquiry_LandsInTheCentresOrganisation_AsTheInquiryForm_AndTheFamilyIsTold()
    {
        var place = await SavedPlaceAsync("Inquiries kept");
        var outbox = new DevelopmentOutbox();
        var service = await ServiceAsync(email: outbox);

        Assert.Equal(new InquiryCentre(place.Centre.Id, place.Centre.Name), await service.CentreAsync(place.Centre.Id));
        var result = await service.SubmitAsync(place.Centre.Id, Input(), "203.0.113.1", BaseUri);

        Assert.True(result.Sent);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var inquiry = await db.Inquiries.SingleAsync(i => i.CentreId == place.Centre.Id);
        Assert.Equal(("Noah", "Tremblay", "Claire Tremblay", "claire@example.ca"), (inquiry.ChildFirstName, inquiry.ChildLastName, inquiry.ParentName, inquiry.ParentEmail));
        Assert.Equal(CareDays.Monday | CareDays.Tuesday | CareDays.Wednesday, inquiry.Days);
        var entry = await db.AuditLog.SingleAsync(e => e.EntityType == "Inquiry" && e.EntityId == inquiry.Id.ToString());
        Assert.Equal((AuditAction.Added, InquiryService.ActorName, (Guid?)null), (entry.Action, entry.ActorName, entry.ActorUserId));

        // The email names the centre and nothing the family typed.
        var email = Assert.Single(outbox.Newest(), m => m.To == "claire@example.ca");
        Assert.Equal($"Your inquiry to {place.Centre.Name}", email.Subject);
        Assert.DoesNotContain("spam.example", email.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Noah", email.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFormThatIsntRight_KeepsNothing()
    {
        var place = await SavedPlaceAsync("Inquiries refused");
        var service = await ServiceAsync();

        var missing = await service.SubmitAsync(place.Centre.Id, Input() with { ParentEmail = "", Consent = false }, "203.0.113.2", BaseUri);
        var unknown = await service.SubmitAsync(Guid.NewGuid(), Input(), "203.0.113.2", BaseUri);
        var robot = await service.SubmitAsync(place.Centre.Id, Input() with { Trap = "https://spam.example" }, "203.0.113.2", BaseUri);

        Assert.Equal(2, missing.Problems.Count);
        Assert.False(unknown.Sent);
        Assert.Null(await service.CentreAsync(Guid.NewGuid()));
        Assert.True(robot.Sent); // It looks sent to the robot...
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(0, await db.Inquiries.CountAsync(i => i.CentreId == place.Centre.Id)); // ...and nothing is kept.
    }

    [Fact]
    public async Task OneSender_IsTurnedAway_AfterFiveAnHour()
    {
        var place = await SavedPlaceAsync("Inquiries limited");
        var service = await ServiceAsync();

        for (var i = 0; i < InquiryLimiter.PerHour; i++)
        {
            Assert.True((await service.SubmitAsync(place.Centre.Id, Input($"Child{i}"), "203.0.113.3", BaseUri)).Sent);
        }
        var sixth = await service.SubmitAsync(place.Centre.Id, Input("Sixth"), "203.0.113.3", BaseUri);

        Assert.Equal([InquiryService.TooMany], sixth.Problems);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(InquiryLimiter.PerHour, await db.Inquiries.CountAsync(i => i.CentreId == place.Centre.Id));
    }

    [Fact]
    public async Task OnlyTheCentresManagers_ListItsInquiries_AndAnotherOrganisationSeesNone()
    {
        var place = await SavedPlaceAsync("Inquiries listed");
        var other = await SavedPlaceAsync("Inquiries elsewhere");
        var form = await ServiceAsync();
        await form.SubmitAsync(place.Centre.Id, Input("Older"), "203.0.113.4", BaseUri);
        await form.SubmitAsync(place.Centre.Id, Input("Newer"), "203.0.113.4", BaseUri);
        await form.SubmitAsync(place.West.Id, Input("West"), "203.0.113.4", BaseUri);

        var director = await ServiceAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director"));
        Assert.Equal([place.Centre.Name, place.West.Name], (await director.CentresAsync()).Select(c => c.Name));
        Assert.Equal(["Newer Tremblay", "Older Tremblay"], (await director.ListAsync(place.Centre.Id)).Select(r => r.ChildName));

        // A director of the west centre only, and an educator: not the main centre's.
        var westDirector = await ServiceAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id, "West director"));
        Assert.Equal([place.West.Name], (await westDirector.CentresAsync()).Select(c => c.Name));
        await Assert.ThrowsAsync<InvalidOperationException>(() => westDirector.ListAsync(place.Centre.Id));
        var educator = await ServiceAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id));
        Assert.Empty(await educator.CentresAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => educator.ListAsync(place.Centre.Id));

        // Another organisation's director, even with this centre's ID: nothing, by row-level security.
        var otherDirector = await ServiceAsync(SignedInDatabase.Person(other.Organisation.Id, Role.Director, centreId: null, "Other director"));
        Assert.DoesNotContain(await otherDirector.CentresAsync(), c => c.Id == place.Centre.Id);
        Assert.Empty(await otherDirector.ListAsync(place.Centre.Id));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.Inquiries.CountAsync(i => i.OrganisationId == place.Organisation.Id));
    }
}
