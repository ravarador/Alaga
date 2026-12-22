using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 9 (audit M9): a person with roles in two organisations switches between
/// them. Each organisation shows only its own data and the menu for the role held there, the
/// choice is remembered on the device, and a choice outside the person's roles is refused.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OrganisationSwitcherTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        Assert.Equal(0, exitCode);
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    /// <summary>An educator at Sunrise who is also the owner of Maple Grove.</summary>
    private async Task<string> TwoOrganisationAccountAsync(string name)
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, name);
        await TestAccounts.AddRoleAsync(fixture, email, Role.Owner, DemoData.SecondOrganisationId, centreId: null);
        return email;
    }

    [Fact]
    public async Task PersonInTwoOrganisations_SwitchesBetweenThem()
    {
        var email = await TwoOrganisationAccountAsync("switch");
        var page = await NewPageAsync();

        // First by name: Maple Grove, where this person is the owner.
        await SignInAsync(page, email);
        await ExpectOrganisationAsync(page, DemoData.SecondOrganisationName, DemoData.SecondCentreName);
        await Assertions.Expect(page.GetByTestId("organisation-choice").Locator("option"))
            .ToHaveTextAsync([DemoData.SecondOrganisationName, DemoData.OrganisationName]);
        await Assertions.Expect(page.GetByTestId("menu")).ToContainTextAsync("Organisation");

        await SwitchToAsync(page, DemoData.OrganisationName);

        // Sunrise, where the same person is an educator: its centre only, and an educator's menu.
        await ExpectOrganisationAsync(page, DemoData.OrganisationName, DemoData.CentreName);
        await Assertions.Expect(page.GetByTestId("menu").GetByRole(AriaRole.Link))
            .ToHaveTextAsync(["Today", "Rooms", "Children", "Observations", "Planner"]);
        await Assertions.Expect(page.GetByTestId("centres")).Not.ToContainTextAsync(DemoData.SecondCentreName);

        // A Maple Grove-only page is now out of reach.
        await page.GotoAsync(WebUrl("/app/organisation"));
        await page.WaitForURLAsync(url => url.Contains("/app/not-allowed"));
    }

    [Fact]
    public async Task TheChoice_IsRememberedAtTheNextSignIn()
    {
        var email = await TwoOrganisationAccountAsync("switch-remember");
        var page = await NewPageAsync();
        await SignInAsync(page, email);
        await SwitchToAsync(page, DemoData.OrganisationName);
        await ExpectOrganisationAsync(page, DemoData.OrganisationName, DemoData.CentreName);

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/signin"));
        await SignInAsync(page, email);

        await ExpectOrganisationAsync(page, DemoData.OrganisationName, DemoData.CentreName);
    }

    [Fact]
    public async Task ChosenOrganisationWithoutARoleAnyMore_FallsBackAtTheNextSignIn()
    {
        var email = await TwoOrganisationAccountAsync("switch-removed");
        var page = await NewPageAsync();
        await SignInAsync(page, email);
        // Maple Grove is first; choose it explicitly so the device remembers it.
        await SwitchToAsync(page, DemoData.SecondOrganisationName);
        await TestAccounts.RemoveRolesAsync(fixture, email, DemoData.SecondOrganisationId);

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/signin"));
        await SignInAsync(page, email);

        await ExpectOrganisationAsync(page, DemoData.OrganisationName, DemoData.CentreName);
        await Assertions.Expect(page.GetByTestId("organisation-switcher")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task SwitchingToAnOrganisationWithoutARole_IsNotAllowed()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "switch-stranger");
        var page = await NewPageAsync();
        await SignInAsync(page, email);
        await ExpectOrganisationAsync(page, DemoData.OrganisationName, DemoData.CentreName);

        // Post the switch form by hand, with a valid antiforgery token but Maple Grove's id.
        var token = await page.EvaluateAsync<string>(
            "() => document.querySelector('form.signout input[name=__RequestVerificationToken]').value");
        var response = await page.APIRequest.PostAsync(WebUrl("/app/organisation/switch"), new()
        {
            Form = page.APIRequest.CreateFormData()
                .Set("__RequestVerificationToken", token)
                .Set("organisationId", DemoData.SecondOrganisationId.ToString()),
            MaxRedirects = 0,
        });

        Assert.Equal(302, response.Status);
        Assert.Contains("/app/not-allowed", response.Headers["location"]);
        await page.GotoAsync(WebUrl("/app"));
        await ExpectOrganisationAsync(page, DemoData.OrganisationName, DemoData.CentreName);
    }

    [Fact]
    public async Task PersonInOneOrganisation_SeesItsNameAndNoSwitcher()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "switch-one");
        var page = await NewPageAsync();

        await SignInAsync(page, email);

        await Assertions.Expect(page.GetByTestId("organisation-name")).ToHaveTextAsync(DemoData.OrganisationName);
        await Assertions.Expect(page.GetByTestId("organisation-switcher")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Switching_NeedsSignIn()
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = fixture.App.GetEndpoint("web", "https"),
        };

        using var response = await http.PostAsync("/app/organisation/switch",
            new FormUrlEncodedContent([new("organisationId", DemoData.OrganisationId.ToString())]));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.StatusCode == HttpStatusCode.Redirect
            && response.Headers.Location?.AbsolutePath == "/app", "A signed-out post must not switch anything.");
    }

    private static async Task SwitchToAsync(IPage page, string organisationName)
    {
        await page.GetByLabel("Organisation").SelectOptionAsync(new SelectOptionValue { Label = organisationName });
        // The page is already at /app, so wait for the new page the switch redirects to.
        await page.RunAndWaitForResponseAsync(
            () => page.GetByRole(AriaRole.Button, new() { Name = "Switch" }).ClickAsync(),
            response => response.Request.Method == "GET" && response.Url == page.Url);
        await WaitUntilInteractiveAsync(page);
    }

    private static async Task ExpectOrganisationAsync(IPage page, string organisationName, string centreName)
    {
        var switcher = page.GetByTestId("organisation-choice");
        if (await switcher.CountAsync() > 0)
        {
            // The server marks the current organisation; :checked would also match a pick not yet sent.
            await Assertions.Expect(switcher.Locator("option[selected]")).ToHaveTextAsync(organisationName);
        }
        else
        {
            await Assertions.Expect(page.GetByTestId("organisation-name")).ToHaveTextAsync(organisationName);
        }
        await Assertions.Expect(page.GetByTestId("centre-name")).ToHaveTextAsync(centreName);
    }

    private async Task SignInAsync(IPage page, string email)
    {
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        await WaitUntilInteractiveAsync(page);
    }

    /// <summary>
    /// The app home first arrives prerendered, then Blazor renders it again once its circuit
    /// starts, which puts the select back to the current organisation. Pick only after that.
    /// </summary>
    private static Task WaitUntilInteractiveAsync(IPage page) =>
        Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

    private async Task<IPage> NewPageAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
