using Alaga.Shared.Children;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.1, task 2: the badges and flags every screen that shows a child uses.</summary>
public class HealthBadgesTests : BunitContext
{
    [Fact]
    public void SevereBadgesComeFirst_AndSayTheyAreSevere()
    {
        var badges = Render<HealthBadges>(p => p.Add(b => b.Badges,
        [
            new HealthBadge("Eggs", false, "Allergy"),
            new HealthBadge("Peanuts", true, "Allergy"),
        ]));

        var shown = badges.FindAll("[data-testid=health-badge]");
        Assert.Equal(2, shown.Count);
        Assert.Contains("Peanuts", shown[0].TextContent);
        Assert.Contains("severe", shown[0].ClassName);
        // Screen readers hear "Severe:", since the red colour alone says nothing to them.
        Assert.Equal("Severe: ", shown[0].QuerySelector(".visually-hidden")!.TextContent);
        Assert.Equal("Allergy, severe", shown[0].GetAttribute("title"));
        Assert.Equal("Eggs", shown[1].TextContent.Trim());
        Assert.DoesNotContain("severe", shown[1].ClassName);
    }

    [Fact]
    public void NoAlerts_ShowNothing()
    {
        var badges = Render<HealthBadges>(p => p.Add(b => b.Badges, []));

        Assert.Empty(badges.Markup.Trim());
    }

    [Fact]
    public void PickupFlags_NameEachPersonWhoMayNotPickUp()
    {
        var flags = Render<PickupFlags>(p => p.Add(f => f.Names, ["Daniel Santos"]));

        Assert.Equal("⛔ May not pick up: Daniel Santos", flags.Find("[data-testid=pickup-flag]").TextContent.Trim());
    }

    [Fact]
    public void NoPhotosFlag_ShowsOnlyForAChildWithoutConsent()
    {
        // Milestone 1.4, task 1.
        var flag = Render<NoPhotosFlag>(p => p.Add(f => f.Show, true));
        var shown = flag.Find("[data-testid=no-photos]");
        Assert.EndsWith("No photos", shown.TextContent.Trim());
        Assert.Equal("The family hasn't agreed to photos being shared", shown.GetAttribute("title"));

        Assert.Empty(Render<NoPhotosFlag>(p => p.Add(f => f.Show, false)).Markup.Trim());
    }
}
