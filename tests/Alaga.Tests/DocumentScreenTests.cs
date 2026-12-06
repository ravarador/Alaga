using System.Text;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.6, task 2, in a real browser with the demo data: the director publishes a new parent
/// handbook for Sunrise Main Street; Maya's row shows her family hasn't signed it; the demo parent
/// opens Documents from My children, reads the PDF, is told what's missing when signing with
/// nothing, then ticks the box, types their name and signs; the director sees the signature on
/// Maya's row, and the audit log has both. Each run publishes a new version with its own title.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DocumentScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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

    [Fact]
    public async Task TheDirectorPublishesTheHandbook_AndMayasFamilySignsIt()
    {
        var title = $"Parent handbook {Guid.NewGuid().ToString("N")[..6]}";
        var pdf = Encoding.ASCII.GetBytes($"%PDF-1.4\n% {title}\n%%EOF\n");
        var maya = $"{DemoData.Maya.FirstName} {DemoData.Maya.LastName}";

        // The director publishes it.
        var office = await SignedInAsync("director@demo.alaga.test");
        await office.GotoAsync(WebUrl("/app/documents"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var centre = office.Locator("#documents-centre");
        if (await centre.CountAsync() > 0)
        {
            await centre.SelectOptionAsync(new SelectOptionValue { Label = DemoData.CentreName });
        }
        var form = office.GetByTestId("document-publish");
        await form.GetByLabel("Document", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Parent handbook" });
        await form.GetByLabel("Title").FillAsync(title);
        await form.GetByLabel("Title").BlurAsync();
        await form.GetByLabel("What changed").FillAsync("New pickup times");
        await form.GetByLabel("What changed").BlurAsync();

        // Something that isn't a PDF is refused.
        await form.GetByLabel("The PDF").SetInputFilesAsync(new FilePayload { Name = "handbook.docx", MimeType = "application/octet-stream", Buffer = Encoding.ASCII.GetBytes("PK\u0003\u0004") });
        await Assertions.Expect(form.GetByTestId("document-chosen")).ToContainTextAsync("handbook.docx");
        await form.GetByRole(AriaRole.Button, new() { Name = "Publish to families" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("document-problems")).ToHaveTextAsync("handbook.docx isn't a PDF. Save the document as PDF and choose it again.");

        await form.GetByLabel("The PDF").SetInputFilesAsync(new FilePayload { Name = "handbook.pdf", MimeType = "application/pdf", Buffer = pdf });
        await Assertions.Expect(form.GetByTestId("document-chosen")).ToContainTextAsync("handbook.pdf");
        await form.GetByRole(AriaRole.Button, new() { Name = "Publish to families" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("documents-status")).ToHaveTextAsync(
            $"{title} is published. Families see it under My children, then Documents, and are asked to sign.");
        var current = office.GetByTestId("document-current").Filter(new() { HasText = title });
        await Assertions.Expect(current.GetByRole(AriaRole.Heading, new() { Name = $"Parent handbook: {title}" })).ToBeVisibleAsync();
        await Assertions.Expect(current).ToContainTextAsync("What changed: New pickup times");
        await Assertions.Expect(current.GetByTestId("document-family").Filter(new() { HasText = maya })).ToContainTextAsync("Not signed: Demo Parent");

        // Maya's family reads and signs it.
        var family = await SignedInAsync("parent@demo.alaga.test");
        await family.GotoAsync(WebUrl("/app/family"));
        await family.GetByTestId("family-documents-link").ClickAsync();
        var document = family.GetByTestId("family-document").Filter(new() { HasText = title });
        await Assertions.Expect(document.GetByRole(AriaRole.Heading, new() { Name = $"Parent handbook: {title}" })).ToBeVisibleAsync();
        await Assertions.Expect(document).ToContainTextAsync("What changed: New pickup times");
        var href = await document.GetByTestId("family-document-pdf").GetAttributeAsync("href");
        var file = await family.Context.APIRequest.GetAsync(WebUrl("/" + href));
        Assert.Equal(200, file.Status);
        Assert.Equal("application/pdf", file.Headers["content-type"]);
        Assert.StartsWith("inline;", file.Headers["content-disposition"]);
        Assert.Equal(pdf, await file.BodyAsync());

        await document.GetByRole(AriaRole.Button, new() { Name = "Sign" }).ClickAsync();
        document = family.GetByTestId("family-document").Filter(new() { HasText = title });
        await Assertions.Expect(document.GetByTestId("family-document-problems")).ToHaveTextAsync(
            $"Tick the box to say you read the {title}.Type your full name to sign.");
        await document.GetByLabel($"I have read the {title} of {DemoData.CentreName}.").CheckAsync();
        await document.GetByLabel("Type your full name to sign").FillAsync("Demo Parent");
        await document.GetByRole(AriaRole.Button, new() { Name = "Sign" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("family-document-signed-status")).ToBeVisibleAsync();
        await Assertions.Expect(family.GetByTestId("family-document").Filter(new() { HasText = title }).GetByTestId("family-document-signed"))
            .ToContainTextAsync("✓ Signed by Demo Parent on");

        // Someone with no child at the centre can't open the file.
        var outsider = await SignedInAsync("owner@maple.alaga.test");
        Assert.Equal(404, (await outsider.Context.APIRequest.GetAsync(WebUrl("/" + href))).Status);

        // The director sees the signature, and the log has both.
        await office.ReloadAsync();
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        if (await centre.CountAsync() > 0)
        {
            await centre.SelectOptionAsync(new SelectOptionValue { Label = DemoData.CentreName });
        }
        current = office.GetByTestId("document-current").Filter(new() { HasText = title });
        await Assertions.Expect(current.GetByTestId("document-family").Filter(new() { HasText = maya })).ToContainTextAsync("Demo Parent, ");
        await office.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(office.GetByText("Document published to families: Parent handbook, version").First).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByText("Document signed by a family: Parent handbook, version").First).ToBeVisibleAsync();
    }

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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
