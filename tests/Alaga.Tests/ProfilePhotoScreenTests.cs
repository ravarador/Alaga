using System.Text;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Demo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using SkiaSharp;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.1, task 5: a director adds a child's and a guardian's photo; the photo shows on
/// the list and the child's page, upright and without the camera's details; its link works only
/// for the person it was made for; replacing or removing a photo deletes the old one.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ProfilePhotoScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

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
    public async Task ADirectorAddsPhotos_TheyShowUpright_AndTheirLinksWorkOnlyForTheirViewer()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Photos");
        var (childId, _) = await AddFamilyAsync(organisation);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "photos-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "photos-educator", Role.Educator, organisation.Id, organisation.CentreId);
        var page = await SignedInPageAsync(directorEmail);
        await OpenAsync(page, $"/app/children/{childId}");
        var heading = page.Locator(".heading");
        await Assertions.Expect(heading.GetByTestId("avatar-initials")).ToHaveTextAsync("MP");

        // A phone photo taken sideways, carrying the camera's details.
        Assert.Contains("SECRET-PLACE", Encoding.ASCII.GetString(await File.ReadAllBytesAsync(TurnedPhoto)));
        await heading.GetByTestId("photo-input").SetInputFilesAsync(TurnedPhoto);
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Saved the photo of Mila Park.");
        var photo = heading.GetByTestId("avatar-photo");
        await Assertions.Expect(photo).ToHaveAttributeAsync("alt", "Photo of Mila Park");
        await Assertions.Expect(heading.GetByText("Change photo")).ToBeVisibleAsync();
        await WaitForImageAsync(photo);
        var firstLink = await photo.GetAttributeAsync("src");
        Assert.StartsWith("app/photos/", firstLink);

        // The link gives the director a small upright JPEG with none of the camera's details,
        // which only their browser may keep.
        var response = await page.Context.APIRequest.GetAsync(WebUrl("/" + firstLink));
        Assert.Equal(200, response.Status);
        Assert.Equal("image/jpeg", response.Headers["content-type"]);
        Assert.Equal("private, max-age=900", response.Headers["cache-control"]);
        Assert.Equal("nosniff", response.Headers["x-content-type-options"]);
        var kept = await response.BodyAsync();
        Assert.DoesNotContain("SECRET-PLACE", Encoding.ASCII.GetString(kept));
        Assert.DoesNotContain("Exif", Encoding.ASCII.GetString(kept));
        using (var bitmap = SKBitmap.Decode(kept))
        {
            // Stored 400 × 200 with "turned 90°" in its EXIF: kept 200 × 400, the blue corner
            // block now at the top right.
            Assert.Equal(200, bitmap.Width);
            Assert.Equal(400, bitmap.Height);
            var topRight = bitmap.GetPixel(180, 40);
            Assert.True(topRight.Blue > 160 && topRight.Red < 90, $"Expected blue at the top right, got {topRight}");
        }

        // The children list shows it too.
        await OpenAsync(page, "/app/children");
        var row = page.GetByTestId("child").Filter(new() { HasText = "Mila Park" });
        await WaitForImageAsync(row.GetByTestId("avatar-photo"));

        // The same link is refused to another person at the same centre, to someone at another
        // organisation, and to someone signed out; each just sees "not found".
        var educator = await SignedInPageAsync(educatorEmail);
        Assert.Equal(404, (await educator.Context.APIRequest.GetAsync(WebUrl("/" + firstLink))).Status);
        var otherOrganisation = await TestAccounts.CreateOrganisationAsync(fixture, "PhotosElsewhere");
        var outsider = await SignedInPageAsync(otherOrganisation.OwnerEmail);
        Assert.Equal(404, (await outsider.Context.APIRequest.GetAsync(WebUrl("/" + firstLink))).Status);
        await using (var signedOut = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true }))
        {
            var anonymous = await signedOut.APIRequest.GetAsync(WebUrl("/" + firstLink), new() { MaxRedirects = 0 });
            Assert.NotEqual(200, anonymous.Status);
            Assert.NotEqual("image/jpeg", anonymous.Headers.GetValueOrDefault("content-type"));
        }

        // The educator sees the photo through a link of their own, but can't change it.
        await OpenAsync(educator, $"/app/children/{childId}");
        await WaitForImageAsync(educator.Locator(".heading").GetByTestId("avatar-photo"));
        await Assertions.Expect(educator.GetByTestId("photo-input")).ToHaveCountAsync(0);

        // A guardian's photo, on their card.
        await OpenAsync(page, $"/app/children/{childId}");
        var guardian = page.GetByTestId("contact").Filter(new() { HasText = "Jin Park" });
        await Assertions.Expect(guardian.GetByTestId("avatar-initials")).ToHaveTextAsync("JP");
        await guardian.GetByTestId("photo-input").SetInputFilesAsync(new FilePayload
        {
            Name = "jin.png", MimeType = "image/png", Buffer = Png(300, 300, SKColors.Lime),
        });
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Saved the photo of Jin Park.");
        await WaitForImageAsync(guardian.GetByTestId("avatar-photo"));

        // A file that isn't a photo is refused with a reason, and nothing changes.
        await heading.GetByTestId("photo-input").SetInputFilesAsync(new FilePayload
        {
            Name = "children.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes("first name,last name\n"),
        });
        await Assertions.Expect(page.GetByTestId("child-error")).ToHaveTextAsync("Choose a JPEG, PNG or WebP photo.");

        // Replacing the child's photo deletes the old one: its link, even for the director,
        // finds nothing.
        var before = await PhotoIdsAsync(organisation.Id, childId);
        await heading.GetByTestId("photo-input").SetInputFilesAsync(new FilePayload
        {
            Name = "mila.png", MimeType = "image/png", Buffer = Png(500, 500, SKColors.Orange),
        });
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Saved the photo of Mila Park.");
        Assert.Equal(404, (await page.Context.APIRequest.GetAsync(WebUrl("/" + firstLink))).Status);
        var after = await PhotoIdsAsync(organisation.Id, childId);
        Assert.NotEqual(before.Child, after.Child);
        var secondLink = await heading.GetByTestId("avatar-photo").GetAttributeAsync("src");
        Assert.Equal(200, (await page.Context.APIRequest.GetAsync(WebUrl("/" + secondLink))).Status);

        // Removing it asks first, then brings the initials back and deletes the file.
        await heading.GetByRole(AriaRole.Button, new() { Name = "Remove the photo of Mila Park" }).ClickAsync();
        await heading.GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Removed the photo of Mila Park.");
        await Assertions.Expect(heading.GetByTestId("avatar-initials")).ToHaveTextAsync("MP");
        await Assertions.Expect(heading.GetByText("Add a photo")).ToBeVisibleAsync();
        Assert.Equal(404, (await page.Context.APIRequest.GetAsync(WebUrl("/" + secondLink))).Status);
        Assert.Null((await PhotoIdsAsync(organisation.Id, childId)).Child);

        // Each change is in the audit log: added, replaced, removed.
        var changes = await AuditChangesAsync(organisation.Id, childId);
        Assert.Equal(3, changes.Count);
        Assert.All(changes, c => Assert.Contains("ProfilePhotoId", c));
    }

    private static async Task WaitForImageAsync(ILocator image)
    {
        await Assertions.Expect(image).ToBeVisibleAsync();
        // The browser fetched and decoded it: a broken link leaves naturalWidth at 0.
        await Assertions.Expect(image).ToHaveJSPropertyAsync("complete", true);
        Assert.True(await image.EvaluateAsync<int>("i => i.naturalWidth") > 0, "The photo didn't load.");
    }

    private static byte[] Png(int width, int height, SKColor colour)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(colour);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private async Task<(Guid ChildId, Guid ContactId)> AddFamilyAsync(TestOrganisation organisation)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var now = DateTimeOffset.UtcNow;
        var child = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId,
            FirstName = "Mila", LastName = "Park", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-30)), CreatedAtUtc = now,
        };
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Jin Park", CreatedAtUtc = now };
        db.AddRange(child, contact, new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
            Relationship = "Father", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return (child.Id, contact.Id);
    }

    private async Task<(Guid? Child, Guid? Contact)> PhotoIdsAsync(Guid organisationId, Guid childId)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var child = await db.Children.AsNoTracking()
            .Include(c => c.Contacts).ThenInclude(l => l.Contact)
            .SingleAsync(c => c.OrganisationId == organisationId && c.Id == childId);
        return (child.ProfilePhotoId, child.Contacts.Single().Contact.ProfilePhotoId);
    }

    private async Task<List<string>> AuditChangesAsync(Guid organisationId, Guid childId)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var id = childId.ToString();
        return await db.AuditLog.AsNoTracking()
            .Where(e => e.OrganisationId == organisationId && e.EntityType == "Child" && e.EntityId == id
                && e.Action == AuditAction.Modified)
            .Select(e => e.Changes)
            .ToListAsync();
    }

    /// <summary>Opens an interactive page and waits for Blazor to start, so uploads aren't lost to the second render.</summary>
    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private async Task<IPage> SignedInPageAsync(string email)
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
