using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Medications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Two quick actions on one page, in a real browser. The browser hears a moment later that a page is busy,
/// so a second choice or click can arrive while the first is still being worked on. The page must then show
/// the last choice, do what a button does once, and never save one centre's text under another. A family's
/// plain form is posted once, too (wwwroot/js/send-once.js), and a link pressed before a page is live opens
/// its page.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class QuickActionsScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    // Two events in one tick reach the server together, as two quick choices on a slow connection do.
    private const string ChooseAll =
        "(list, values) => { for (const value of values) { list.value = value; list.dispatchEvent(new Event('change', { bubbles: true })); } }";

    private const string ChooseAndPress =
        "([list, value, button]) => { list.value = value; list.dispatchEvent(new Event('change', { bubbles: true })); button.click(); }";

    // Minutes that change by themselves: those left to report a serious occurrence or since that was due (the Safety page),
    // and those of a nap nobody has checked (the Inspection page).
    private static readonly Regex Minutes = new(
        @".+(?= left to report to the ministry)|(?<=ministry overdue by )[^:]+|(?<=no check since [^(]+\()\d+(?= minutes)");

    // How a page's events go to the server, and what the server sends once an event's handler has run to its end.
    private static readonly byte[] Event = Encoding.ASCII.GetBytes("BeginInvokeDotNetFromJS");
    private static readonly byte[] Answer = Encoding.ASCII.GetBytes("JS.EndInvokeDotNet");

    private IPlaywright playwright = null!;
    private IBrowser browser = null!;
    private int events;
    private int unanswered;

    public async Task InitializeAsync()
    {
        Assert.Equal(0, Microsoft.Playwright.Program.Main(["install", "chromium"]));
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task TwoQuickChoices_ShowTheLastOne()
    {
        var page = await SignedInAsync("owner@demo.alaga.test");
        var wrong = new List<string>();
        foreach (var (path, list) in new[]
        {
            ("/app/enrollment", "#enrollment-centre"), ("/app/safety", "#safety-centre"), ("/app/inspection", "#inspection-centre"),
            ("/app/documents", "#documents-centre"), ("/app/menus", "#menu-centre"), ("/app/schedule", "#schedule-centre"),
            ("/app/reports", "#reports-centre"), ("/app/announcements", "#announcement-centre"),
            ("/app/observations", "#evidence-room"), ("/app/planner", "#planner-room"),
        })
        {
            await OpenAsync(page, path);
            await SettledTextAsync(page);
            var choices = page.Locator(list);
            var values = await choices.Locator("option").EvaluateAllAsync<string[]>("options => options.map(o => o.value)");
            var (first, last) = (values[0], values[^1]);
            Assert.NotEqual(first, last);
            for (var round = 1; round <= 5; round++)
            {
                await choices.EvaluateAsync(ChooseAll, new[] { first, last });
                var quick = Minutes.Replace(await SettledTextAsync(page), "some time");
                await choices.EvaluateAsync(ChooseAll, new[] { first });
                await SettledTextAsync(page);
                await choices.EvaluateAsync(ChooseAll, new[] { last });
                var alone = Minutes.Replace(await SettledTextAsync(page), "some time");
                if (quick != alone)
                {
                    var (shown, right) = (quick.Split('\n'), alone.Split('\n'));
                    wrong.Add($"{path}, round {round}: \"{string.Join("\n", shown.Except(right))}\" instead of \"{string.Join("\n", right.Except(shown))}\"");
                    break;
                }
            }
        }

        Assert.True(wrong.Count == 0, "Two quick choices didn't show what the last one alone shows on " + string.Join("\n\n", wrong));
        Assert.True(events >= 10 * 5 * 4, $"Only {events} events were seen going to the server. Has Blazor's name for them changed?");
    }

    [Fact]
    public async Task ASecondClick_DoesNothing_WhileTheFirstIsSaving()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Doubleclick");
        var page = await SignedInAsync(organisation.OwnerEmail);

        // A child, with clicks until the child's page is there: one child is added.
        await OpenAsync(page, "/app/children");
        await page.GetByLabel("First name").FillAsync("Ava");
        await page.GetByLabel("Last name").FillAsync("Quick");
        await page.GetByLabel("Date of birth").FillAsync(DateTime.Today.AddMonths(-20).ToString("yyyy-MM-dd"));
        await LeaveTheFieldAsync(page);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add child" }).EvaluateAsync(
            """
            button => new Promise(done => {
                button.click();
                button.click();
                const until = Date.now() + 5000;
                const again = setInterval(() => {
                    if (button.isConnected && Date.now() < until) { button.click(); return; }
                    clearInterval(again);
                    done();
                }, 5);
            })
            """);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync("Ava");

        // An invitation: the page used to stop working, as both went through one database context.
        var email = $"quick-educator-{Guid.NewGuid():N}@test.alaga.test";
        await OpenAsync(page, "/app/people");
        await page.GetByLabel("Name").FillAsync("Nina Quick");
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Role").SelectOptionAsync(new SelectOptionValue { Label = "Educator" });
        await LeaveTheFieldAsync(page);
        await ClickTwiceAsync(page.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }));
        await Assertions.Expect(page.GetByTestId("invite-result")).ToHaveTextAsync($"Invitation sent to {email}.");
        await Assertions.Expect(page.GetByTestId("people").Locator("tr", new() { HasText = email })).ToHaveCountAsync(1);

        // An announcement: families would have had the email twice.
        await OpenAsync(page, "/app/announcements");
        await page.GetByLabel("Title").FillAsync("Closed on Friday");
        await page.GetByLabel("Announcement", new() { Exact = true }).FillAsync("We're closed on Friday for the holiday.");
        await LeaveTheFieldAsync(page);
        await ClickTwiceAsync(page.GetByRole(AriaRole.Button, new() { Name = "Send the announcement now" }));
        await Assertions.Expect(page.GetByTestId("announcements-status")).ToHaveTextAsync("Sent, with 0 emails.");
        await SettledTextAsync(page);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Equal("Ava", (await db.Children.SingleAsync(c => c.OrganisationId == organisation.Id)).FirstName);
        Assert.Single(await db.RoleAssignments.Where(r => r.OrganisationId == organisation.Id && r.Role == Role.Educator).ToListAsync());
        Assert.Single(await db.Announcements.Where(a => a.OrganisationId == organisation.Id).ToListAsync());
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        Assert.Single(await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [], m => m.To == email);
    }

    [Fact]
    public async Task WhatThePageShows_IsNeverSavedUnderTheCentreChosenNext()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Quickcentre");
        var westId = Guid.NewGuid();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var main = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
            (main.WaitlistPolicy, main.ReportSendTime) = ("Brothers and sisters first.", new TimeOnly(16, 30));
            db.Centres.Add(new Centre { Id = westId, OrganisationId = organisation.Id, Name = "Quickcentre West", CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var page = await SignedInAsync(organisation.OwnerEmail);

        await OpenAsync(page, "/app/enrollment");
        await Assertions.Expect(page.Locator("#waitlist-policy")).ToHaveValueAsync("Brothers and sisters first.");
        await ChooseAndPressAsync(page, "#enrollment-centre", westId, "Save the policy");
        await Assertions.Expect(page.Locator("#waitlist-policy")).ToHaveValueAsync("");

        await OpenAsync(page, "/app/reports");
        await Assertions.Expect(page.Locator("#send-time")).ToHaveValueAsync("16:30");
        await ChooseAndPressAsync(page, "#reports-centre", westId, "Save the send time");
        await Assertions.Expect(page.Locator("#send-time")).ToHaveValueAsync("");

        await OpenAsync(page, "/app/menus");
        var lunch = page.GetByTestId("menu-table").Locator("input").First;
        await lunch.FillAsync("Lentil soup");
        await LeaveTheFieldAsync(page);
        await Assertions.Expect(page.GetByTestId("menu-unsaved")).ToBeVisibleAsync();
        await ChooseAndPressAsync(page, "#menu-centre", westId, "Save the menu");
        await Assertions.Expect(lunch).ToHaveValueAsync("");

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var west = await db.Centres.SingleAsync(c => c.Id == westId);
            Assert.Equal((null, null), (west.WaitlistPolicy, west.ReportSendTime));
            Assert.Empty(await db.MenuItems.Where(m => m.CentreId == westId).ToListAsync());
        }
    }

    [Fact]
    public async Task AFileToImport_IsOnlyEverForTheCentreInTheList()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Quickimport");
        var westId = Guid.NewGuid();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Centres.Add(new Centre { Id = westId, OrganisationId = organisation.Id, Name = "Quickimport West", CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/children/import");
        var (file, list, preview) = (page.GetByLabel("Choose the file"), page.Locator("#import-centre"), page.GetByTestId("import-summary"));
        var children = new FilePayload
        {
            Name = "children.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes("First name,Last name,Date of birth\r\nMaya,Santos,2025-02-04\r\n"),
        };
        await FileInputs.ChooseAsync(file, children);
        await Assertions.Expect(preview).ToHaveTextAsync("1 child ready to import into Quickimport Main.");

        // The other centre is chosen a little later each time, so also while the file is being checked.
        for (var wait = 0; wait <= 60; wait += 5)
        {
            await list.EvaluateAsync(ChooseAll, new[] { organisation.CentreId.ToString() });
            await Assertions.Expect(preview).ToHaveCountAsync(0);
            await FileInputs.ChooseAsync(file, children);
            await page.WaitForTimeoutAsync(wait);
            await list.EvaluateAsync(ChooseAll, new[] { westId.ToString() });
            var shown = await SettledTextAsync(page);
            Assert.DoesNotContain("ready to import into Quickimport Main", shown, StringComparison.Ordinal);
        }

        // Chosen for West, it is imported there.
        await FileInputs.ChooseAsync(file, children);
        await Assertions.Expect(preview).ToHaveTextAsync("1 child ready to import into Quickimport West.");
        await ClickTwiceAsync(page.GetByRole(AriaRole.Button, new() { Name = "Import 1 child" }));
        await Assertions.Expect(page.GetByTestId("import-result")).ToHaveTextAsync("Imported 1 child into Quickimport West, with 0 new guardians and contacts.");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            Assert.Equal(westId, (await db.Children.SingleAsync(c => c.OrganisationId == organisation.Id)).CentreId);
        }
    }

    [Fact]
    public async Task ASecondTap_OnAFamilyForm_SendsNothingMore()
    {
        var parent = await SignedInAsync("parent@demo.alaga.test");
        var (text, medication) = ($"Maya has new rain boots {Guid.NewGuid():N}.", $"Amoxicillin {Guid.NewGuid():N}"[..24]);

        await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}/messages"));
        await parent.Locator("#message-text").FillAsync(text);
        await TapTwiceAsync(parent, "Send");
        await Assertions.Expect(parent.GetByTestId("family-message").Last).ToContainTextAsync(text);

        await parent.GotoAsync(WebUrl(MedicationService.FamilyMedicationsPath(DemoData.Maya.Id)));
        var form = parent.GetByTestId("authorize-medication");
        await form.GetByLabel("Medication, as on the label").FillAsync(medication);
        await form.GetByLabel("How much each time").FillAsync("5 mL");
        await form.GetByLabel("Time", new() { Exact = true }).FillAsync("09:00");
        var today = await form.GetByLabel("First day").GetAttributeAsync("min") ?? "";
        await form.GetByLabel("First day").FillAsync(today);
        await form.GetByLabel("Last day").FillAsync(today);
        await form.GetByLabel("I authorize").CheckAsync();
        await form.GetByLabel("Type your full name to sign").FillAsync("Demo Parent");
        await TapTwiceAsync(parent, "Authorize");
        await Assertions.Expect(parent.GetByTestId("medication-authorized-now")).ToContainTextAsync("Thank you.");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Single(await db.Messages.Where(m => m.Text == text).ToListAsync());
        Assert.Single(await db.MedicationAuthorizations.Where(m => m.Medication == medication).ToListAsync());
    }

    /// <summary>
    /// A page says where it is when it asks the server to make it live. A link pressed before the answer is
    /// there used to change the address only: the page that was left came back under it.
    /// </summary>
    [Fact]
    public async Task ALinkPressedWhileThePageComesAlive_OpensItsPage()
    {
        var page = await SignedInAsync("owner@demo.alaga.test");
        using var answers = new HeldAnswers();
        await page.RouteWebSocketAsync(url => url.Contains("/_blazor?", StringComparison.Ordinal), answers.Hold);

        await page.GotoAsync(WebUrl("/app"));
        await answers.Asked.WaitAsync(TimeSpan.FromSeconds(30));
        await page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Attendance", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/attendance"));
        await Assertions.Expect(page.Locator("main[data-render-mode=static]").GetByTestId("children-in")).ToBeVisibleAsync();
        answers.Release();

        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]").GetByTestId("children-in")).ToBeVisibleAsync();
        await Assertions.Expect(page).ToHaveTitleAsync(new Regex("^Attendance "));
        Assert.Equal(WebUrl("/app/attendance"), page.Url);

        // The way back goes where it should, too.
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]").GetByTestId("centre-name").First).ToBeVisibleAsync();
        Assert.Equal(WebUrl("/app"), page.Url);
    }

    /// <summary>What the server sends from the moment a page asks to be made live, kept until it is released.</summary>
    private sealed class HeldAnswers : IDisposable
    {
        private static readonly byte[] Ask = Encoding.ASCII.GetBytes("StartCircuit");

        private readonly TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<Action> held = [];
        private bool holding;

        public Task Asked => asked.Task;

        public void Hold(IWebSocketRoute page)
        {
            var server = page.ConnectToServer();
            page.OnMessage(frame =>
            {
                if (Count(frame, Ask) > 0)
                {
                    lock (held)
                    {
                        holding = true;
                    }
                    asked.TrySetResult();
                }
                Pass(frame, server);
            });
            server.OnMessage(frame =>
            {
                lock (held)
                {
                    if (holding)
                    {
                        held.Add(() => Pass(frame, page));
                    }
                    else
                    {
                        Pass(frame, page);
                    }
                }
            });
        }

        public void Release()
        {
            lock (held)
            {
                holding = false;
                held.ForEach(pass => pass());
                held.Clear();
            }
        }

        public void Dispose() => Release();

        private static void Pass(IWebSocketFrame frame, IWebSocketRoute to)
        {
            if (frame.Binary is { } bytes)
            {
                to.Send(bytes);
            }
            else
            {
                to.Send(frame.Text!);
            }
        }
    }

    private sealed record OutboxMessage(string To, string Subject);

    /// <summary>
    /// A double tap while the server is slow to answer. What a form saves is also written to the audit log,
    /// which is held here until both taps have reached the server.
    /// </summary>
    private async Task TapTwiceAsync(IPage page, string button)
    {
        var target = page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true });
        await target.ScrollIntoViewIfNeededAsync();
        var box = (await target.BoundingBoxAsync())!;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        await using (await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("DECLARE @rows int = (SELECT COUNT(*) FROM AuditLog WITH (TABLOCKX, HOLDLOCK));");
            await page.Mouse.DblClickAsync(box.X + (box.Width / 2), box.Y + (box.Height / 2), new() { Delay = 75 });
            await Task.Delay(1000);
        }
    }

    /// <summary>
    /// The page's text once it has loaded and stopped changing. Most pages show what they had until what was
    /// chosen has loaded, so the text alone can't tell: the server must have finished every event, too.
    /// </summary>
    private async Task<string> SettledTextAsync(IPage page)
    {
        var (text, same) = ("", 0);
        for (var tries = 0; tries < 400 && same < 6; tries++)
        {
            await page.WaitForTimeoutAsync(50);
            var now = await page.Locator("main").InnerTextAsync();
            var isLoading = Volatile.Read(ref unanswered) > 0 || now.Contains("Loading…", StringComparison.Ordinal);
            same = now == text && !isLoading ? same + 1 : 0;
            text = now;
        }
        Assert.True(same == 6, $"{page.Url} was still loading after 20 seconds, with {unanswered} events not finished.");
        return text;
    }

    /// <summary>Counts the events a page sends to the server, and those the server hasn't finished.</summary>
    private void WatchEvents(IPage page) => page.WebSocket += (_, socket) =>
    {
        // A page that was left takes its events along.
        Volatile.Write(ref unanswered, 0);
        socket.FrameSent += (_, frame) =>
        {
            var sent = Count(frame, Event);
            Interlocked.Add(ref events, sent);
            Interlocked.Add(ref unanswered, sent);
        };
        socket.FrameReceived += (_, frame) => Interlocked.Add(ref unanswered, -Count(frame, Answer));
    };

    private static int Count(IWebSocketFrame frame, byte[] name)
    {
        var count = 0;
        for (var rest = (frame.Binary ?? []).AsSpan(); rest.IndexOf(name) is >= 0 and var at; rest = rest[(at + name.Length)..])
        {
            count++;
        }
        return count;
    }

    /// <summary>Chooses a centre and presses a button in one tick, before the page can show the centre's own.</summary>
    private async Task ChooseAndPressAsync(IPage page, string list, Guid centreId, string button)
    {
        await page.EvaluateAsync(ChooseAndPress, new object[]
        {
            (await page.QuerySelectorAsync(list))!, centreId.ToString(), await page.GetByRole(AriaRole.Button, new() { Name = button }).ElementHandleAsync(),
        });
        await SettledTextAsync(page);
    }

    private static Task ClickTwiceAsync(ILocator button) => button.EvaluateAsync("button => { button.click(); button.click(); }");

    /// <summary>A click from a script doesn't take the focus, which is when a field hands over what was typed.</summary>
    private static Task LeaveTheFieldAsync(IPage page) => page.EvaluateAsync("() => document.activeElement.blur()");

    private async Task<IPage> SignedInAsync(string email)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        WatchEvents(page);
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
