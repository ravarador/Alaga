using Alaga.Data.Demo;
using Alaga.Data.Entities;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.2, task 2: the list of test logins.</summary>
public class DemoDataTests
{
    [Fact]
    public void Logins_CoverEachRoleInTheChecklistOnce()
    {
        Assert.Equal(
            [Role.Owner, Role.Director, Role.Educator, Role.BillingAdmin, Role.Parent],
            DemoData.Logins.Select(l => l.Role));
    }

    [Fact]
    public void Logins_HaveDistinctEmails()
    {
        Assert.Equal(DemoData.Logins.Count, DemoData.Logins.Select(l => l.Email.ToUpperInvariant()).Distinct().Count());
    }

    [Fact]
    public void Logins_OwnerAndBillingAdminCoverTheOrganisation_OthersTheCentre()
    {
        Assert.Equal(
            [Role.Owner, Role.BillingAdmin],
            DemoData.Logins.Where(l => l.WholeOrganisation).Select(l => l.Role));
    }

    [Fact]
    public void SecondOrganisation_IsSeparateFromTheFirst()
    {
        Assert.NotEqual(DemoData.OrganisationId, DemoData.SecondOrganisationId);
        Assert.NotEqual(DemoData.CentreId, DemoData.SecondCentreId);
        Assert.NotEqual(DemoData.OrganisationName, DemoData.SecondOrganisationName);
        var firstEmails = DemoData.Logins.Select(l => l.Email.ToUpperInvariant()).ToHashSet();
        Assert.DoesNotContain(DemoData.SecondOrganisationLogins, l => firstEmails.Contains(l.Email.ToUpperInvariant()));
    }
}
