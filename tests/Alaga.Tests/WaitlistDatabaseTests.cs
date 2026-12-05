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
/// Milestone 2.5, task 2: the ranked waitlist against SQL Server. Every inquiry is a child waiting
/// in their age group; a priority moves a child ahead; a child taken off with a reason leaves the
/// list and can come back; the centre's policy reaches the form and the family's link, which shows
/// only their child's place; every change is audited under the director; only the centre's
/// managers change it, and another organisation can't see or touch it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class WaitlistDatabaseTests(AspireAppFixture fixture)
{
    private const string BaseUri = "https://alaga.example/";

    private static readonly ClaimsPrincipal SignedOut = new(new ClaimsIdentity());

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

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

    private async Task<WaitlistService> WaitlistAsync(ClaimsPrincipal? user = null) =>
        new(new SignedInDatabase(fixture, user ?? SignedOut), await fixture.DatabaseOptionsAsync(),
            new CurrentUser { User = user ?? SignedOut }, TimeProvider.System);

    private async Task<InquiryService> FormAsync(IEmailSender email) =>
        new(new SignedInDatabase(fixture, SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = SignedOut },
            TimeProvider.System, email, new InquiryLimiter(), NullLogger<InquiryService>.Instance);

    private static ClaimsPrincipal Director(Place place, string name = "Dana Director") =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, name);

    /// <summary>Sends an inquiry for a child of <paramref name="ageMonths"/> on the start date, and returns the family's link token.</summary>
    private static async Task<string> AskAsync(InquiryService form, DevelopmentOutbox outbox, Guid centreId, string child, int ageMonths)
    {
        var start = Today.AddMonths(3);
        var email = $"{child.ToLowerInvariant()}@family.example";
        var result = await form.SubmitAsync(centreId, new InquiryInput(
            child, "Test", start.AddMonths(-ageMonths), start, CareDays.Weekdays, $"{child}'s parent", email, null, null, Consent: true),
            $"198.51.100.{Random.Shared.Next(1, 255)}", BaseUri);
        Assert.True(result.Sent, string.Join(" ", result.Problems));
        var link = Assert.Single(outbox.Newest(), m => m.To == email).Link!;
        Assert.StartsWith($"{BaseUri}waitlist/", link);
        return link[(link.LastIndexOf('/') + 1)..];
    }

    private static IEnumerable<(string Group, int Position, string Child)> Places(Waitlist waitlist) =>
        waitlist.Groups.SelectMany(g => g.Entries.Select(e => (g.Title, e.Position, e.ChildName)));

    [Fact]
    public async Task EveryInquiry_WaitsInItsAgeGroup_InTheOrderItCame_AndTheFamilySeesOnlyItsPlace()
    {
        var place = await SavedPlaceAsync("Waitlist ranked");
        var outbox = new DevelopmentOutbox();
        var form = await FormAsync(outbox);
        var ava = await AskAsync(form, outbox, place.Centre.Id, "Ava", ageMonths: 24);
        var ben = await AskAsync(form, outbox, place.Centre.Id, "Ben", ageMonths: 6);
        var cal = await AskAsync(form, outbox, place.Centre.Id, "Cal", ageMonths: 20);
        await AskAsync(form, outbox, place.West.Id, "Wes", ageMonths: 20);

        var waitlist = await (await WaitlistAsync(Director(place))).LoadAsync(place.Centre.Id);

        Assert.Equal([("Infant", 1, "Ben Test"), ("Toddler", 1, "Ava Test"), ("Toddler", 2, "Cal Test")], Places(waitlist));
        Assert.Empty(waitlist.Closed);

        // The link keeps only a hash, and shows the family their child's place and nothing of anyone else's.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var kept = await db.Inquiries.SingleAsync(i => i.CentreId == place.Centre.Id && i.ChildFirstName == "Cal");
            Assert.Equal(WaitlistLinks.HashOf(cal), kept.PositionLinkHash);
        }
        var signedOut = await WaitlistAsync();
        var calsPlace = await signedOut.PositionAsync(cal);
        Assert.Equal(new WaitlistPosition(place.Centre.Name, Today.AddMonths(3), "Toddler", 2, 2, null), calsPlace);
        Assert.Equal((1, 1), ((await signedOut.PositionAsync(ben))!.Position, (await signedOut.PositionAsync(ben))!.Waiting));
        Assert.Equal(1, (await signedOut.PositionAsync(ava))!.Position);
        Assert.Null(await signedOut.PositionAsync(WaitlistLinks.Create().Token));
        Assert.Null(await signedOut.PositionAsync("not-a-link"));
    }

    [Fact]
    public async Task APriority_MovesAChildAhead_AndIsAuditedUnderTheDirector()
    {
        var place = await SavedPlaceAsync("Waitlist priority");
        var outbox = new DevelopmentOutbox();
        var form = await FormAsync(outbox);
        await AskAsync(form, outbox, place.Centre.Id, "Ava", ageMonths: 24);
        await AskAsync(form, outbox, place.Centre.Id, "Ben", ageMonths: 24);
        var cal = await AskAsync(form, outbox, place.Centre.Id, "Cal", ageMonths: 24);
        var director = await WaitlistAsync(Director(place));
        var calId = (await director.LoadAsync(place.Centre.Id)).Groups.Single().Entries.Single(e => e.ChildName == "Cal Test").Id;

        Assert.Null(await director.SetPriorityAsync(calId, WaitlistPriority.Sibling));

        var waitlist = await director.LoadAsync(place.Centre.Id);
        Assert.Equal(["Cal Test", "Ava Test", "Ben Test"], waitlist.Groups.Single().Entries.Select(e => e.ChildName));
        Assert.Equal(WaitlistPriority.Sibling, waitlist.Groups.Single().Entries[0].Priority);
        Assert.Equal(1, (await (await WaitlistAsync()).PositionAsync(cal))!.Position);
        Assert.Equal("Choose a priority from the list.", await director.SetPriorityAsync(calId, (WaitlistPriority)42));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var entry = await db.AuditLog.Where(e => e.EntityType == "Inquiry" && e.EntityId == calId.ToString() && e.Action == AuditAction.Modified).SingleAsync();
        Assert.Equal("Dana Director", entry.ActorName);
        Assert.Contains("\"Sibling\"", entry.Changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChildTakenOff_LeavesTheList_WithAReason_AndCanComeBack()
    {
        var place = await SavedPlaceAsync("Waitlist closed");
        var outbox = new DevelopmentOutbox();
        var form = await FormAsync(outbox);
        var ava = await AskAsync(form, outbox, place.Centre.Id, "Ava", ageMonths: 24);
        var ben = await AskAsync(form, outbox, place.Centre.Id, "Ben", ageMonths: 24);
        var director = await WaitlistAsync(Director(place));
        var avaId = (await director.LoadAsync(place.Centre.Id)).Groups.Single().Entries[0].Id;

        Assert.Equal("Say why the child is coming off the waitlist.", await director.CloseAsync(avaId, "  "));
        Assert.Equal($"The reason can be at most {Inquiry.MaxReasonLength} characters.", await director.CloseAsync(avaId, new string('x', Inquiry.MaxReasonLength + 1)));
        Assert.Null(await director.CloseAsync(avaId, " The family took a place elsewhere "));
        Assert.Equal("That child is already off the waitlist.", await director.CloseAsync(avaId, "Again"));
        Assert.Equal(WaitlistService.NotFound, await director.SetPriorityAsync(avaId, WaitlistPriority.Sibling));

        var waitlist = await director.LoadAsync(place.Centre.Id);
        Assert.Equal([("Toddler", 1, "Ben Test")], Places(waitlist));
        var closed = Assert.Single(waitlist.Closed);
        Assert.Equal(("Ava Test", "The family took a place elsewhere", "Dana Director"), (closed.ChildName, closed.Reason, closed.ClosedBy));
        var signedOut = await WaitlistAsync();
        Assert.Null((await signedOut.PositionAsync(ava))!.Position);
        Assert.Equal((1, 1), ((await signedOut.PositionAsync(ben))!.Position, (await signedOut.PositionAsync(ben))!.Waiting));

        // Back on, in the place the inquiry's date gives her.
        Assert.Null(await director.ReopenAsync(avaId));
        Assert.Equal("That child is already on the waitlist.", await director.ReopenAsync(avaId));
        Assert.Equal([("Toddler", 1, "Ava Test"), ("Toddler", 2, "Ben Test")], Places(await director.LoadAsync(place.Centre.Id)));
        Assert.Equal(1, (await signedOut.PositionAsync(ava))!.Position);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var changes = await db.AuditLog
            .Where(e => e.EntityType == "Inquiry" && e.EntityId == avaId.ToString() && e.Action == AuditAction.Modified)
            .OrderBy(e => e.Id).Select(e => e.ActorName).ToListAsync();
        Assert.Equal(["Dana Director", "Dana Director"], changes);
    }

    [Fact]
    public async Task TheCentresPolicy_ReachesTheFormAndTheFamily_AndIsAudited()
    {
        var place = await SavedPlaceAsync("Waitlist policy");
        var outbox = new DevelopmentOutbox();
        var form = await FormAsync(outbox);
        var ava = await AskAsync(form, outbox, place.Centre.Id, "Ava", ageMonths: 24);
        var director = await WaitlistAsync(Director(place));
        const string Policy = "Siblings of children at the centre go first.\nThen everyone by the date they asked. There is no fee.";

        Assert.Equal($"The policy can be at most {Centre.MaxWaitlistPolicyLength} characters.",
            await director.SavePolicyAsync(place.Centre.Id, new string('x', Centre.MaxWaitlistPolicyLength + 1)));
        Assert.Null(await director.SavePolicyAsync(place.Centre.Id, $"  {Policy}  "));

        Assert.Equal(Policy, (await director.LoadAsync(place.Centre.Id)).Policy);
        Assert.Equal(Policy, (await form.CentreAsync(place.Centre.Id))!.WaitlistPolicy);
        Assert.Null((await form.CentreAsync(place.West.Id))!.WaitlistPolicy);
        Assert.Equal(Policy, (await (await WaitlistAsync()).PositionAsync(ava))!.Policy);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var entry = await db.AuditLog.SingleAsync(e => e.EntityType == "Centre" && e.EntityId == place.Centre.Id.ToString() && e.Action == AuditAction.Modified);
            Assert.Equal("Dana Director", entry.ActorName);
            Assert.Contains("WaitlistPolicy", entry.Changes, StringComparison.Ordinal);
        }

        // Blank takes it away.
        Assert.Null(await director.SavePolicyAsync(place.Centre.Id, " "));
        Assert.Null((await director.LoadAsync(place.Centre.Id)).Policy);
    }

    [Fact]
    public async Task OnlyTheCentresManagers_ChangeItsWaitlist_AndAnotherOrganisationCantSeeOrTouchIt()
    {
        var place = await SavedPlaceAsync("Waitlist guarded");
        var other = await SavedPlaceAsync("Waitlist elsewhere");
        var outbox = new DevelopmentOutbox();
        var form = await FormAsync(outbox);
        await AskAsync(form, outbox, place.Centre.Id, "Ava", ageMonths: 24);
        var avaId = (await (await WaitlistAsync(Director(place))).LoadAsync(place.Centre.Id)).Groups.Single().Entries.Single().Id;

        // A director of the west centre only, and an educator at the main one: not theirs to change.
        foreach (var person in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id, "West director"),
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
        })
        {
            var service = await WaitlistAsync(person);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.LoadAsync(place.Centre.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.SavePolicyAsync(place.Centre.Id, "Mine"));
            Assert.Equal(WaitlistService.NotAllowed, await service.SetPriorityAsync(avaId, WaitlistPriority.Other));
            Assert.Equal(WaitlistService.NotAllowed, await service.CloseAsync(avaId, "Mine"));
        }

        // Another organisation's director, even with the IDs: nothing, by row-level security.
        var outsider = await WaitlistAsync(Director(other, "Other director"));
        var seen = await outsider.LoadAsync(place.Centre.Id);
        Assert.Empty(seen.Groups);
        Assert.Equal(WaitlistService.NotFound, await outsider.SetPriorityAsync(avaId, WaitlistPriority.Other));
        Assert.Equal(WaitlistService.NotFound, await outsider.CloseAsync(avaId, "Mine"));
        Assert.Equal(WaitlistService.NotFound, await outsider.ReopenAsync(avaId));
        Assert.Equal(WaitlistService.NotAllowed, await outsider.SavePolicyAsync(place.Centre.Id, "Mine"));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var ava = await db.Inquiries.SingleAsync(i => i.Id == avaId);
        Assert.Equal((WaitlistPriority.None, (DateTimeOffset?)null), (ava.Priority, ava.ClosedAtUtc));
        Assert.Null((await db.Centres.SingleAsync(c => c.Id == place.Centre.Id)).WaitlistPolicy);
    }
}
