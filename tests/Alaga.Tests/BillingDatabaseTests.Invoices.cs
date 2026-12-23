using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Billing;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 14, against SQL Server: one-time charges, and a month's invoices. Nothing is billed
/// twice, also when two people send at the same moment, and an invoice stays as it was sent until somebody
/// cancels it.
/// </summary>
public partial class BillingDatabaseTests
{
    /// <summary>Where the app is, for the links in its emails.</summary>
    private static readonly IConfiguration Address = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { [ScheduledReportSender.PublicBaseUrlSetting] = "https://alaga.test/" }).Build();

    /// <summary>An email sender that refuses one address, as a mail server can, or every one, as a server with no email set up does.</summary>
    private sealed class RefusingSender(string? refused) : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (refused is null)
            {
                throw new EmailNotConfiguredException();
            }
            if (message.To == refused)
            {
                throw new InvalidOperationException("Mailbox unavailable");
            }
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>The notifications that wait to go to families' phones (gaps in the plan, task 4).</summary>
    private readonly FamilyPushQueue toPhones = new();

    private InvoiceService Invoices(ClaimsPrincipal user, IEmailSender? email = null, DateOnly? today = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, email ?? new DevelopmentOutbox(), Address, new SteppingTime(today), NullLogger<InvoiceService>.Instance, toPhones);

    /// <summary>What waits there: for whom, and what it says. Each opens the family's invoices.</summary>
    private List<(Guid Contact, string Text)> ToPhones()
    {
        var waiting = new List<(Guid, string)>();
        while (toPhones.Reader.TryRead(out var push))
        {
            Assert.Equal((FamilyNews.Invoice, FamilyInvoiceService.Path), (push.Kind, push.Note().Path));
            waiting.Add((push.ContactId!.Value, push.Note().Text));
        }
        return waiting;
    }

    private ChargeService Charges(ClaimsPrincipal user) => new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SteppingTime());

    /// <summary>Every invoice a month shows, as somebody who presses "Send all" was shown them.</summary>
    private static InvoiceToSend[] All(InvoicingMonth month) => [.. month.Drafts.Select(d => new InvoiceToSend(d.Payer.ContactId, d.Total))];

    private static ChargeInput LatePickUp(Guid childId, decimal amount = 20, DateOnly? on = null) =>
        new(ChargeKind.LatePickUp, null, on ?? Dec22, amount, null, null, [new(childId, null)]);

    private async Task<List<string>> LogAsync(Place place)
    {
        var log = new AuditLogReader(new SignedInDatabase(fixture, Director(place)), new CurrentUser { User = Director(place) });
        return [.. (await log.PageAsync(null)).Lines.Select(l => string.Join(" | ", l.Details.Prepend(l.Summary)))];
    }

    private static string TextOf(InvoiceFile? file)
    {
        using var document = PdfDocument.Open(file!.Content);
        return string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
    }

    [Fact]
    public async Task AMonthsInvoices_GoToEachFamily_ByEmailOrOnPaper()
    {
        var place = await SavedPlaceAsync("Invoices sent");
        var list = await SetPricesAsync(place);
        var (maya, leo, zara) = (place.Child("Maya", "Santos", place.Foxes), place.Child("Leo", "Santos", place.Club), place.Child("Zara", "Patel", place.Foxes));
        var ana = place.Contact(maya, "Ana Santos", "ana@example.test");
        var anas = ((Contact)ana[0]).Id;
        await SaveAsync(
        [
            maya, leo, zara, place.Week(maya, 8, 17), place.Week(zara, 8, 17), .. ana, .. place.Contact(zara, "Ravi Patel", null),
            new ChildContact { Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = leo.Id, ContactId = anas, Relationship = "Parent", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = At(new(2026, 1, 5), 9) },
        ]);
        var outbox = new DevelopmentOutbox();
        var invoices = Invoices(Bookkeeper(place), outbox);
        Assert.Null(await invoices.SetHowToPayAsync(place.Main.Id, " E-transfer to pay@bowvalley.test "));
        var january = (await invoices.MonthAsync(place.Main.Id, January))!;
        Assert.Equal((Dec22, January, "E-transfer to pay@bowvalley.test"), (january.Today, january.DueOn, january.HowToPay));
        Assert.Equal([("Ana Santos", 736.25m), ("Ravi Patel", 326.25m)], january.Drafts.Select(d => (d.Payer.Name, d.Total)));
        Assert.Empty(january.Sent);

        var result = await invoices.SendAsync(place.Main.Id, January, January, All(january));

        Assert.Equal((2, 1), (result.Sent, result.Emailed));
        Assert.Equal(["Ravi Patel"], result.NoEmail);
        Assert.Empty(result.Problems);
        var message = Assert.Single(outbox.Newest());
        Assert.Equal(("ana@example.test", "Invoice 1 from Invoices sent main: $736.25 by January 1"), (message.To, message.Subject));
        Assert.EndsWith("To pay: $736.25 by January 1, 2027.\n\nE-transfer to pay@bowvalley.test", message.Body, StringComparison.Ordinal);

        // On both payers' phones, whether or not they have an email address, and never how much: others may see the screen.
        var ravis = january.Drafts[1].Payer.ContactId;
        Assert.Equal([(anas, "Your invoice for January 2027 is here"), (ravis, "Your invoice for January 2027 is here")], ToPhones());

        // They are kept as sent, and there is nothing more to send.
        january = (await invoices.MonthAsync(place.Main.Id, January))!;
        Assert.Empty(january.Drafts);
        Assert.Equal([(1, "Ana Santos", 736.25m, "ana@example.test"), (2, "Ravi Patel", 326.25m, null)],
            january.Sent.Select(s => (s.Invoice.Number, s.Invoice.PayerName, s.Invoice.Total, s.Invoice.EmailedTo)));
        Assert.All(january.Sent, s => Assert.Null(s.TotalNow));
        var (first, second) = (january.Sent[0].Invoice, january.Sent[1].Invoice);
        Assert.Equal((Dec22, January, "Bill Books"), (first.IssuedOn, first.DueOn, first.IssuedByName));
        Assert.Equal(["Leo Santos: After school", "Maya Santos: Full time: 100 hours a month or more"], first.Lines.Select(l => $"{l.ChildName}: {l.Line.Text}"));

        // The one nobody was emailed is the one to print.
        var pdf = await invoices.PdfAsync(first.Id);
        Assert.Equal("invoice-1.pdf", pdf!.FileName);
        Assert.StartsWith("Invoice 1 Invoices sent main For Ana Santos Month January 2027 Date December 22, 2026 Pay by January 1, 2027 Leo Santos After school $410.00", TextOf(pdf), StringComparison.Ordinal);
        var print = await invoices.PdfToPrintAsync(place.Main.Id, January);
        Assert.Equal("invoices-2027-01.pdf", print!.FileName);
        Assert.Contains("For Ravi Patel", TextOf(print), StringComparison.Ordinal);
        Assert.DoesNotContain("Ana Santos", TextOf(print), StringComparison.Ordinal);

        // A service chosen since makes a further invoice; another fee is for the centre to see on the one that was sent.
        var billing = Billing(Director(place));
        Assert.Empty(await billing.ChooseServiceAsync(place.Main.Id, maya.Id, new(list.Fees.Single(f => f.Name == "Hot lunch").Id, January, anas, Dec22)));
        Assert.Empty(await billing.RecordAsync(place.Main.Id, zara.Id, new(January, null, null, 200m, false, "Staff discount", null)));
        january = (await invoices.MonthAsync(place.Main.Id, January))!;
        Assert.Equal([("Ana Santos", 45m)], january.Drafts.Select(d => (d.Payer.Name, d.Total)));
        Assert.Equal([null, 200m], january.Sent.Select(s => s.TotalNow));
        Assert.Equal((200m, null), ((await invoices.InvoiceAsync(second.Id))!.TotalNow, (await invoices.InvoiceAsync(second.Id))!.EmailNow));
        Assert.Equal(1, (await invoices.SendAsync(place.Main.Id, January, new(2027, 1, 8), All(january))).Sent);
        var mayas = (await billing.ChildAsync(place.Main.Id, maya.Id, January))!;
        Assert.Equal([3, 1], mayas.Invoices.Select(i => i.Number));
        // February has its own.
        Assert.Equal([("Ana Santos", 781.25m), ("Ravi Patel", 200m)], (await invoices.MonthAsync(place.Main.Id, February))!.Drafts.Select(d => (d.Payer.Name, d.Total)));

        // Who paid is kept on file though they are on no child's record any more.
        var children = new ChildrenService(
            new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            await children.RemoveContactAsync(await db.ChildContacts.Where(c => c.ChildId == zara.Id).Select(c => c.Id).SingleAsync());
            Assert.Equal(["Ana Santos", "Ravi Patel"], await db.Contacts.Select(c => c.FullName).Order().ToListAsync());
        }

        var lines = await LogAsync(place);
        Assert.Contains("Invoice made: 1, Ana Santos | For: January 2027", lines);
        Assert.Contains("Invoice emailed: 1, Ana Santos | To: ana@example.test", lines);
        Assert.Contains($"Changed centre {place.Main.Name} | How families pay: none → E-transfer to pay@bowvalley.test", lines);
        Assert.DoesNotContain(lines, l => l.Contains("736", StringComparison.Ordinal) || l.Contains("InvoiceLine", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACancelledInvoice_BillsNothing_SoWhatItBilledCanGoOnANewOne()
    {
        var place = await SavedPlaceAsync("Invoices cancelled");
        await SetPricesAsync(place);
        var (maya, zara) = (place.Child("Maya", "Santos", place.Foxes), place.Child("Zara", "Patel", place.Foxes));
        await SaveAsync([maya, zara, place.Week(maya, 8, 17), place.Week(zara, 8, 17), .. place.Contact(maya, "Ana Santos", "ana@example.test"), .. place.Contact(zara, "Ravi Patel", null)]);
        Assert.Empty(await Charges(Owner(place)).AddAsync(place.Main.Id, LatePickUp(maya.Id)));
        var outbox = new DevelopmentOutbox();
        var invoices = Invoices(Director(place), outbox);
        await invoices.SendAsync(place.Main.Id, January, January, All((await invoices.MonthAsync(place.Main.Id, January))!));
        var sent = (await invoices.MonthAsync(place.Main.Id, January))!.Sent.Select(s => s.Invoice).ToList();
        Assert.Equal([346.25m, 326.25m], sent.Select(i => i.Total));

        Assert.Equal("Enter why it is cancelled.", await invoices.CancelAsync(sent[0].Id, " "));
        Assert.Null(await invoices.CancelAsync(sent[0].Id, " Wrong fee "));
        Assert.Equal(InvoiceService.InvoiceNotFound, await invoices.CancelAsync(sent[0].Id, "Again"));
        Assert.Equal(InvoiceService.InvoiceNotFound, await invoices.EmailAgainAsync(sent[0].Id));
        Assert.Null(await invoices.CancelAsync(sent[1].Id, "Wrong day"));

        // Only the family that had the invoice by email is told.
        Assert.Equal(["Invoice 1 from Invoices cancelled main is cancelled", "Invoice 1 from Invoices cancelled main: $346.25 by January 1"], outbox.Newest().Select(m => m.Subject));
        Assert.Equal(["Invoice 1 from Invoices cancelled main is cancelled", "Invoice 2 from Invoices cancelled main is cancelled"], ToPhones().Skip(2).Select(p => p.Text));
        var cancelled = (await invoices.InvoiceAsync(sent[0].Id))!;
        Assert.Equal((true, "Dana Director", "Wrong fee", null, 2), (cancelled.Invoice.IsCancelled, cancelled.Invoice.CancelledByName, cancelled.Invoice.CancelReason, cancelled.TotalNow, cancelled.Invoice.Lines.Count));
        Assert.Contains("Cancelled. There is nothing to pay on this invoice.", TextOf(await invoices.PdfAsync(sent[0].Id)), StringComparison.Ordinal);
        Assert.Null(await invoices.PdfToPrintAsync(place.Main.Id, January));

        // The care and the late pick-up are due again, on an invoice with a number of its own.
        var january = (await invoices.MonthAsync(place.Main.Id, January))!;
        Assert.Equal([346.25m, 326.25m], january.Drafts.Select(d => d.Total));
        Assert.Equal(2, (await invoices.SendAsync(place.Main.Id, January, January, All(january))).Sent);
        Assert.Equal([1, 2, 3, 4], (await invoices.MonthAsync(place.Main.Id, January))!.Sent.Select(s => s.Invoice.Number));

        Assert.Contains("Invoice cancelled: 1, Ana Santos | Reason: Wrong fee", await LogAsync(place));
    }

    [Fact]
    public async Task AnInvoiceThatChangedSinceItWasShown_IsNotSent()
    {
        var place = await SavedPlaceAsync("Invoices changed");
        await SetPricesAsync(place);
        var maya = place.Child("Maya", "Santos", place.Foxes);
        await SaveAsync([maya, place.Week(maya, 8, 17), .. place.Contact(maya, "Ana Santos", "ana@example.test")]);
        var outbox = new DevelopmentOutbox();
        var invoices = Invoices(Director(place), outbox);
        var shown = All((await invoices.MonthAsync(place.Main.Id, January))!);

        // Somebody records a late pick-up while the page is open.
        Assert.Empty(await Charges(Owner(place)).AddAsync(place.Main.Id, LatePickUp(maya.Id)));
        var changed = await invoices.SendAsync(place.Main.Id, January, January, shown);
        Assert.Equal((0, "Ana Santos's invoice wasn't sent: it has changed from $326.25 to $346.25 since you opened this page. Look at it again."), (changed.Sent, Assert.Single(changed.Problems)));

        // A day to pay by that has passed.
        shown = All((await invoices.MonthAsync(place.Main.Id, January))!);
        Assert.Equal("Choose a day to pay by, from today to March 24, 2027.", Assert.Single((await invoices.SendAsync(place.Main.Id, January, new(2026, 12, 21), shown)).Problems));
        Assert.Empty(outbox.Newest());

        // Sent from another tab: the first has nothing left to send.
        Assert.Equal(1, (await invoices.SendAsync(place.Main.Id, January, January, shown)).Sent);
        var again = await invoices.SendAsync(place.Main.Id, January, January, shown);
        Assert.Equal((0, "An invoice had nothing left on it: somebody else may have sent it a moment ago."), (again.Sent, Assert.Single(again.Problems)));
        Assert.Single(outbox.Newest());
    }

    [Fact]
    public async Task TwoPeopleSendingAtTheSameMoment_BillEachFamilyOnce()
    {
        var place = await SavedPlaceAsync("Invoices raced");
        await SetPricesAsync(place);
        var rows = new List<object>();
        string[] payers = ["Ana", "Bea", "Cleo", "Dev", "Eli", "Fay", "Gus", "Hana"];
        foreach (var payer in payers)
        {
            var child = place.Child($"{payer} junior", "Raced", place.Foxes);
            rows.AddRange([child, place.Week(child, 8, 17), .. place.Contact(child, payer, $"{payer}@example.test")]);
        }
        await SaveAsync([.. rows]);
        var outbox = new DevelopmentOutbox();
        var (olive, bill) = (Invoices(Owner(place), outbox), Invoices(Bookkeeper(place), outbox));
        var shown = All((await olive.MonthAsync(place.Main.Id, January))!);
        Assert.Equal(payers.Length, shown.Length);

        var results = await Task.WhenAll(olive.SendAsync(place.Main.Id, January, January, shown), bill.SendAsync(place.Main.Id, January, January, shown));

        var sent = (await olive.MonthAsync(place.Main.Id, January))!.Sent.Select(s => s.Invoice).ToList();
        Assert.Equal(payers, sent.Select(i => i.PayerName).Order());
        Assert.Equal(Enumerable.Range(1, payers.Length), sent.Select(i => i.Number));
        Assert.Equal((payers.Length, payers.Length), (results.Sum(r => r.Sent), results.Sum(r => r.Emailed)));
        Assert.Equal(payers.Select(p => $"{p}@example.test"), outbox.Newest().Select(m => m.To).Order());
        Assert.All(sent, i => Assert.NotNull(i.EmailedTo));
        // Whoever came second to a family's reads that it was sent, once for them all.
        Assert.All(results, r => Assert.InRange(r.Problems.Count, 0, 1));
        Assert.Contains(results, r => r.Problems is [var problem] && problem.Contains("nothing left on", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACharge_IsOnTheNextInvoiceOnce_AndCantBeTakenBackFromIt()
    {
        var place = await SavedPlaceAsync("Charges billed");
        await SetPricesAsync(place);
        Assert.Empty(await Fees(Owner(place)).AddAsync(place.Main.Id, new(FeeKind.FieldTrips, "Zoo trip", true, new(25m, January))));
        var (maya, zara) = (place.Child("Maya", "Santos", place.Foxes), place.Child("Zara", "Patel", place.Foxes));
        var soon = place.Child("Noah", "Lee", null, starts: new(2027, 3, 1));
        var (ana, ravi) = (place.Contact(maya, "Ana Santos", "ana@example.test"), place.Contact(zara, "Ravi Patel", null));
        await SaveAsync([maya, zara, soon, place.Week(maya, 8, 17), place.Week(zara, 8, 17), .. ana, .. ravi, .. place.Contact(soon, "Mia Lee", null)]);
        var charges = Charges(Bookkeeper(place));
        var tripDay = new DateOnly(2027, 1, 14);
        var sheet = (await charges.SheetAsync(place.Main.Id, tripDay))!;
        Assert.Equal(["Zoo trip"], sheet.Services.Select(s => s.Title));
        Assert.Equal([("Maya Santos", "Foxes"), ("Zara Patel", "Foxes"), ("Noah Lee", null)], sheet.Children.Select(c => (c.Name, c.RoomName)));
        // The trip has no price in December yet.
        Assert.Equal(["Zoo trip"], (await charges.SheetAsync(place.Main.Id, Dec22))!.Services.Select(s => s.Title));

        var trip = new ChargeInput(ChargeKind.Service, sheet.Services[0].Id, tripDay, null, " Calgary Zoo ", Dec22, [new(maya.Id, ((Contact)ana[0]).Id), new(zara.Id, ((Contact)ravi[0]).Id)]);
        Assert.Equal(["No price for Zoo trip in December 2026."], await charges.AddAsync(place.Main.Id, trip with { On = Dec22 }));
        Assert.Empty(await charges.AddAsync(place.Main.Id, trip));
        Assert.Equal(["Maya Santos has this charge for that day already.", "Zara Patel has this charge for that day already."], await charges.AddAsync(place.Main.Id, trip));
        Assert.Empty(await charges.AddAsync(place.Main.Id, LatePickUp(maya.Id)));
        Assert.Empty(await charges.AddAsync(place.Main.Id, new(ChargeKind.Credit, null, Dec22, 50, "Closed on December 23", null, [new(zara.Id, null)])));
        // A deposit from a family whose child starts later.
        Assert.Empty(await charges.AddAsync(place.Main.Id, new(ChargeKind.Deposit, null, Dec22, 200, null, null, [new(soon.Id, null)])));

        sheet = (await charges.SheetAsync(place.Main.Id, null))!;
        Assert.Equal(
            ["Late pick-up 20.00 Maya Santos", "Credit -50.00 Zara Patel", "Deposit 200.00 Noah Lee", "Zoo trip 25.00 Maya Santos", "Zoo trip 25.00 Zara Patel"],
            sheet.Charges.Select(c => FormattableString.Invariant($"{(c.Kind == ChargeKind.Service ? sheet.Prices.Find(c.FeeId!.Value)!.Title : ChargeKinds.Describe(c.Kind))} {c.Amount:0.00} {sheet.Names[c.ChildId]}")));
        var (late, zoos) = (sheet.Charges[0], sheet.Charges.Where(c => c.Kind == ChargeKind.Service).ToList());
        Assert.Equal([("Ana Santos", Dec22, "Calgary Zoo"), ("Ravi Patel", Dec22, "Calgary Zoo")], zoos.Select(z => (z.AgreedByName, z.AgreedOn!.Value, z.Note)));

        // Taken back once, before it is billed.
        Assert.Null(await charges.TakeBackAsync(place.Main.Id, zoos[1].Id));
        Assert.Equal(ChargeService.ChargeNotFound, await charges.TakeBackAsync(place.Main.Id, zoos[1].Id));

        // December's invoices were for the care; January's have what is waiting too.
        var invoices = Invoices(Bookkeeper(place));
        var december = (await invoices.MonthAsync(place.Main.Id, December))!;
        Assert.Equal([("Ana Santos", 346.25m), ("Mia Lee", 200m), ("Ravi Patel", 276.25m)], december.Drafts.Select(d => (d.Payer.Name, d.Total)));
        var january = (await invoices.MonthAsync(place.Main.Id, January))!;
        Assert.Equal([("Ana Santos", 371.25m), ("Mia Lee", 200m), ("Ravi Patel", 276.25m)], january.Drafts.Select(d => (d.Payer.Name, d.Total)));
        Assert.Equal(3, (await invoices.SendAsync(place.Main.Id, January, January, All(january))).Sent);

        // On an invoice it can't be taken back, nor billed with another month's.
        Assert.Equal(ChargeService.ChargeNotFound, await charges.TakeBackAsync(place.Main.Id, late.Id));
        Assert.Equal([("Ana Santos", 326.25m), ("Ravi Patel", 326.25m)], (await invoices.MonthAsync(place.Main.Id, December))!.Drafts.Select(d => (d.Payer.Name, d.Total)));
        var first = (await invoices.MonthAsync(place.Main.Id, January))!.Sent[0].Invoice;
        Assert.Equal((first.Id, (int?)1), (await charges.SheetAsync(place.Main.Id, null))!.Charges.Where(c => c.Id == late.Id).Select(c => (c.InvoiceId!.Value, c.InvoiceNumber)).Single());
        Assert.Empty((await Billing(Bookkeeper(place)).ChildAsync(place.Main.Id, maya.Id, January))!.Charges);
        // Once that is cancelled, it can.
        Assert.Null(await invoices.CancelAsync(first.Id, "Wrong charge"));
        Assert.Equal([late.Id, zoos[0].Id], (await Billing(Bookkeeper(place)).ChildAsync(place.Main.Id, maya.Id, January))!.Charges.Select(c => c.Id));
        Assert.Null(await charges.TakeBackAsync(place.Main.Id, late.Id));
        Assert.Equal([("Ana Santos", 351.25m)], (await invoices.MonthAsync(place.Main.Id, January))!.Drafts.Select(d => (d.Payer.Name, d.Total)));

        var lines = await LogAsync(place);
        Assert.Contains("One-time charge recorded: Maya Santos | Zoo trip | For: January 14, 2027 | Note: Calgary Zoo | Agreed to by Ana Santos on December 22, 2026", lines);
        Assert.Contains("Credit recorded: Zara Patel | Credit | For: December 22, 2026 | Note: Closed on December 23", lines);
        Assert.Contains("One-time charge taken back: Zara Patel | Zoo trip", lines);
    }

    [Fact]
    public async Task TakingAChargeBackWhileItIsBilled_DoesOneOrTheOther()
    {
        var place = await SavedPlaceAsync("Charges raced");
        await SetPricesAsync(place);
        var maya = place.Child("Maya", "Santos", place.Foxes);
        await SaveAsync([maya, place.Week(maya, 8, 17), .. place.Contact(maya, "Ana Santos", "ana@example.test")]);
        var (charges, invoices) = (Charges(Owner(place)), Invoices(Bookkeeper(place)));
        await invoices.SendAsync(place.Main.Id, January, January, All((await invoices.MonthAsync(place.Main.Id, January))!));

        for (var i = 0; i < 12; i++)
        {
            Assert.Empty(await charges.AddAsync(place.Main.Id, LatePickUp(maya.Id, on: Dec22.AddDays(-i))));
            var charge = (await charges.SheetAsync(place.Main.Id, null))!.Charges.Single(c => c.InvoiceId is null);
            var shown = All((await invoices.MonthAsync(place.Main.Id, January))!);

            var (taking, sending) = (charges.TakeBackAsync(place.Main.Id, charge.Id), invoices.SendAsync(place.Main.Id, January, January, shown));
            var (problem, result) = (await taking, await sending);

            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
            var isBilled = await db.InvoiceLines.AnyAsync(l => l.ChargeId == charge.Id && l.BilledFor != null);
            var isTakenBack = await db.ChildCharges.AnyAsync(c => c.Id == charge.Id && c.TakenBackAtUtc != null);
            Assert.True(isBilled != isTakenBack, $"Round {i}: billed {isBilled}, taken back {isTakenBack}");
            Assert.Equal((isBilled ? 1 : 0, isBilled), (result.Sent, problem is not null));
        }
    }

    [Fact]
    public async Task AnEmailThatDoesntGoOut_LeavesTheInvoice_ToEmailAgain()
    {
        var place = await SavedPlaceAsync("Invoices bounced");
        await SetPricesAsync(place);
        var (maya, zara) = (place.Child("Maya", "Santos", place.Foxes), place.Child("Zara", "Patel", place.Foxes));
        var ana = place.Contact(maya, "Ana Santos", "ana@example.test");
        var contact = (Contact)ana[0];
        await SaveAsync([maya, zara, place.Week(maya, 8, 17), place.Week(zara, 8, 17), .. ana, .. place.Contact(zara, "Ravi Patel", "ravi@example.test")]);
        var refusing = new RefusingSender("ana@example.test");
        var invoices = Invoices(Director(place), refusing);

        var result = await invoices.SendAsync(place.Main.Id, January, January, All((await invoices.MonthAsync(place.Main.Id, January))!));

        Assert.Equal((2, 1, "The email to ana@example.test didn't go out: The address or the mail server refused it."), (result.Sent, result.Emailed, Assert.Single(result.Problems)));
        Assert.Equal(["ravi@example.test"], refusing.Sent.Select(m => m.To));
        var sent = (await invoices.MonthAsync(place.Main.Id, January))!.Sent.Select(s => s.Invoice).ToList();
        Assert.Equal([null, "ravi@example.test"], sent.Select(i => i.EmailedTo));
        // Until it goes out, it is with those to print.
        Assert.Contains("For Ana Santos", TextOf(await invoices.PdfToPrintAsync(place.Main.Id, January)), StringComparison.Ordinal);

        // The family gives another address, in French, on an account of theirs.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var email = $"ana-{Guid.NewGuid():N}@example.test";
            var user = new AlagaUser
            {
                Id = Guid.NewGuid(), DisplayName = "Ana Santos", UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(),
                SecurityStamp = Guid.NewGuid().ToString(), Language = "fr", CreatedAtUtc = At(Dec22, 9),
            };
            db.Users.Add(user);
            (await db.Contacts.SingleAsync(c => c.Id == contact.Id)).UserId = user.Id;
            await db.SaveChangesAsync();
            Assert.Equal(email, (await invoices.InvoiceAsync(sent[0].Id))!.EmailNow);
            Assert.Null(await invoices.EmailAgainAsync(sent[0].Id));
            Assert.Equal((email, "Facture 1 de Invoices bounced main : 326,25 $ d'ici le 1er janvier"), (refusing.Sent[^1].To, refusing.Sent[^1].Subject));
            Assert.Equal(email, (await invoices.InvoiceAsync(sent[0].Id))!.Invoice.EmailedTo);
        }

        // Where email isn't set up it says so once, and every invoice is there to print.
        var unset = Invoices(Director(place), new RefusingSender(null));
        var february = await unset.SendAsync(place.Main.Id, February, February, All((await unset.MonthAsync(place.Main.Id, February))!));
        Assert.Equal((2, 0, "Email isn't set up on this server yet."), (february.Sent, february.Emailed, Assert.Single(february.Problems)));
        // An invoice the family had by email is cancelled though the email about it doesn't go out.
        Assert.Equal("The invoice is cancelled, but the email that says so didn't go out: Email isn't set up on this server yet.", await unset.CancelAsync(sent[1].Id, "Wrong fee"));
        Assert.True((await unset.InvoiceAsync(sent[1].Id))!.Invoice.IsCancelled);
    }

    [Fact]
    public async Task OnlyTheCentresOwnerDirectorAndBillingAdmins_SendInvoicesAndRecordCharges()
    {
        var place = await SavedPlaceAsync("Invoices guarded");
        var other = await SavedPlaceAsync("Invoices elsewhere");
        await SetPricesAsync(place);
        var maya = place.Child("Maya", "Santos", place.Foxes);
        var rui = place.Contact(maya, "Rui Santos", null, pickup: PickupPermission.MayNotPickUp);
        await SaveAsync([maya, place.Week(maya, 8, 17), .. place.Contact(maya, "Ana Santos", "ana@example.test"), .. rui]);
        var director = Invoices(Director(place));
        Assert.Empty(await Charges(Director(place)).AddAsync(place.Main.Id, LatePickUp(maya.Id)));
        await director.SendAsync(place.Main.Id, January, January, All((await director.MonthAsync(place.Main.Id, January))!));
        var invoice = (await director.MonthAsync(place.Main.Id, January))!.Sent.Single().Invoice;
        Assert.Empty(await Charges(Director(place)).AddAsync(place.Main.Id, LatePickUp(maya.Id, on: Dec22.AddDays(-1))));
        var charge = (await Charges(Director(place)).SheetAsync(place.Main.Id, null))!.Charges.Single(c => c.InvoiceId is null);

        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.RegionalManager, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Parent, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var outbox = new DevelopmentOutbox();
            var (invoices, charges) = (Invoices(user, outbox), Charges(user));
            Assert.DoesNotContain(place.Main.Id, (await invoices.CentresAsync()).Concat(await charges.CentresAsync()).Select(c => c.Id));
            Assert.Null(await invoices.TodayAsync(place.Main.Id));
            Assert.Null(await invoices.MonthAsync(place.Main.Id, January));
            Assert.Null(await invoices.InvoiceAsync(invoice.Id));
            Assert.Null(await invoices.PdfAsync(invoice.Id));
            Assert.Null(await invoices.PdfToPrintAsync(place.Main.Id, January));
            Assert.Equal([BillingAccess.CentreNotFound], (await invoices.SendAsync(place.Main.Id, February, February, [new(invoice.PayerContactId, 326.25m)])).Problems);
            Assert.Equal(InvoiceService.InvoiceNotFound, await invoices.EmailAgainAsync(invoice.Id));
            Assert.Equal(InvoiceService.InvoiceNotFound, await invoices.CancelAsync(invoice.Id, "Mine"));
            Assert.Equal(BillingAccess.CentreNotFound, await invoices.SetHowToPayAsync(place.Main.Id, "To me"));
            Assert.Null(await charges.SheetAsync(place.Main.Id, null));
            Assert.Equal([BillingAccess.CentreNotFound], await charges.AddAsync(place.Main.Id, LatePickUp(maya.Id)));
            Assert.Equal(ChargeService.ChargeNotFound, await charges.TakeBackAsync(place.Main.Id, charge.Id));
            Assert.Empty(outbox.Newest());
        }

        // The owner has both Alberta centres and never Ontario's, and reaches a centre's charge and children only through it.
        var (owners, ownersCharges) = (Invoices(Owner(place)), Charges(Owner(place)));
        Assert.Equal([place.Main.Id, place.West.Id], (await owners.CentresAsync()).Select(c => c.Id));
        Assert.Null(await owners.MonthAsync(place.Toronto.Id, January));
        Assert.Null(await ownersCharges.SheetAsync(place.Toronto.Id, null));
        Assert.Empty((await owners.MonthAsync(place.West.Id, January))!.Drafts);
        Assert.Equal(["That child wasn't found at this centre."], await ownersCharges.AddAsync(place.West.Id, LatePickUp(maya.Id)));
        Assert.Equal(ChargeService.ChargeNotFound, await ownersCharges.TakeBackAsync(place.West.Id, charge.Id));
        Assert.False((await director.InvoiceAsync(invoice.Id))!.Invoice.IsCancelled);
        Assert.Null((await director.MonthAsync(place.Main.Id, January))!.HowToPay);

        // Who may not pick a child up is not for a billing admin to learn, here either.
        async Task<IEnumerable<string>> GuardiansAsync(ClaimsPrincipal user) => (await Charges(user).SheetAsync(place.Main.Id, null))!.Children.Single().Guardians.Select(g => g.Label);
        Assert.Equal(["Ana Santos", "Rui Santos (may not pick up)"], await GuardiansAsync(Director(place)));
        Assert.Equal(["Ana Santos"], await GuardiansAsync(Bookkeeper(place)));
    }

    [Fact]
    public async Task TheDatabase_KeepsChargesAndInvoicesInTheirOrganisation_AndAsTheyWereSent()
    {
        var place = await SavedPlaceAsync("Invoices kept");
        var other = await SavedPlaceAsync("Invoices outsider");
        await SetPricesAsync(place);
        var maya = place.Child("Maya", "Santos", place.Foxes);
        var ana = place.Contact(maya, "Ana Santos", null);
        await SaveAsync([maya, place.Week(maya, 8, 17), .. ana]);
        ChildCharge Charge(ChargeKind kind = ChargeKind.LatePickUp, decimal amount = 20, string? note = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, ChildId = maya.Id, Kind = kind, Note = note, ChargedOn = Dec22, Amount = amount,
            RecordedAtUtc = At(Dec22, 9), RecordedByName = "Dana",
        };
        Invoice AnInvoice(int number = 1, DateOnly? month = null, DateOnly? dueOn = null, string payer = "Ana Santos") => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, Number = number, Month = month ?? January, PayerContactId = ((Contact)ana[0]).Id,
            PayerName = payer, CentreName = place.Main.Name, IssuedOn = Dec22, DueOn = dueOn ?? January, Total = 20, IssuedAtUtc = At(Dec22, 9), IssuedByName = "Dana",
        };
        InvoiceLine Line(Invoice invoice, ChildCharge? charge, int position = 1, string? billedFor = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, InvoiceId = invoice.Id, Position = position, ChildId = maya.Id, ChildName = "Maya Santos",
            Kind = charge is null ? BillLineKind.Care : BillLineKind.Charge, Charge = charge?.Kind, ChargedOn = charge?.ChargedOn, ChargeId = charge?.Id, Amount = 20, BilledFor = billedFor,
        };
        var (billed, waiting, gone) = (Charge(), Charge(ChargeKind.LatePayment), Charge(ChargeKind.Deposit));
        (gone.TakenBackAtUtc, gone.TakenBackByName) = (At(Dec22, 10), "Dana");
        var (invoice, empty) = (AnInvoice(), AnInvoice(2));
        var key = $"charge:{billed.Id:N}";
        var line = Line(invoice, billed, billedFor: key);
        await SaveAsync(billed, waiting, gone, invoice, empty, line);

        // Another organisation finds none of them, whatever it asks for, and can't add to this one's.
        await using (var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id)))
        {
            Assert.Equal((0, 0, 0), (await outsider.ChildCharges.CountAsync(), await outsider.Invoices.CountAsync(), await outsider.InvoiceLines.CountAsync()));
            foreach (var table in new[] { "ChildCharges", "Invoices", "InvoiceLines" })
            {
                Assert.Equal(0, (await outsider.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS [Value] FROM [{table}]").ToListAsync()).Single());
            }
        }
        foreach (object row in new object[] { Charge(ChargeKind.Holding), AnInvoice(9), Line(invoice, null, 9) })
        {
            await using var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
            outsider.Add(row);
            await Assert.ThrowsAsync<TenantViolationException>(() => outsider.SaveChangesAsync());
        }

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        async Task RefusedAsync(string sql, Guid id) => Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, id))).Number);
        const string takeBack = "UPDATE ChildCharges SET TakenBackAtUtc = SYSUTCDATETIME(), TakenBackByName = 'Dana' WHERE Id = {0}";
        const string cancel = "UPDATE Invoices SET CancelledAtUtc = SYSUTCDATETIME(), CancelledByName = 'Dana', CancelReason = 'Wrong' WHERE Id = {0}";
        // A charge can only be taken back, once, and not while an invoice bills it.
        await RefusedAsync("UPDATE ChildCharges SET Amount = 1 WHERE Id = {0}", waiting.Id);
        await RefusedAsync("DELETE FROM ChildCharges WHERE Id = {0}", waiting.Id);
        await RefusedAsync(takeBack, billed.Id);
        await RefusedAsync(takeBack, gone.Id);
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(takeBack, waiting.Id));
        // An invoice can only be emailed and cancelled, once, and its lines can only stop billing.
        await RefusedAsync("UPDATE Invoices SET Total = 1 WHERE Id = {0}", invoice.Id);
        await RefusedAsync("DELETE FROM Invoices WHERE Id = {0}", empty.Id);
        await RefusedAsync("UPDATE InvoiceLines SET Amount = 1 WHERE Id = {0}", line.Id);
        await RefusedAsync("UPDATE InvoiceLines SET BilledFor = 'care:other' WHERE Id = {0}", line.Id);
        await RefusedAsync("DELETE FROM InvoiceLines WHERE Id = {0}", line.Id);
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE Invoices SET EmailedAtUtc = SYSUTCDATETIME(), EmailedTo = 'ana@example.test' WHERE Id = {0}", invoice.Id));

        // A charge that was taken back can't be billed, and the same thing can't be billed twice, nor a number used twice.
        foreach (var (row, number) in new (object, int)[]
        {
            (Line(invoice, gone, 2, $"charge:{gone.Id:N}"), 51000), (Line(invoice, billed, 2, key), 2601), (Line(invoice, null), 2601), (AnInvoice(), 2601),
            // Rows that make no sense: a credit that adds or has no reason, a charge that takes off or of nothing, a service nobody agreed to,
            (Charge(ChargeKind.Credit, 20, "Sick week"), 547), (Charge(ChargeKind.Credit, -20), 547), (Charge(amount: -20), 547), (Charge(amount: 0), 547), (Charge(ChargeKind.Service), 547),
            // no number, a month from its middle, due before it was made, nobody who pays, and a line of care with a charge.
            (AnInvoice(0), 547), (AnInvoice(9, new(2027, 1, 15)), 547), (AnInvoice(9, dueOn: December), 547), (AnInvoice(9, payer: ""), 547),
            (With(Line(invoice, billed, 3), l => l.Kind = BillLineKind.Care), 547), (With(Line(invoice, null, 3), l => l.Kind = BillLineKind.Charge), 547),
            // and a time with nobody to go with it: emailed to no address, cancelled by nobody or for no reason, and taken back by nobody.
            (With(AnInvoice(9), i => i.EmailedAtUtc = At(Dec22, 10)), 547), (With(AnInvoice(9), i => (i.CancelledAtUtc, i.CancelReason) = (At(Dec22, 10), "Wrong")), 547),
            (With(AnInvoice(9), i => (i.CancelledAtUtc, i.CancelledByName) = (At(Dec22, 10), "Dana")), 547), (With(Charge(ChargeKind.Registration), c => c.TakenBackAtUtc = At(Dec22, 10)), 547),
        })
        {
            await using var fresh = await fixture.OpenDatabaseAsync(TenantScope.System);
            fresh.Add(row);
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => fresh.SaveChangesAsync());
            Assert.Equal(number, Assert.IsType<SqlException>(refused.InnerException).Number);
        }

        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(cancel, invoice.Id));
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE InvoiceLines SET BilledFor = NULL WHERE Id = {0}", line.Id));
        await RefusedAsync(cancel, invoice.Id);
        await RefusedAsync("UPDATE Invoices SET EmailedAtUtc = NULL, EmailedTo = NULL WHERE Id = {0}", invoice.Id);
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(takeBack, billed.Id));

        static T With<T>(T row, Action<T> change)
        {
            change(row);
            return row;
        }
    }
}
