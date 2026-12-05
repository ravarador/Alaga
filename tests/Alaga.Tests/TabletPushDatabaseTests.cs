using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Identity;
using Alaga.Web.Push;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.7, task 6: each app tablet's push ID, and push notifications to a centre's tablets,
/// against SQL Server. A tablet keeps the ID its install gives; an install registered again stops
/// notifying the tablet it was before, in any organisation; a push goes to the centre's current
/// tablets only, and an ID Firebase no longer knows is dropped. Every change is in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TabletPushDatabaseTests(AspireAppFixture fixture)
{
    private const string PushId = "eXampleFid_123-abc:APA91b.xyz";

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

    private async Task<TabletService> DirectorOfAsync(Place place)
    {
        var user = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director");
        return new TabletService(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user },
            new PasswordHasher<StaffMember>(), TimeProvider.System);
    }

    private static async Task<TabletIdentity> RegisteredAsync(TabletService director, Guid centreId, string name) =>
        (await director.IdentifyAsync(await director.RegisterAsync(centreId, name)))!;

    private async Task<ClassroomTablet> TabletAsync(Place place, Guid tabletId)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        return await db.ClassroomTablets.AsNoTracking().SingleAsync(t => t.Id == tabletId);
    }

    private async Task<List<string>> PushIdChangesAsync(Place place, Guid tabletId)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        return await db.AuditLog
            .Where(e => e.EntityType == "ClassroomTablet" && e.EntityId == tabletId.ToString() && e.Action == AuditAction.Modified && e.Changes.Contains("PushId"))
            .OrderBy(e => e.Id).Select(e => e.ActorName).ToListAsync();
    }

    [Fact]
    public async Task ATablet_KeepsItsPushId_AsTheTablet_InTheAuditLog()
    {
        var place = await SavedPlaceAsync("Push ID kept");
        var director = await DirectorOfAsync(place);
        var tablet = await RegisteredAsync(director, place.Centre.Id, "Busy Bees tablet");
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        await director.SetPushIdAsync(tablet, $"  {PushId} ");
        await director.SetPushIdAsync(tablet, PushId); // The same again changes nothing.

        var row = await TabletAsync(place, tablet.TabletId);
        Assert.Equal(PushId, row.PushId);
        Assert.True(row.PushIdUpdatedAtUtc >= before);
        Assert.Equal(["Busy Bees tablet"], await PushIdChangesAsync(place, tablet.TabletId));

        await director.SetPushIdAsync(tablet, "   ");
        Assert.Null((await TabletAsync(place, tablet.TabletId)).PushId);
        Assert.Equal(2, (await PushIdChangesAsync(place, tablet.TabletId)).Count);
    }

    [Theory]
    [InlineData("has a space")]
    [InlineData("slash/in/it")]
    [InlineData("quote\"in")]
    [InlineData("é-not-ascii")]
    public async Task APushId_FirebaseWouldntGive_IsRefused(string pushId)
    {
        var place = await SavedPlaceAsync("Push ID refused");
        var director = await DirectorOfAsync(place);
        var tablet = await RegisteredAsync(director, place.Centre.Id, "Busy Bees tablet");

        await Assert.ThrowsAsync<TabletRefusedException>(() => director.SetPushIdAsync(tablet, pushId));
        await Assert.ThrowsAsync<TabletRefusedException>(() => director.SetPushIdAsync(tablet, new string('a', ClassroomTablet.MaxPushIdLength + 1)));
        await director.SetPushIdAsync(tablet, new string('a', ClassroomTablet.MaxPushIdLength));

        Assert.Equal(new string('a', ClassroomTablet.MaxPushIdLength), (await TabletAsync(place, tablet.TabletId)).PushId);
    }

    [Fact]
    public async Task AnInstallRegisteredAgain_StopsNotifyingTheTabletItWasBefore_EvenInAnotherOrganisation()
    {
        var first = await SavedPlaceAsync("Push moved from");
        var second = await SavedPlaceAsync("Push moved to");
        var firstDirector = await DirectorOfAsync(first);
        var secondDirector = await DirectorOfAsync(second);
        var old = await RegisteredAsync(firstDirector, first.Centre.Id, "Old tablet");
        var sameOrganisation = await RegisteredAsync(firstDirector, first.West.Id, "West tablet");
        var otherOrganisation = await RegisteredAsync(secondDirector, second.Centre.Id, "New tablet");
        await firstDirector.SetPushIdAsync(old, PushId);

        await firstDirector.SetPushIdAsync(sameOrganisation, PushId);
        Assert.Null((await TabletAsync(first, old.TabletId)).PushId);
        Assert.Equal(PushId, (await TabletAsync(first, sameOrganisation.TabletId)).PushId);

        await secondDirector.SetPushIdAsync(otherOrganisation, PushId);
        Assert.Null((await TabletAsync(first, sameOrganisation.TabletId)).PushId);
        Assert.Equal(PushId, (await TabletAsync(second, otherOrganisation.TabletId)).PushId);

        // The first organisation's log names the push service, not the other organisation's tablet.
        Assert.Equal(["West tablet", TabletPushing.ActorName], await PushIdChangesAsync(first, sameOrganisation.TabletId));
        Assert.Equal(["Old tablet", "Push notifications"], await PushIdChangesAsync(first, old.TabletId));
    }

    [Fact]
    public async Task APush_GoesToTheCentresCurrentTabletsWithAnId_Only()
    {
        var place = await SavedPlaceAsync("Push sent");
        var other = await SavedPlaceAsync("Push not sent");
        var director = await DirectorOfAsync(place);
        var otherDirector = await DirectorOfAsync(other);
        var room = await RegisteredAsync(director, place.Centre.Id, "Room tablet");
        var office = await RegisteredAsync(director, place.Centre.Id, "Office tablet");
        var revoked = await RegisteredAsync(director, place.Centre.Id, "Old tablet");
        await RegisteredAsync(director, place.Centre.Id, "Tablet with no ID");
        var west = await RegisteredAsync(director, place.West.Id, "West tablet");
        var elsewhere = await RegisteredAsync(otherDirector, other.Centre.Id, "Another organisation's tablet");
        await director.SetPushIdAsync(room, "room-id");
        await director.SetPushIdAsync(office, "office-id");
        await director.SetPushIdAsync(revoked, "revoked-id");
        await director.RevokeAsync(revoked.TabletId);
        await director.SetPushIdAsync(west, "west-id");
        await otherDirector.SetPushIdAsync(elsewhere, "elsewhere-id");
        var outbox = new DevelopmentPushOutbox();

        var sent = await TabletPushing.SendAsync(await fixture.DatabaseOptionsAsync(), outbox, TimeProvider.System,
            new CentrePush(place.Organisation.Id, place.Centre.Id, TabletPushing.FamilyMessage));

        Assert.Equal(2, sent);
        Assert.Equal(["office-id", "room-id"], outbox.Newest().Select(p => p.PushId).Order());
        Assert.All(outbox.Newest(), p => Assert.Equal(TabletPushing.FamilyMessage, p.Note));

        // Another organisation's centre ID with this organisation's: nothing, by row-level security.
        var crossed = await TabletPushing.SendAsync(await fixture.DatabaseOptionsAsync(), outbox, TimeProvider.System,
            new CentrePush(place.Organisation.Id, other.Centre.Id, TabletPushing.FamilyMessage));
        Assert.Equal(0, crossed);
        Assert.Equal(2, outbox.Newest().Count);
    }

    [Fact]
    public void ANotification_SaysOnlyThatSomethingArrived()
    {
        // It travels through Google's servers and shows on a screen in the room: no names, no text.
        Assert.Equal("New message from a family", TabletPushing.FamilyMessage.Title);
        Assert.Equal("Unlock the tablet to read it.", TabletPushing.FamilyMessage.Body);
    }

    [Fact]
    public async Task AnIdFirebaseNoLongerKnows_IsDropped_AsThePushService()
    {
        var place = await SavedPlaceAsync("Push gone");
        var director = await DirectorOfAsync(place);
        var gone = await RegisteredAsync(director, place.Centre.Id, "Uninstalled tablet");
        var kept = await RegisteredAsync(director, place.Centre.Id, "Room tablet");
        await director.SetPushIdAsync(gone, "gone-id");
        await director.SetPushIdAsync(kept, "kept-id");
        var outbox = new DevelopmentPushOutbox();
        outbox.GoneIds["gone-id"] = true;

        var sent = await TabletPushing.SendAsync(await fixture.DatabaseOptionsAsync(), outbox, TimeProvider.System,
            new CentrePush(place.Organisation.Id, place.Centre.Id, TabletPushing.FamilyMessage));

        Assert.Equal(1, sent);
        Assert.Null((await TabletAsync(place, gone.TabletId)).PushId);
        Assert.Equal("kept-id", (await TabletAsync(place, kept.TabletId)).PushId);
        Assert.Equal(["Uninstalled tablet", TabletPushing.ActorName], await PushIdChangesAsync(place, gone.TabletId));
    }
}
