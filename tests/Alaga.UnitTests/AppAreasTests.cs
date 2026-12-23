using System.Reflection;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Alaga.Web.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 0.2, task 5: each role sees its own menu, and pages refuse roles that may not see
/// them. The menu and the page checks come from the same list, so they can't drift apart.
/// </summary>
public class AppAreasTests
{
    private static readonly Guid CentreId = new("33333333-3333-4333-8333-333333333333");

    private static ClaimsPrincipal WithRoles(params Role[] roles) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                .. roles.Select(r => new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(r, r is Role.Owner or Role.BillingAdmin ? null : CentreId))),
            ],
            authenticationType: "Identity.Application"));

    private static string[] MenuLabels(ClaimsPrincipal user) =>
        AppAreas.MenuFor(user).Select(a => a.LabelFor(user)).ToArray();

    [Theory]
    [InlineData(Role.Owner, new[] { "Today", "Centres", "Attendance", "Rooms", "Children", "Observations", "Planner", "Calendar", "Outings", "Staff", "Schedule", "Safety", "Inspection", "Tablets", "Menus", "Daily reports", "Announcements", "Concerns", "Enrollment", "Documents", "Billing", "People", "Organisation", "Audit log" })]
    [InlineData(Role.Director, new[] { "Today", "Attendance", "Rooms", "Children", "Observations", "Planner", "Calendar", "Outings", "Staff", "Schedule", "Safety", "Inspection", "Tablets", "Menus", "Daily reports", "Announcements", "Concerns", "Enrollment", "Documents", "Billing", "People", "Audit log" })]
    [InlineData(Role.RegionalManager, new[] { "Today", "Centres", "Attendance", "Rooms", "Children", "Observations", "Planner", "Calendar", "Outings", "Staff", "Schedule", "Safety", "Inspection", "Tablets", "Menus", "Daily reports", "Announcements", "Concerns", "Enrollment", "Documents", "People", "Audit log" })]
    [InlineData(Role.Educator, new[] { "Today", "Rooms", "Children", "Observations", "Planner" })]
    [InlineData(Role.BillingAdmin, new[] { "Today", "Billing" })]
    [InlineData(Role.Parent, new string[0])]
    public void EachRole_SeesItsMenu(Role role, string[] expected)
    {
        Assert.Equal(expected, MenuLabels(WithRoles(role)));
    }

    [Fact]
    public void AParentsChildren_AreOnTheirOwnServerRenderedPages()
    {
        Assert.Equal("/app/family", AppAreas.Children.PathFor(WithRoles(Role.Parent)));
        Assert.Equal("/app/children", AppAreas.Children.PathFor(WithRoles(Role.Director)));
        Assert.Equal("/app/children", AppAreas.Children.PathFor(WithRoles(Role.Educator)));
        // Staff who are also parents keep the centre's children in the menu; the Children page
        // links them to their own children.
        Assert.Equal("/app/children", AppAreas.Children.PathFor(WithRoles(Role.Educator, Role.Parent)));
        Assert.Equal("/app/rooms", AppAreas.Rooms.PathFor(WithRoles(Role.Educator)));
    }

    [Fact]
    public void TheFiveTestLoginRoles_EachSeeADifferentMenu()
    {
        Role[] roles = [Role.Owner, Role.Director, Role.Educator, Role.BillingAdmin, Role.Parent];

        var menus = roles.Select(r => string.Join("|", MenuLabels(WithRoles(r)))).ToList();

        Assert.Equal(roles.Length, menus.Distinct().Count());
    }

    [Theory]
    [InlineData(new[] { Role.Parent }, "/app/family")]
    // Parent at two centres.
    [InlineData(new[] { Role.Parent, Role.Parent }, "/app/family")]
    [InlineData(new[] { Role.Director }, "/app")]
    [InlineData(new[] { Role.BillingAdmin }, "/app")]
    // Staff who are also parents keep Today and the menu.
    [InlineData(new[] { Role.Parent, Role.Educator }, "/app")]
    [InlineData(new[] { Role.Parent, Role.BillingAdmin }, "/app")]
    [InlineData(new Role[0], "/app")]
    public void AParentsHomeIsTheirChildren_AnyoneElsesIsToday(Role[] roles, string expected)
    {
        var user = WithRoles(roles);

        Assert.Equal(expected, AppAreas.HomeFor(user));
        // Whoever starts at Today has a menu to go on from.
        Assert.Equal(expected == "/app", MenuLabels(user).Contains("Today"));
    }

    [Fact]
    public void SupportStaffWhoAreParents_KeepTheMenu_WhichLeadsToTheirConsole()
    {
        var user = WithRoles(Role.Parent);
        user.Identities.First().AddClaim(new Claim(SupportClaims.Staff, "true"));

        Assert.Equal("/app", AppAreas.HomeFor(user));
        Assert.Equal(["Today", "My children"], MenuLabels(user));
    }

    [Theory]
    [InlineData(new[] { Role.Parent }, "/app/family")]
    [InlineData(new[] { Role.Director }, "/app")]
    [InlineData(new[] { Role.Parent, Role.Educator }, "/app")]
    [InlineData(new Role[0], "/app")]
    public void TheHomeScreenApp_OpensAParentsChildren_AndStaffsToday(Role[] roles, string expected)
    {
        // Milestone 1.5, task 4.
        Assert.Equal(expected, Alaga.Web.Family.FamilyAppEndpoints.StartFor(WithRoles(roles)));
    }

    [Fact]
    public void NoRole_SeesOnlyToday()
    {
        Assert.Equal(["Today"], MenuLabels(WithRoles()));
    }

    [Fact]
    public void BillingAdmin_MayNotOpenChildRecords()
    {
        var billing = WithRoles(Role.BillingAdmin);

        Assert.False(AppAreas.Children.Allows(billing));
        Assert.True(AppAreas.Billing.Allows(billing));
    }

    [Fact]
    public void ParentWhoIsAlsoAnEducator_SeesTheStaffLabel()
    {
        Assert.Equal("Children", AppAreas.Children.LabelFor(WithRoles(Role.Parent, Role.Educator)));
    }

    [Fact]
    public void EveryArea_HasAPageAtItsPath_GuardedByItsPolicy()
    {
        var pages = PagesUnderApp().ToList();

        foreach (var area in AppAreas.All.Where(a => a != AppAreas.Home))
        {
            var page = Assert.Single(pages, p => p.Routes.Contains(area.Path));
            Assert.Equal(area.Policy, page.Policy);
        }
    }

    [Fact]
    public void EveryPageUnderApp_NeedsASignIn()
    {
        var unguarded = PagesUnderApp().Where(p => !p.HasAuthorize).Select(p => p.Type.Name).ToList();

        Assert.Empty(unguarded);
    }

    private sealed record Page(Type Type, string[] Routes, bool HasAuthorize, string? Policy);

    private static IEnumerable<Page> PagesUnderApp() =>
        typeof(AppAreas).Assembly.GetTypes()
            .Select(t => new
            {
                Type = t,
                Routes = t.GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ToArray(),
                Authorize = t.GetCustomAttribute<AuthorizeAttribute>(),
            })
            .Where(t => t.Routes.Any(r => r == "/app" || r.StartsWith("/app/", StringComparison.Ordinal)))
            .Select(t => new Page(t.Type, t.Routes, t.Authorize is not null, t.Authorize?.Policy));
}
