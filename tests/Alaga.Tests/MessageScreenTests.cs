using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 1, in a real browser with the demo data. The demo parent writes to the
/// centre about Maya; the tablet, open in Busy Bees, shows the new message without a reload;
/// opening it marks it read; the reply shows on the parent's page and is in the development
/// outbox as an email to the parent; the office child page and the audit log show the
/// conversation. The demo clock isn't moved: messages are stamped with the real time.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MessageScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string DirectorEmail = "director@demo.alaga.test";

    private const string ParentEmail = "parent@demo.alaga.test";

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

    [Fact]
    public async Task AParentWrites_TheTabletSeesItAtOnce_AndTheReplyReachesTheParent()
    {
        var tablet = await RegisteredTabletAsync();
        await UnlockAsync(tablet, "Liam Fraser", "1357");
        await Tab(tablet, "Busy Bees").ClickAsync();
        // Opened and closed first: that reads what another test may have left unread.
        var messagesForMaya = tablet.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Messages for Maya Santos") });
        await messagesForMaya.ClickAsync();
        await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Messages for Maya Santos", Exact = true })).ToBeVisibleAsync();
        await messagesForMaya.ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("messages")).ToHaveCountAsync(0);

        // The parent finds Messages on Maya's page; an empty message is refused; then one is sent.
        var parent = await SignedInAsync(ParentEmail);
        await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
        await parent.GetByTestId("family-messages-link").ClickAsync();
        await parent.WaitForURLAsync(url => url.EndsWith($"/app/family/{DemoData.Maya.Id}/messages"));
        await Assertions.Expect(parent.GetByRole(AriaRole.Heading, new() { Name = "Messages about Maya Santos" })).ToBeVisibleAsync();
        await parent.GetByRole(AriaRole.Button, new() { Name = "Send", Exact = true }).ClickAsync();
        await Assertions.Expect(parent.GetByTestId("family-message-problem")).ToHaveTextAsync("Write a message first.");
        await parent.GetByLabel(new Regex("^Write to ")).FillAsync("Maya slept badly last night; she may be tired.");
        await parent.GetByRole(AriaRole.Button, new() { Name = "Send", Exact = true }).ClickAsync();
        var mine = parent.GetByTestId("family-message").Last;
        await Assertions.Expect(mine).ToContainTextAsync("You");
        await Assertions.Expect(mine).ToContainTextAsync("Maya slept badly last night; she may be tired.");
        await Assertions.Expect(parent.GetByTestId("family-message-problem")).ToHaveCountAsync(0);

        // The tablet, still open, counts it without a reload.
        var button = tablet.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Messages for Maya Santos \\(\\d+ new\\)$") });
        await Assertions.Expect(button).ToBeVisibleAsync();
        await button.ClickAsync();
        var panel = tablet.GetByTestId("messages");
        await Assertions.Expect(panel.GetByTestId("message").Last).ToContainTextAsync("Demo Parent (family)");
        await Assertions.Expect(panel.GetByTestId("message-text").Last).ToHaveTextAsync("Maya slept badly last night; she may be tired.");
        // Opening it marks it read: the count goes.
        await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Messages for Maya Santos", Exact = true })).ToBeVisibleAsync();

        await panel.GetByLabel("Reply to Maya Santos's family").FillAsync("Thanks for letting us know. We'll give her a quiet afternoon.");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Send the reply" }).ClickAsync();
        await Assertions.Expect(panel.GetByTestId("message-text").Last).ToHaveTextAsync("Thanks for letting us know. We'll give her a quiet afternoon.");
        await Assertions.Expect(panel.GetByTestId("message").Last).ToContainTextAsync("Liam Fraser");
        await Assertions.Expect(panel.GetByTestId("message-problem")).ToHaveCountAsync(0);

        // The parent sees the reply, and has it by email.
        await parent.ReloadAsync();
        var reply = parent.GetByTestId("family-message").Last;
        await Assertions.Expect(reply).ToContainTextAsync("Liam Fraser, ");
        await Assertions.Expect(reply).ToContainTextAsync("Thanks for letting us know. We'll give her a quiet afternoon.");
        var email = Assert.Single(await OutboxAsync(), m => m.To == ParentEmail && m.Body.Contains("We'll give her a quiet afternoon.", StringComparison.Ordinal));
        Assert.StartsWith("New message from ", email.Subject);
        Assert.EndsWith(" about Maya", email.Subject);
        Assert.StartsWith("Liam Fraser at ", email.Body);

        // The office child page shows the conversation, and the audit log lists both messages.
        var office = await SignedInAsync(DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/children/{DemoData.Maya.Id}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var messages = office.GetByTestId("office-messages");
        await Assertions.Expect(messages.GetByTestId("office-message").Last).ToContainTextAsync("We'll give her a quiet afternoon.");
        await messages.GetByRole(AriaRole.Button, new() { Name = "Send the reply" }).ClickAsync();
        await Assertions.Expect(messages.GetByTestId("office-message-problem")).ToHaveTextAsync("Write a message first.");
        await messages.GetByLabel("Reply to Maya's family").FillAsync("Her spare clothes are in her cubby.");
        await messages.GetByRole(AriaRole.Button, new() { Name = "Send the reply" }).ClickAsync();
        await Assertions.Expect(messages.GetByTestId("office-message").Last).ToContainTextAsync("Her spare clothes are in her cubby.");
        await Assertions.Expect(messages.GetByTestId("office-message").Last).ToContainTextAsync("Demo Director");
        await Assertions.Expect(messages.GetByTestId("office-message-problem")).ToHaveCountAsync(0);
        await Assertions.Expect(messages.GetByLabel("Reply to Maya's family")).ToHaveValueAsync("");
        await office.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(office.GetByText("Message from the family: Maya Santos").First).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByText("Message to the family: Maya Santos").First).ToBeVisibleAsync();
    }

    private async Task<List<OutboxMessage>> OutboxAsync()
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        return await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<IPage> SignedInAsync(string email)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    /// <summary>The director registers a new browser as a tablet at the demo centre; it shows the lock screen.</summary>
    private async Task<IPage> RegisteredTabletAsync()
    {
        var page = await SignedInAsync(DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Tablet name").FillAsync("Messages tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
        return page;
    }

    private static async Task UnlockAsync(IPage tablet, string staffName, string pin)
    {
        await tablet.GetByLabel(staffName).CheckAsync();
        await tablet.GetByLabel("Your PIN").FillAsync(pin);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await tablet.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("tablet-unlocked-as")).ToHaveTextAsync(staffName);
    }

    private static ILocator Tab(IPage page, string room) => page.GetByTestId("room-tab").Filter(new() { HasText = room });

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
