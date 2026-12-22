using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Billing;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 16, against SQL Server: a parent sees the invoices made out to them and what they
/// paid, and nothing of the other parent's, another family's or another organisation's.
/// </summary>
public partial class BillingDatabaseTests
{
    private FamilyInvoiceService Mine(ClaimsPrincipal user, DateOnly? today = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SteppingTime(today ?? Jan4));

    /// <summary>The person with this account, signed in to an organisation with a role.</summary>
    private static ClaimsPrincipal SignedIn(Guid userId, Guid organisationId, Role role = Role.Parent)
    {
        var person = SignedInDatabase.Person(organisationId, role, null);
        var identity = (ClaimsIdentity)person.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier)!);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId.ToString()));
        return person;
    }

    /// <summary>An account of a parent at the organisations, linked to the contacts named.</summary>
    private async Task<Guid> AccountOfAsync(string name, Guid[] organisationIds, params Guid[] contactIds)
    {
        var email = $"{name.ToLowerInvariant()}-{Guid.NewGuid():N}@example.test";
        var user = new AlagaUser
        {
            Id = Guid.NewGuid(), UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(), EmailConfirmed = true,
            DisplayName = name, SecurityStamp = Guid.NewGuid().ToString(), CreatedAtUtc = At(new(2026, 1, 5), 9),
        };
        await SaveAsync([user, .. organisationIds.Select(id => new RoleAssignment { UserId = user.Id, Role = Role.Parent, OrganisationId = id, CreatedAtUtc = At(new(2026, 1, 5), 9) })]);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Equal(contactIds.Length, await db.Contacts.Where(c => contactIds.Contains(c.Id)).ExecuteUpdateAsync(s => s.SetProperty(c => c.UserId, user.Id)));
        return user.Id;
    }

    [Fact]
    public async Task AParent_SeesTheirOwnInvoicesAndPayments_AndNobodyElses()
    {
        var (place, maya, _, ana, ravi) = await SavedFamiliesAsync("Family invoices");
        var elsewhere = await SavedPlaceAsync("Family elsewhere");
        // Maya's other parent, who pays nothing, and Ana with an account that is a parent's at two organisations.
        var ben = place.Contact(maya, "Ben Santos", "ben@example.test");
        await SaveAsync(ben);
        var anasUser = await AccountOfAsync("Ana", [place.Organisation.Id, elsewhere.Organisation.Id], ana);
        var bensUser = await AccountOfAsync("Ben", [place.Organisation.Id], ((Contact)ben[0]).Id);
        var mine = Mine(SignedIn(anasUser, place.Organisation.Id));

        var account = Assert.Single(await mine.MineAsync());
        Assert.Equal((place.Main.Name, "You owe $326.25, overdue since January 1, 2027."), (account.CentreName, account.Text));
        var (invoice, standing) = Assert.Single(account.Invoices);
        Assert.Equal(("Ana Santos", 326.25m, "$326.25 overdue since January 1, 2027"), (invoice.PayerName, invoice.Total, standing!.Text));
        Assert.Empty(account.Payments);

        // What she paid, without the payment that was recorded by mistake.
        var payments = Payments(Bookkeeper(place));
        Assert.Empty(await payments.AddAsync(place.Main.Id, Paid(ana, 300, new(2027, 1, 2), reference: "CA3x7")));
        Assert.Empty(await payments.AddAsync(place.Main.Id, Paid(ana, 26.25m, method: PaymentMethod.Cash)));
        Assert.Empty(await payments.AddAsync(place.Main.Id, Paid(ravi, 326.25m)));
        account = Assert.Single(await mine.MineAsync());
        Assert.Equal(("You owe nothing.", "Paid"), (account.Text, account.Invoices[0].Standing!.Text));
        Assert.Null(await payments.TakeBackAsync(place.Main.Id, account.Payments.Single(p => p.Method == PaymentMethod.Cash).Id));
        account = Assert.Single(await mine.MineAsync());
        Assert.Equal(("You owe $26.25, overdue since January 1, 2027.", "E-transfer, CA3x7"), (account.Text, Assert.Single(account.Payments).How));

        // Her invoice as a PDF. Ravi's is his, whatever address she types.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var ravis = await db.Invoices.Where(i => i.PayerContactId == ravi).Select(i => i.Id).SingleAsync();
        Assert.Equal(invoice.Id, (await mine.InvoiceAsync(invoice.Id))!.Invoice.Id);
        Assert.Contains("Maya Santos", TextOf(await mine.PdfAsync(invoice.Id)), StringComparison.Ordinal);
        Assert.Null(await mine.InvoiceAsync(ravis));
        Assert.Null(await mine.PdfAsync(ravis));

        // Nobody else sees hers: the other parent, the same person without a parent's role or at another organisation, and an account of nobody.
        foreach (var other in new[]
        {
            SignedIn(bensUser, place.Organisation.Id), SignedIn(anasUser, place.Organisation.Id, Role.Educator), SignedIn(anasUser, elsewhere.Organisation.Id),
            SignedIn(Guid.NewGuid(), place.Organisation.Id), new ClaimsPrincipal(new ClaimsIdentity()),
        })
        {
            Assert.Empty(await Mine(other).MineAsync());
            Assert.Null(await Mine(other).InvoiceAsync(invoice.Id));
            Assert.Null(await Mine(other).PdfAsync(invoice.Id));
        }

        // Cancelled, it stays on their page and asks for nothing. What was paid is a credit, also once Maya has left.
        Assert.Null(await Invoices(Director(place), today: Jan4).CancelAsync(invoice.Id, "Wrong fee"));
        await db.ChildContacts.Where(l => l.ChildId == maya.Id).ExecuteDeleteAsync();
        account = Assert.Single(await mine.MineAsync());
        Assert.Equal("You have a credit of $300.00. It goes towards your next invoice.", account.Text);
        Assert.Null(Assert.Single(account.Invoices).Standing);
        var text = TextOf(await mine.PdfAsync(invoice.Id));
        Assert.Contains("Cancelled.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Wrong fee", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AParentWithAnAccount_IsLedToTheirInvoicesByEmail_AndTwoContactsAreOnePerson()
    {
        var place = await SavedPlaceAsync("Family emails");
        await SetPricesAsync(place);
        // Added by hand to each child, Ana is two contacts with one account. Rosa has no account.
        var (maya, leo, zara) = (place.Child("Maya", "Santos", place.Foxes), place.Child("Leo", "Santos", place.Foxes), place.Child("Zara", "Patel", place.Foxes));
        var (one, two, rosa) = (place.Contact(maya, "Ana Santos", null), place.Contact(leo, "Ana Santos", null), place.Contact(zara, "Rosa Patel", "rosa@example.test"));
        await SaveAsync([maya, leo, zara, place.Week(maya, 8, 17), place.Week(leo, 8, 17), place.Week(zara, 8, 17), .. one, .. two, .. rosa]);
        var user = await AccountOfAsync("Ana", [place.Organisation.Id], ((Contact)one[0]).Id, ((Contact)two[0]).Id);
        var outbox = new RefusingSender("nobody@example.test");
        var invoices = Invoices(Director(place), outbox);

        Assert.Equal(3, (await invoices.SendAsync(place.Main.Id, January, January, All((await invoices.MonthAsync(place.Main.Id, January))!))).Emailed);

        Assert.Equal([null, "https://alaga.test/app/family/invoices", "https://alaga.test/app/family/invoices"], outbox.Sent.Select(e => e.Link).Order(StringComparer.Ordinal));
        Assert.All(outbox.Sent, e => Assert.Equal(e.Link is not null, e.Body.EndsWith("All your invoices and what you paid are in Alaga:", StringComparison.Ordinal)));
        Assert.Null(outbox.Sent.Single(e => e.To == "rosa@example.test").Link);

        // Both invoices on one page, in one sum, and a payment for one of the two is set against that one.
        var mine = Mine(SignedIn(user, place.Organisation.Id), today: January);
        var account = Assert.Single(await mine.MineAsync());
        Assert.Equal(("You owe $652.50, to pay by January 1, 2027.", 2), (account.Text, account.Invoices.Count));
        Assert.Empty(await Payments(Bookkeeper(place)).AddAsync(place.Main.Id, Paid(((Contact)two[0]).Id, 326.25m, new(2027, 1, 1))));
        account = Assert.Single(await mine.MineAsync());
        Assert.Equal("You owe $326.25, to pay by January 1, 2027.", account.Text);
        Assert.Equal([("Leo Santos", "Paid"), ("Maya Santos", "Pay by January 1, 2027")], account.Invoices.Select(i => (i.Invoice.Lines[0].ChildName, i.Standing!.Text)).Order());
    }
}
