using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Components.Layout;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>
/// The menu's button on a phone, where the menu itself is closed: it says which part of the app the open
/// page is in. A parent has no such button, since their few places stay in sight.
/// </summary>
public class MainMenuTests : BunitContext
{
    public MainMenuTests() => Services.AddLocalization(options => options.ResourcesPath = "Resources");

    [Theory]
    [InlineData("app", "Today")]
    [InlineData("app?done=1", "Today")]
    [InlineData("app/children", "Children")]
    [InlineData("app/children/0a1a6a00-0000-4000-8000-000000000301/plan?print=1#steps", "Children")]
    [InlineData("app/schedule/timesheets", "Schedule")]
    [InlineData("app/menus/allergies/", "Menus")]
    // Pages that no menu entry leads to.
    [InlineData("app/account/passkeys", "Menu")]
    [InlineData("app/not-allowed", "Menu")]
    // Its address starts like Children's, but it is another page.
    [InlineData("app/childrens-day", "Menu")]
    public void TheButton_SaysWhichPartOfTheAppThisIs(string address, string expected)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);

        Assert.Equal(expected, Button(Render(Role.Director)).TextContent);
    }

    [Fact]
    public void TheButton_FollowsAPageThatChangesWithoutANewLoad()
    {
        var menu = Render(Role.Director);
        Assert.Equal("Menu", Button(menu).TextContent);

        Services.GetRequiredService<NavigationManager>().NavigateTo("app/rooms");

        menu.WaitForAssertion(() => Assert.Equal("Rooms", Button(menu).TextContent));
    }

    [Fact]
    public void TheButton_OpensTheMenu()
    {
        var menu = Render(Role.Educator);

        var links = menu.Find("[data-testid=menu]");
        Assert.Equal("auto", links.GetAttribute("popover"));
        Assert.Equal(links.Id, Button(menu).GetAttribute("popovertarget"));
    }

    [Fact]
    public void AParent_HasTheirPlacesInSight_AndNoButton()
    {
        var menu = Render(Role.Parent, isShort: true);

        Assert.Empty(menu.FindAll("button"));
        var links = menu.Find("[data-testid=menu]");
        // A popover would stay hidden until something opens it.
        Assert.False(links.HasAttribute("popover"));
        Assert.Equal(["Today", "My children"], links.QuerySelectorAll("a").Select(a => a.TextContent));
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<MainMenu> menu) => menu.Find("nav > button");

    private IRenderedComponent<MainMenu> Render(Role role, bool isShort = false)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(role, Guid.NewGuid())),
            ],
            authenticationType: "Identity.Application"));
        return Render<MainMenu>(menu => menu.Add(m => m.User, user).Add(m => m.IsShort, isShort));
    }
}
