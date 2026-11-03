using Childcare.Shared;
using Childcare.Shared.Pages;

namespace Childcare.UnitTests;

public class LandingPageTests : BunitContext
{
    [Fact]
    public void ShowsProductNameAndHeadline()
    {
        var page = Render<Landing>();

        Assert.Equal(Product.Name, page.Find("[data-testid=product-name]").TextContent);
        Assert.Equal("Run your whole centre from one calm, reliable app.", page.Find("h1").TextContent);
    }

    [Fact]
    public void ShowsBuildVersionInFooter()
    {
        var page = Render<Landing>();

        Assert.Equal(BuildVersion.Current, page.Find("footer [data-testid=build-version]").TextContent);
    }

    [Fact]
    public void LinksToSystemStatus()
    {
        var page = Render<Landing>();

        var statusLinks = page.FindAll("a[href=status]");
        Assert.NotEmpty(statusLinks);
        Assert.Contains(statusLinks, link => link.TextContent == "System status");
    }

    [Fact]
    public void InPageLinksPointAtExistingSections()
    {
        var page = Render<Landing>();

        var anchors = page.FindAll("a[href^='#']").Select(a => a.GetAttribute("href")![1..]).Distinct().ToList();
        Assert.NotEmpty(anchors);
        foreach (var id in anchors)
        {
            Assert.Single(page.FindAll($"#{id}"));
        }
    }

    [Fact]
    public void DoesNotNeedTheApi()
    {
        // No IPlatformStatusClient is registered: the landing page must render without one.
        var page = Render<Landing>();

        Assert.Empty(page.FindAll("[data-testid=api-status]"));
    }
}
