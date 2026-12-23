using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Tenancy;
using Alaga.Shared.Classroom;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.7, task 6, end to end with the running site and the demo data: the app's device
/// gets its push ID from "Firebase" before a director sets it up, gives it to the website on
/// registering, and when the demo parent writes about Maya in a real browser, the website sends the
/// tablet a push (kept at /dev/pushes.json in development) that names no child and quotes nothing.
/// Real delivery through Firebase to a tablet is in "Waiting on Ravni".
/// </summary>
[Collection(AspireAppCollection.Name)]
public sealed class AppPushEndToEndTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string ParentEmail = "parent@demo.alaga.test";

    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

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

    private sealed class Secrets : IDeviceSecrets
    {
        public Dictionary<string, string> Values { get; } = [];

        public Task<string?> GetAsync(string key) => Task.FromResult(Values.GetValueOrDefault(key));

        public Task SetAsync(string key, string value)
        {
            Values[key] = value;
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key)
        {
            Values.Remove(key);
            return Task.CompletedTask;
        }
    }

    private sealed record Note(string Title, string Body, string Kind);

    private sealed record Pushed(string PushId, Note Note);

    private Uri Site => fixture.App.GetEndpoint("web", "https");

    private readonly string folder = Path.Combine(Path.GetTempPath(), "alaga-app-push-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task TheApp_GivesItsPushId_AndAFamilysMessage_PushesToTheTablet()
    {
        var pushId = $"e2e-{Guid.NewGuid():N}";
        var name = $"Push tablet {Guid.NewGuid().ToString()[..6]}";
        var secrets = new Secrets();
        var device = new AppDevice(secrets, new FileClassroomDeviceCopy(folder), TimeProvider.System, site => new HttpClient { BaseAddress = site });

        // Firebase gives the ID before the tablet is set up: kept, nothing sent.
        Assert.False(await device.SetPushIdAsync(pushId));

        // A director sets it up through the website, as the app's setup screen does.
        var setup = new TabletSetup(device.ClientFor(Site));
        var token = (await setup.SignInAsync("director@demo.alaga.test", DemoData.Password)).Value!;
        var credential = (await setup.RegisterAsync(token, DemoData.CentreId, name)).Value!;
        await device.RegisterAsync(Site, credential);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var tablet = await db.ClassroomTablets.AsNoTracking().SingleAsync(t => t.Name == name);
            Assert.Equal(pushId, tablet.PushId);
            Assert.NotNull(tablet.PushIdUpdatedAtUtc);
        }

        // A changed ID (Firebase rotates them) replaces it.
        var rotated = pushId + "-2";
        Assert.True(await device.SetPushIdAsync(rotated));

        // The demo parent writes about Maya.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var parent = await context.NewPageAsync();
        await parent.GotoAsync(new Uri(Site, "/signin").ToString());
        await parent.GetByLabel("Email").FillAsync(ParentEmail);
        await parent.GetByLabel("Password").FillAsync(DemoData.Password);
        await parent.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await parent.WaitForURLAsync(new Uri(Site, "/app/family").ToString());
        await parent.GotoAsync(new Uri(Site, $"/app/family/{DemoData.Maya.Id}/messages").ToString());
        await Assertions.Expect(parent.GetByRole(AriaRole.Heading, new() { Name = "Messages about Maya Santos" })).ToBeVisibleAsync();
        await parent.GetByLabel(new Regex("^Write to ")).FillAsync("Push test: Maya has her inhaler in her bag.");
        await parent.GetByRole(AriaRole.Button, new() { Name = "Send", Exact = true }).ClickAsync();
        await Assertions.Expect(parent.GetByTestId("family-message").Last).ToContainTextAsync("Push test: Maya has her inhaler in her bag.");

        // The website pushes to the tablet's current ID, from outside the request.
        using var http = new HttpClient { BaseAddress = Site };
        Pushed? pushed = null;
        for (var tries = 0; tries < 50 && pushed is null; tries++)
        {
            pushed = (await http.GetFromJsonAsync<List<Pushed>>("/dev/pushes.json"))!.FirstOrDefault(p => p.PushId == rotated);
            if (pushed is null)
            {
                await Task.Delay(200);
            }
        }
        Assert.NotNull(pushed);
        Assert.Equal(new Note("New message from a family", "Unlock the tablet to read it.", "message"), pushed.Note);
        Assert.DoesNotContain((await http.GetFromJsonAsync<List<Pushed>>("/dev/pushes.json"))!, p => p.PushId == pushId);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var tablet = await db.ClassroomTablets.SingleAsync(t => t.Name == name);
            Assert.Equal(rotated, tablet.PushId);
        }
        await context.DisposeAsync();
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
