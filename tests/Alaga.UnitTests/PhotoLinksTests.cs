using System.Security.Claims;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.1, task 5: a photo link works only for the person it was made for, in the
/// organisation they were signed in to, and only for 15 minutes.
/// </summary>
public class PhotoLinksTests
{
    private static readonly Guid UserA = new("aaaaaaaa-0000-4000-8000-00000000000a");
    private static readonly Guid UserB = new("bbbbbbbb-0000-4000-8000-00000000000b");
    private static readonly Guid OrganisationA = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrganisationB = new("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Photo = new("99999999-9999-4999-8999-999999999999");

    private readonly MovableTime time = new(new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.Zero));
    private readonly PhotoLinks links;

    public PhotoLinksTests()
    {
        links = new PhotoLinks(new EphemeralDataProtectionProvider(), time);
    }

    [Fact]
    public void ALink_IsARelativeAddressUnderAppPhotos_AndReadsBackForItsViewer()
    {
        var link = links.For(Viewer(UserA, OrganisationA), OrganisationA, Photo)!;

        Assert.StartsWith("app/photos/", link);
        var key = links.ReadFor(TokenOf(link), Viewer(UserA, OrganisationA));
        Assert.Equal(new PhotoLinks.PhotoKey(UserA, OrganisationA, Photo), key);
    }

    [Fact]
    public void AClassroomTablet_GetsLinksOfItsOwn_ThatNoAccountCanUse()
    {
        // Milestone 1.2, task 7: the pickup list's photos on an unlocked tablet.
        var tabletId = Guid.NewGuid();
        var tablet = Alaga.Web.Tablets.TabletClaims.Principal(OrganisationA, Guid.NewGuid(), tabletId, "Busy Bees tablet", Guid.NewGuid(), "Grace Mensah");
        var link = links.For(tablet, OrganisationA, Photo)!;

        Assert.Equal(new PhotoLinks.PhotoKey(tabletId, OrganisationA, Photo), links.ReadFor(TokenOf(link), tablet));
        Assert.Null(links.ReadFor(TokenOf(link), Viewer(UserA, OrganisationA)));
        Assert.Null(links.ReadFor(TokenOf(links.For(Viewer(UserA, OrganisationA), OrganisationA, Photo)!), tablet));
        var otherTablet = Alaga.Web.Tablets.TabletClaims.Principal(OrganisationA, Guid.NewGuid(), Guid.NewGuid(), "Tiny Steps tablet", Guid.NewGuid(), "Grace Mensah");
        Assert.Null(links.ReadFor(TokenOf(link), otherTablet));
    }

    [Fact]
    public void NoPhoto_OrNoSignedInViewer_GivesNoLink()
    {
        Assert.Null(links.For(Viewer(UserA, OrganisationA), OrganisationA, null));
        Assert.Null(links.For(new ClaimsPrincipal(new ClaimsIdentity()), OrganisationA, Photo));
    }

    [Fact]
    public void ACopiedLink_DoesNothingForSomeoneElse()
    {
        var token = TokenOf(links.For(Viewer(UserA, OrganisationA), OrganisationA, Photo)!);

        Assert.Null(links.ReadFor(token, Viewer(UserB, OrganisationA)));
        Assert.Null(links.ReadFor(token, new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Fact]
    public void ALink_StopsWorking_WhenItsViewerSwitchesOrganisation()
    {
        var token = TokenOf(links.For(Viewer(UserA, OrganisationA), OrganisationA, Photo)!);

        Assert.Null(links.ReadFor(token, Viewer(UserA, OrganisationB)));
    }

    [Fact]
    public void ALink_WorksFor15Minutes_AndThenStops()
    {
        var token = TokenOf(links.For(Viewer(UserA, OrganisationA), OrganisationA, Photo)!);

        time.Advance(TimeSpan.FromMinutes(14));
        Assert.NotNull(links.ReadFor(token, Viewer(UserA, OrganisationA)));

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(links.ReadFor(token, Viewer(UserA, OrganisationA)));
    }

    [Fact]
    public void AChangedOrMadeUpToken_IsRefused()
    {
        var token = TokenOf(links.For(Viewer(UserA, OrganisationA), OrganisationA, Photo)!);
        var changed = (token[^3] == 'A' ? token[..^3] + "B" : token[..^3] + "A") + token[^2..];

        Assert.Null(links.Read(changed));
        Assert.Null(links.Read("not-a-token"));
        Assert.Null(links.Read(""));
        // A token from another key ring (another server, or keys since replaced) is refused too.
        var elsewhere = new PhotoLinks(new EphemeralDataProtectionProvider(), time);
        Assert.Null(elsewhere.Read(token));
    }

    private static string TokenOf(string link) => link["app/photos/".Length..];

    private static ClaimsPrincipal Viewer(Guid userId, Guid organisationId) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(AlagaClaims.OrganisationId, organisationId.ToString())],
            authenticationType: "Identity.Application"));

    private sealed class MovableTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset now = now;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }
}
