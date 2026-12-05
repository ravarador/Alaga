using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Identity;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.2, task 7b: who may invite whom, and to where.</summary>
public class InvitationRulesTests
{
    private static readonly Guid OwnCentre = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OtherCentre = new("55555555-5555-4555-8555-555555555555");

    private static ClaimsPrincipal As(Role role, Guid? centreId = null) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(role, centreId))],
            authenticationType: "Identity.Application"));

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.Parent)]
    [InlineData(Role.Director)]
    public void Owner_InvitesCentreRoles_ToAnyCentre(Role role)
    {
        Assert.Null(InvitationRules.Refusal(As(Role.Owner), role, OtherCentre));
    }

    [Theory]
    [InlineData(Role.Owner)]
    [InlineData(Role.BillingAdmin)]
    public void Owner_InvitesOrganisationRoles_WithoutACentre(Role role)
    {
        Assert.Null(InvitationRules.Refusal(As(Role.Owner), role, null));
        Assert.NotNull(InvitationRules.Refusal(As(Role.Owner), role, OwnCentre));
    }

    [Fact]
    public void CentreRoles_NeedACentre()
    {
        Assert.Equal("Choose the centre this person will be educator at.", InvitationRules.Refusal(As(Role.Owner), Role.Educator, null));
    }

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.Parent)]
    [InlineData(Role.Director)]
    public void Director_InvitesToTheirOwnCentre(Role role)
    {
        Assert.Null(InvitationRules.Refusal(As(Role.Director, OwnCentre), role, OwnCentre));
    }

    [Fact]
    public void Director_CantInviteToAnotherCentre()
    {
        Assert.Equal(
            "You can only invite people to a centre you direct.",
            InvitationRules.Refusal(As(Role.Director, OwnCentre), Role.Educator, OtherCentre));
    }

    [Theory]
    [InlineData(Role.Owner)]
    [InlineData(Role.BillingAdmin)]
    [InlineData(Role.RegionalManager)]
    public void Director_CantInviteOrganisationRoles(Role role)
    {
        Assert.NotNull(InvitationRules.Refusal(As(Role.Director, OwnCentre), role, null));
        Assert.DoesNotContain(role, InvitationRules.RolesFor(As(Role.Director, OwnCentre)));
    }

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.Parent)]
    [InlineData(Role.BillingAdmin)]
    public void OtherRoles_CantInviteAnyone(Role inviter)
    {
        var user = As(inviter, inviter == Role.BillingAdmin ? null : OwnCentre);

        Assert.Empty(InvitationRules.RolesFor(user));
        Assert.NotNull(InvitationRules.Refusal(user, Role.Parent, OwnCentre));
    }

    [Fact]
    public void Invitations_WorkForSevenDays()
    {
        Assert.Equal(TimeSpan.FromDays(7), new InvitationTokenProviderOptions().TokenLifespan);
        Assert.Equal(InvitationTokenProvider.ProviderName, new InvitationTokenProviderOptions().Name);
    }
}
