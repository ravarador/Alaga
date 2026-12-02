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
}
