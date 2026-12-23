using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 4, in a real browser: a parent turns notifications on, the site sends them,
/// encrypted, and the browser shows them and opens what they are about. The way between, Google's push
/// service, can't be part of a test: the browser is given an address on the site itself
/// (/dev/push, DevelopmentPushService), and the test hands it what came there, as the push service would.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyNotificationScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    /// <summary>
    /// A browser that gets its address from the test. It keeps what it has over page loads, as a browser
    /// does, and each new one has an address of its own.
    /// </summary>
    private const string Subscriptions =
        """
        (() => {
            const [address, publicKey, secret] = ADDRESS;
            const kept = () => JSON.parse(localStorage.getItem("test-push") ?? "{}");
            const keep = now => localStorage.setItem("test-push", JSON.stringify({ ...kept(), ...now }));
            const current = () => {
                const { madeFor, count } = kept();
                return madeFor ? {
                    options: { applicationServerKey: Uint8Array.from(madeFor).buffer },
                    toJSON: () => ({ endpoint: `${address}-${count}`, keys: { p256dh: publicKey, auth: secret } }),
                    unsubscribe: async () => { keep({ madeFor: null }); return true; },
                } : null;
            };
            PushManager.prototype.getSubscription = async () => current();
            PushManager.prototype.subscribe = async ({ userVisibleOnly, applicationServerKey }) => {
                if (!userVisibleOnly || applicationServerKey.length !== 65 || Notification.permission !== "granted") {
                    throw new DOMException("Not as a browser wants it", "NotAllowedError");
                }
                keep({ madeFor: [...applicationServerKey], count: (kept().count ?? 0) + 1 });
                return current();
            };
        })();
        """;

    private IPlaywright playwright = null!;
    private IBrowser browser = null!;
    private readonly List<(IBrowserContext Context, string Folder)> profiles = [];

    public async Task InitializeAsync()
    {
        Assert.Equal(0, Microsoft.Playwright.Program.Main(["install", "chromium"]));
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        foreach (var (context, folder) in profiles)
        {
            await context.CloseAsync();
            Directory.Delete(folder, recursive: true);
        }
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task AParentTurnsThemOn_SeesWhatIsNew_OpensIt_AndGetsNoneOnceSignedOut()
    {
        var place = await SavedPlaceAsync("PushAll", Languages.English);
        var name = $"{place.Child:N}";
        using var keys = new TestBrowser(WebUrl($"/dev/push/{name}"));
        var phone = await PhoneAsync(keys);
        await SignInAsync(phone, place.ParentEmail);

        // From My children, where it is offered, to the button.
        await phone.GotoAsync(WebUrl("/app/family"));
        await phone.GetByTestId("family-notifications-link").ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/app/family/email"));
        await Assertions.Expect(phone.GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(4);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Turn on notifications here" }).ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/app/family/email?on=sent"));
        await Assertions.Expect(phone.GetByTestId("notifications-status")).ToContainTextAsync("Notifications are on here. The first one is on its way.");
        await Assertions.Expect(phone.GetByTestId("notifications-on")).ToBeHiddenAsync();
        await Assertions.Expect(phone.GetByTestId("notification-device")).ToHaveTextAsync(new Regex(@"^\s*Chrome on Linux \(this one\)\s+on since \w+ \d+, \d{4}\s+Turn off\s*$"));
        await FitsAsync(phone);

        // The first one, sealed on the way, shows on the phone.
        var first = Assert.Single(await ReceivedAsync($"{name}-1", 1));
        Assert.Equal(("aes128gcm", "300", "high"), (first.ContentEncoding, first.Ttl, first.Urgency));
        Assert.EndsWith($", k={await phone.Locator("family-notifications").GetAttributeAsync("data-key")}", first.Authorization, StringComparison.Ordinal);
        await DeliverAsync(phone, keys.Read(first.Body).GetRawText());
        Assert.Equal([("Notifications are on", "This is how Alaga tells you that there is something new from your child's centre.")], await ShownAsync(phone));

        // The director writes: it says who and about whom, not what, and opens the messages.
        var office = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
        await SignInAsync(office, place.DirectorEmail);
        await ReplyAsync(office, place.Child, "Iris had a great nap.");
        var second = (await ReceivedAsync($"{name}-1", 2))[1];
        Assert.Equal("259200", second.Ttl);
        await DeliverAsync(phone, keys.Read(second.Body).GetRawText());
        Assert.Contains((place.Organisation.CentreName, "New message about Iris"), await ShownAsync(phone));
        Assert.Equal(WebUrl($"/app/family/{place.Child}/messages"), await TapAsync(phone, "New message about Iris"));
        Assert.DoesNotContain((place.Organisation.CentreName, "New message about Iris"), await ShownAsync(phone));

        // Without replies: the next one makes no sound, and an announcement still does. The emails stay as they were.
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-notifications-link")).ToHaveCountAsync(0);
        await phone.GetByTestId("family-email-settings-link").ClickAsync();
        await Assertions.Expect(phone.GetByTestId("notifications-are-on")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("notifications-on")).ToBeHiddenAsync();
        await phone.GetByRole(AriaRole.Checkbox, new() { Name = "Replies from the centre to my messages Notification", Exact = true }).UncheckAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = "Save the settings" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("email-settings-status")).ToHaveTextAsync("Your settings are saved.");
        await Assertions.Expect(phone.GetByRole(AriaRole.Checkbox, new() { Name = "Replies from the centre to my messages Email", Exact = true })).ToBeCheckedAsync();
        await ReplyAsync(office, place.Child, "And a great lunch.");
        await AnnounceAsync(office, "Closed on Monday");
        var third = (await ReceivedAsync($"{name}-1", 3))[2];
        Assert.Equal("Closed on Monday", keys.Read(third.Body).GetProperty("notification").GetProperty("body").GetString());

        // Signed out, this phone hears nothing more, and says so when they are back. On a phone "Sign out" is behind their initials.
        await phone.GetByRole(AriaRole.Button, new() { Name = "Test PushAll-parent" }).ClickAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await phone.WaitForURLAsync(new Regex("/signin"));
        await SignInAsync(phone, place.ParentEmail);
        await phone.GotoAsync(WebUrl("/app/family"));
        await phone.GetByTestId("family-notifications-link").ClickAsync();
        await Assertions.Expect(phone.GetByTestId("notifications-on")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("notification-device")).ToHaveCountAsync(0);
        await AnnounceAsync(office, "Open on Tuesday");
        await Task.Delay(2000);
        Assert.Equal(3, (await ReceivedAsync($"{name}-1", 3)).Count);
    }

    [Fact]
    public async Task AnAddressThatIsGone_IsMadeAnew_AndAnotherDeviceTurnsItOff_InFrench()
    {
        var place = await SavedPlaceAsync("PushGone", Languages.French);
        var name = $"{place.Child:N}";
        using var keys = new TestBrowser(WebUrl($"/dev/push/{name}"));
        var phone = await PhoneAsync(keys);
        await SignInAsync(phone, place.ParentEmail);
        await phone.GotoAsync(WebUrl("/app/family/email"));

        // The push service says at once that this address is gone: the next press asks the browser for another.
        using (var http = new HttpClient())
        {
            (await http.DeleteAsync(WebUrl($"/dev/push/{name}-1"))).EnsureSuccessStatusCode();
        }
        var turnOn = phone.GetByRole(AriaRole.Button, new() { Name = "Activer les notifications ici" });
        await turnOn.ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/app/family/email?on=again"));
        await Assertions.Expect(phone.GetByTestId("notifications-problem")).ToContainTextAsync("Appuyez encore une fois sur le bouton");
        await Assertions.Expect(phone.GetByTestId("notification-device")).ToHaveCountAsync(0);
        await turnOn.ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/app/family/email?on=sent"));
        await Assertions.Expect(phone.GetByTestId("notification-device")).ToContainTextAsync("Chrome sur Linux (celui-ci)");
        await FitsAsync(phone);
        var first = keys.Read(Assert.Single(await ReceivedAsync($"{name}-2", 1)).Body);
        Assert.Equal(("Les notifications sont activées", "fr"),
            (first.GetProperty("notification").GetProperty("title").GetString(), first.GetProperty("notification").GetProperty("lang").GetString()));

        // On the computer: the phone is in the list, with a button of its own.
        var computer = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
        await SignInAsync(computer, place.ParentEmail);
        await computer.GotoAsync(WebUrl("/app/family/email"));
        await Assertions.Expect(computer.GetByTestId("notification-device")).Not.ToContainTextAsync("(celui-ci)");
        await computer.GetByRole(AriaRole.Button, new() { Name = "Désactiver les notifications : Chrome sur Linux" }).ClickAsync();
        await computer.WaitForURLAsync(WebUrl("/app/family/email?on=off"));
        await Assertions.Expect(computer.GetByTestId("notifications-status")).ToHaveTextAsync("Les notifications y sont maintenant désactivées.");
        await Assertions.Expect(computer.GetByTestId("notification-device")).ToHaveCountAsync(0);
        await phone.GotoAsync(WebUrl("/app/family/email"));
        await Assertions.Expect(turnOn).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("Object.defineProperty(Notification, 'permission', { get: () => 'denied' });", "notifications-blocked", "Notifications from Alaga are blocked here.")]
    [InlineData("delete window.PushManager; navigator.standalone = false;", "notifications-home-screen", "Alaga has to be on your Home Screen for this.")]
    [InlineData("delete window.PushManager;", "notifications-unsupported", "This browser can't show notifications from a website.")]
    public async Task ABrowserThatCant_SaysWhy_AndWhatHelps(string browserIs, string shown, string says)
    {
        var place = await SavedPlaceAsync("PushCant", Languages.English);
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
        await context.AddInitScriptAsync(browserIs);
        var page = await context.NewPageAsync();
        await SignInAsync(page, place.ParentEmail);
        await page.GotoAsync(WebUrl("/app/family/email"));
        await Assertions.Expect(page.GetByTestId(shown)).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId(shown)).ToContainTextAsync(says);
        await Assertions.Expect(page.GetByTestId("notifications-on")).ToBeHiddenAsync();
        await FitsAsync(page);
        // The emails are there for them all the same.
        await Assertions.Expect(page.GetByRole(AriaRole.Checkbox, new() { Name = "Daily reports Email", Exact = true })).ToBeCheckedAsync();
    }

    [Theory]
    [InlineData("Notification.requestPermission = async () => 'default';", "Your browser asks whether Alaga may show notifications. Choose \"Allow\".")]
    [InlineData("PushManager.prototype.subscribe = async () => { throw new DOMException('No service', 'AbortError'); };", "Your browser couldn't turn notifications on.")]
    public async Task AQuestionLeftOpen_OrAServiceOutOfReach_IsSaid_AndTheButtonStays(string browserIs, string says)
    {
        var place = await SavedPlaceAsync("PushLater", Languages.English);
        using var keys = new TestBrowser(WebUrl($"/dev/push/{place.Child:N}"));
        var phone = await PhoneAsync(keys, browserIs);
        await SignInAsync(phone, place.ParentEmail);
        await phone.GotoAsync(WebUrl("/app/family/email"));
        await phone.GetByTestId("notifications-on").ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Alert).Filter(new() { Visible = true })).ToContainTextAsync(says);
        await Assertions.Expect(phone.GetByTestId("notifications-on")).ToBeEnabledAsync();
        await Assertions.Expect(phone).ToHaveURLAsync(WebUrl("/app/family/email"));
    }

    private sealed record Place(TestOrganisation Organisation, Guid Child, string ParentEmail, string DirectorEmail);

    /// <summary>A centre with Iris, whose mother reads this language.</summary>
    private async Task<Place> SavedPlaceAsync(string name, string language)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-director", Role.Director, organisation.Id, organisation.CentreId);
        var made = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var parent = await db.Users.SingleAsync(u => u.Email == parentEmail);
        parent.Language = language;
        var iris = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FirstName = "Iris", LastName = "Novak",
            DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        };
        var petra = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", Email = parentEmail, UserId = parent.Id, CreatedAtUtc = made };
        db.AddRange(iris, petra, new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = iris.Id, ContactId = petra.Id, Relationship = "Mother",
            IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = made,
        });
        await db.SaveChangesAsync();
        return new Place(organisation, iris.Id, parentEmail, directorEmail);
    }

    /// <summary>
    /// A parent's phone, as far as the page can tell, whose owner allows notifications. Chrome shows none in
    /// a private window, which every other test's browser is, nor in its smaller build for tests: so this is
    /// the whole browser, with a profile of its own.
    /// </summary>
    private async Task<IPage> PhoneAsync(TestBrowser keys, string? also = null)
    {
        var folder = Directory.CreateTempSubdirectory("alaga-phone-").FullName;
        var context = await playwright.Chromium.LaunchPersistentContextAsync(folder, new()
        {
            Channel = "chromium", IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 },
            // Without the second one, a service worker isn't taken from a site whose certificate is made for development.
            Args = ["--no-proxy-server", "--ignore-certificate-errors"],
        });
        profiles.Add((context, folder));
        await context.GrantPermissionsAsync(["notifications"], new() { Origin = Origin });
        await context.AddInitScriptAsync(Subscriptions.Replace("ADDRESS", JsonSerializer.Serialize(new[] { keys.Address, keys.PublicKey, keys.Secret }), StringComparison.Ordinal));
        if (also is not null)
        {
            await context.AddInitScriptAsync(also);
        }
        return context.Pages[0];
    }

    private async Task SignInAsync(IPage page, string email)
    {
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
    }

    private async Task ReplyAsync(IPage office, Guid child, string text)
    {
        await office.GotoAsync(WebUrl($"/app/children/{child}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByLabel("Reply to Iris's family").FillAsync(text);
        await office.GetByRole(AriaRole.Button, new() { Name = "Send the reply" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("office-message").Last).ToContainTextAsync(text);
    }

    private async Task AnnounceAsync(IPage office, string title)
    {
        await office.GotoAsync(WebUrl("/app/announcements"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByLabel("Title", new() { Exact = true }).FillAsync(title);
        await office.GetByLabel("Announcement", new() { Exact = true }).FillAsync("Have a good weekend.");
        await office.GetByRole(AriaRole.Button, new() { Name = "Send the announcement now" }).ClickAsync();
        await Assertions.Expect(office.GetByText(title).First).ToBeVisibleAsync();
    }

    private sealed record Received(string? Authorization, string? Ttl, string? Urgency, string? ContentEncoding, byte[] Body);

    /// <summary>What the site sent to an address, oldest first, once there are this many.</summary>
    private async Task<List<Received>> ReceivedAsync(string name, int count)
    {
        using var http = new HttpClient();
        for (var i = 0; ; i++)
        {
            var received = await http.GetFromJsonAsync<List<Received>>(WebUrl($"/dev/push/{name}")) ?? [];
            if (received.Count >= count || i == 60)
            {
                Assert.True(received.Count >= count, $"{received.Count} of {count} notifications came.");
                return received;
            }
            await Task.Delay(250);
        }
    }

    /// <summary>Hands the browser a notification, as its push service does, and waits until it shows.</summary>
    private static async Task DeliverAsync(IPage page, string text)
    {
        var browserItself = await page.Context.NewCDPSessionAsync(page);
        var registration = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        browserItself.Event("ServiceWorker.workerRegistrationUpdated").OnEvent += (_, said) =>
        {
            foreach (var one in said!.Value.GetProperty("registrations").EnumerateArray().Where(r => !r.GetProperty("isDeleted").GetBoolean()))
            {
                registration.TrySetResult(one.GetProperty("registrationId").GetString()!);
            }
        };
        await browserItself.SendAsync("ServiceWorker.enable");
        await browserItself.SendAsync("ServiceWorker.deliverPushMessage", new()
        {
            ["origin"] = await page.EvaluateAsync<string>("() => location.origin"),
            ["registrationId"] = await registration.Task.WaitAsync(TimeSpan.FromSeconds(10)),
            ["data"] = text,
        });
        // Asked again from here: WaitForFunctionAsync doesn't wait for an async function's answer, but takes its promise for a yes.
        var tag = JsonSerializer.Deserialize<JsonElement>(text).GetProperty("notification").GetProperty("tag").GetString();
        for (var i = 0; !await page.EvaluateAsync<bool>(
            "async tag => (await (await navigator.serviceWorker.getRegistration('/app/family')).getNotifications()).some(n => n.tag === tag)", tag); i++)
        {
            Assert.True(i < 100, $"The browser didn't show \"{tag}\".");
            await Task.Delay(100);
        }
        await browserItself.DetachAsync();
    }

    /// <summary>The notifications that stand on the phone.</summary>
    private static async Task<List<(string Title, string Text)>> ShownAsync(IPage page)
    {
        var shown = await page.EvaluateAsync<JsonElement>(
            "async () => (await (await navigator.serviceWorker.getRegistration('/app/family')).getNotifications()).map(n => ({ title: n.title, body: n.body }))");
        return [.. shown.EnumerateArray().Select(n => (n.GetProperty("title").GetString()!, n.GetProperty("body").GetString()!))];
    }

    /// <summary>
    /// Taps a notification, and returns the page it opens. The browser opens one only for a person's own tap,
    /// so the worker that answers it is asked for the address instead.
    /// </summary>
    private static async Task<string> TapAsync(IPage page, string text)
    {
        var browserItself = await page.Context.Browser!.NewBrowserCDPSessionAsync();
        var targets = (await browserItself.SendAsync("Target.getTargets"))!.Value.GetProperty("targetInfos").EnumerateArray();
        var worker = Assert.Single(targets, t => t.GetProperty("type").GetString() == "service_worker").GetProperty("targetId").GetString()!;
        var session = (await browserItself.SendAsync("Target.attachToTarget", new() { ["targetId"] = worker, ["flatten"] = false }))!.Value.GetProperty("sessionId").GetString()!;
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        browserItself.Event("Target.receivedMessageFromTarget").OnEvent += (_, said) =>
        {
            var message = JsonSerializer.Deserialize<JsonElement>(said!.Value.GetProperty("message").GetString()!);
            if (message.TryGetProperty("id", out var id) && id.GetInt32() == 1)
            {
                answer.TrySetResult(message.GetProperty("result").GetProperty("result").GetProperty("value").GetString()!);
            }
        };
        var tap =
            $$"""
            (async () => {
                const tapped = (await self.registration.getNotifications()).find(n => n.body === {{JsonSerializer.Serialize(text)}});
                return await new Promise(opened => {
                    self.clients.openWindow = async address => opened(address);
                    self.dispatchEvent(new NotificationEvent("notificationclick", { notification: tapped }));
                });
            })()
            """;
        await browserItself.SendAsync("Target.sendMessageToTarget", new()
        {
            ["sessionId"] = session,
            ["message"] = JsonSerializer.Serialize(new { id = 1, method = "Runtime.evaluate", @params = new { expression = tap, awaitPromise = true, returnByValue = true } }),
        });
        return await answer.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task FitsAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"), "The page is wider than the screen.");

    private string Origin => fixture.App.GetEndpoint("web", "https").GetLeftPart(UriPartial.Authority);

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
