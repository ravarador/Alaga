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

    [Fact]
    public void TheDemoCentre_HasEnoughChildren_ForTheRatioChecksInTheMilestone12Checklist()
    {
        // A 6th toddler with one educator is over ratio; 8 are within the reduced ratio at 7:15 and
        // a 9th is over it; 4 infants with one educator are over at any time
        // (docs/design/ratio-spec.md, section 4, examples 1 to 5). And 5 to mark absent at once.
        Assert.Equal(9, DemoData.Children.Count(c => c.RoomId == DemoData.ToddlerRoom.Id));
        Assert.Equal(4, DemoData.Children.Count(c => c.RoomId == DemoData.InfantRoom.Id));
    }

    [Fact]
    public void DemoPins_AreValidAndDistinct_AndTheCookHasNone()
    {
        var pins = DemoData.Staff.Where(s => s.Pin is not null).Select(s => s.Pin!).ToList();
        Assert.All(pins, pin => Assert.Null(Alaga.Web.Tablets.TabletRules.CheckPin(pin)));
        Assert.Equal(pins.Count, pins.Distinct().Count());
        Assert.All(DemoData.Staff, s => Assert.Equal(s.Kind != StaffKind.Other, s.Pin is not null));
    }

    /// <summary>A posting notice goes up where anyone at the centre can read it, so its page asks not to name anyone.</summary>
    [Fact]
    public void APostingNotice_NamesNobody()
    {
        var names = DemoData.Children.Select(c => c.FirstName).Concat(DemoData.Staff.SelectMany(s => s.FullName.Split(' '))).ToHashSet();

        Assert.All(DemoData.Occurrences, o =>
            Assert.DoesNotContain($"{o.NoticeSummary} {o.NoticeActionTaken}".Split(' ', '.', ',', ';'), names.Contains));
    }
}
