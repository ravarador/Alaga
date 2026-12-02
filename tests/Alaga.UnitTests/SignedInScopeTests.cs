using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Identity;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 0.2, task 4: the signed-in person's organisation sets the database's tenant scope,
/// and their name is what the audit log records.
/// </summary>
public class SignedInScopeTests
{
    private static readonly Guid UserId = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrganisationId = new("22222222-2222-4222-8222-222222222222");
    private static readonly Guid CentreId = new("33333333-3333-4333-8333-333333333333");

    private static ClaimsPrincipal SignedIn(params Claim[] claims) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, UserId.ToString()), new Claim(ClaimTypes.Name, "maria@example.test"), .. claims],
            authenticationType: "Identity.Application"));

    private static CurrentUser Current(ClaimsPrincipal user) => new() { User = user };

    [Fact]
    public void SignedOut_SeesNoOrganisation()
    {
        var context = new SignedInTenantContext(new CurrentUser());

        Assert.Equal(TenantScope.None, context.Scope);
    }

    [Fact]
    public void SignedInWithAnOrganisation_IsScopedToIt()
    {
        var user = SignedIn(new Claim(AlagaClaims.OrganisationId, OrganisationId.ToString()));

        var scope = new SignedInTenantContext(Current(user)).Scope;

        Assert.Equal(OrganisationId, scope.OrganisationId);
        Assert.False(scope.IsSystem);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void SignedInWithoutAValidOrganisation_SeesNoOrganisation(string? organisationClaim)
    {
        var user = organisationClaim is null ? SignedIn() : SignedIn(new Claim(AlagaClaims.OrganisationId, organisationClaim));

        Assert.Equal(TenantScope.None, new SignedInTenantContext(Current(user)).Scope);
    }

    [Fact]
    public void OrganisationClaim_OnASignedOutIdentity_IsIgnored()
    {
        var notAuthenticated = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AlagaClaims.OrganisationId, OrganisationId.ToString())]));

        Assert.Equal(TenantScope.None, new SignedInTenantContext(Current(notAuthenticated)).Scope);
    }

    [Fact]
    public void AuditActor_IsTheSignedInPerson()
    {
        var actor = new SignedInAuditActor(Current(SignedIn(new Claim(AlagaClaims.DisplayName, "Maria Santos"))));

        Assert.Equal(UserId, actor.UserId);
        Assert.Equal("Maria Santos", actor.Name);
    }

    [Fact]
    public void AuditActor_WhenSignedOut_IsUnknown()
    {
        var actor = new SignedInAuditActor(new CurrentUser());

        Assert.Null(actor.UserId);
        Assert.Equal("Unknown", actor.Name);
    }

    [Fact]
    public void AuditActor_FollowsTheUserWhenTheyChange()
    {
        var current = new CurrentUser();
        var actor = new SignedInAuditActor(current);

        current.User = SignedIn(new Claim(AlagaClaims.DisplayName, "Maria Santos"));

        Assert.Equal("Maria Santos", actor.Name);
    }

    [Fact]
    public void Roles_RoundTripThroughClaims()
    {
        var user = SignedIn(
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.Owner, null)),
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.Director, CentreId)));

        Assert.Equal([(Role.Owner, (Guid?)null), (Role.Director, CentreId)], AlagaClaims.RolesOf(user));
    }

    [Theory]
    [InlineData("NotARole")]
    [InlineData("Director:not-a-guid")]
    [InlineData("42")]
    [InlineData("")]
    public void Roles_IgnoreClaimsThatDontParse(string value)
    {
        var user = SignedIn(new Claim(AlagaClaims.Role, value));

        Assert.Empty(AlagaClaims.RolesOf(user));
    }

    private static readonly Guid OtherOrganisationId = new("44444444-4444-4444-8444-444444444444");

    private static readonly Membership[] TwoOrganisations =
    [
        new(OrganisationId, "Alpha", Role.Parent, CentreId, "Alpha West"),
        new(OtherOrganisationId, "Beta", Role.Educator, null, null),
    ];

    [Fact]
    public void WithNothingChosen_TheFirstOrganisationIsUsed_OrNone()
    {
        Assert.Equal(OrganisationId, AlagaClaims.ChooseOrganisation(TwoOrganisations, chosen: null));
        Assert.Null(AlagaClaims.ChooseOrganisation([], chosen: null));
    }

    [Fact]
    public void AChosenOrganisation_IsUsed_WhileThePersonHoldsARoleThere()
    {
        Assert.Equal(OtherOrganisationId, AlagaClaims.ChooseOrganisation(TwoOrganisations, OtherOrganisationId));
    }

    [Fact]
    public void AChosenOrganisationWithoutARole_IsIgnored()
    {
        // The choice comes from a cookie the browser can edit; it must not open another organisation.
        var stranger = new Guid("55555555-5555-4555-8555-555555555555");

        Assert.Equal(OrganisationId, AlagaClaims.ChooseOrganisation(TwoOrganisations, stranger));
        Assert.Null(AlagaClaims.ChooseOrganisation([], stranger));
    }

    [Fact]
    public void Organisations_ReadBackFromTheirClaims()
    {
        var user = SignedIn(
            new Claim(AlagaClaims.Organisation, AlagaClaims.OrganisationValue(OrganisationId, "Alpha Child Care")),
            new Claim(AlagaClaims.Organisation, AlagaClaims.OrganisationValue(OtherOrganisationId, "Beta & Sons Daycare")));

        Assert.Equal(
            [(OrganisationId, "Alpha Child Care"), (OtherOrganisationId, "Beta & Sons Daycare")],
            AlagaClaims.OrganisationsOf(user));
    }

    [Theory]
    [InlineData("not-a-guid Alpha")]
    [InlineData("00000000-0000-0000-0000-000000000000 Alpha")]
    [InlineData("22222222-2222-4222-8222-222222222222")]
    public void Organisations_IgnoreClaimsThatDontParse(string value)
    {
        Assert.Empty(AlagaClaims.OrganisationsOf(SignedIn(new Claim(AlagaClaims.Organisation, value))));
    }

    [Fact]
    public void Organisations_OfASignedOutIdentity_AreIgnored()
    {
        var notAuthenticated = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AlagaClaims.Organisation, AlagaClaims.OrganisationValue(OrganisationId, "Alpha"))]));

        Assert.Empty(AlagaClaims.OrganisationsOf(notAuthenticated));
    }
}
