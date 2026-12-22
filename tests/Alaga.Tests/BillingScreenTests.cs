using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Billing;
using Alaga.Web.Claims;
using Alaga.Web.Schedule;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, tasks 12 to 15, in a real browser: a Calgary owner sets the centre's prices within the
/// province's limits, sees what each family pays in the month being prepared and what can't be billed yet,
/// and records who pays, another amount, an optional service, a subsidy and a last day. A billing admin
/// sees fees and not the child's page. An owner in Ontario has none of it, and an educator can't open it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class BillingScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");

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

    /// <summary>Today in Calgary, and the month its centres prepare now.</summary>
    private static (DateOnly Today, DateOnly ThisMonth, DateOnly Month) Now()
    {
        var today = TimesheetRules.LocalDay(DateTimeOffset.UtcNow, Calgary);
        return (today, ClaimCalendar.MonthOf(today), BillingCalendar.DefaultMonth(today));
    }

    [Fact]
    public async Task ACalgaryOwner_SetsThePrices_WithinTheProvincesLimits()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feesprices");
        await AddChildrenAsync(organisation);
        var (_, month, _) = Now();
        var (name, next) = (ClaimCalendar.Name(month), month.AddMonths(1));
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/billing");
        await page.GetByTestId("billing-fees").ClickAsync();
        await Assertions.Expect(page.GetByTestId("fees-heading")).ToHaveTextAsync("Feesprices Main");
        await Assertions.Expect(page.GetByTestId("fee-limit")).ToHaveTextAsync(["$326.25", "$230.00", "Your own"]);
        await Assertions.Expect(page.GetByTestId("fee-price")).ToHaveTextAsync(["Not set", "Not set", "Not set"]);

        // A price over the limit is refused, and says why.
        await PressAsync(page, "Change the price: Full time: 100 hours a month or more");
        await page.Locator("#price-amount").FillAsync("400");
        await PressAsync(page, "Record the price");
        await Assertions.Expect(page.GetByTestId("price-problems")).ToHaveTextAsync("The province's limit is $326.25 a month.");
        await page.Locator("#price-amount").FillAsync("326.25");
        await page.GetByRole(AriaRole.Button, new() { Name = "Record the price" }).DblClickAsync();
        await Assertions.Expect(page.GetByTestId("fees-status")).ToHaveTextAsync($"Full time: 100 hours a month or more: $326.25 from {name}.");
        await Assertions.Expect(page.GetByTestId("price-form")).ToHaveCountAsync(0);
        await PressAsync(page, "Change the price: Full time: 100 hours a month or more");
        await Assertions.Expect(page.GetByTestId("price-history").GetByRole(AriaRole.Listitem)).ToHaveTextAsync([$"$326.25 from {name} Recorded by Test Feesprices-owner."]);
        // A second price waits for its month, which is the next one unless another is chosen.
        await page.Locator("#price-amount").FillAsync("320");
        await PressAsync(page, "Record the price");
        await Assertions.Expect(page.GetByTestId("fee-price").First).ToHaveTextAsync("$326.25");
        await Assertions.Expect(page.GetByTestId("fee-next").First).ToHaveTextAsync($"$320.00 from {ClaimCalendar.Name(next)}");

        // Without the grant the limits don't bind, and with it again they do.
        await page.GetByLabel("This centre has Alberta's Affordability Grant").UncheckAsync();
        await Assertions.Expect(page.GetByTestId("fee-limit")).ToHaveCountAsync(0);
        await page.GetByLabel("This centre has Alberta's Affordability Grant").CheckAsync();
        await Assertions.Expect(page.GetByTestId("fee-limit")).ToHaveCountAsync(3);

        // Fees of the centre's own: care by the month, a service by the month, and one charged each time.
        await PressAsync(page, "Add");
        await Assertions.Expect(page.GetByTestId("fee-form-problems").GetByRole(AriaRole.Listitem)).ToHaveCountAsync(3);
        await AddFeeAsync(page, "OutOfSchool", "After school", "410");
        await AddFeeAsync(page, "Meals", "Hot lunch", "45");
        await page.Locator("#fee-kind").SelectOptionAsync("FieldTrips");
        await Assertions.Expect(page.Locator("#fee-each-time")).ToHaveValueAsync("time");
        await AddFeeAsync(page, "FieldTrips", "Zoo trip", "22.50");
        ILocator Fee(string title) => page.GetByTestId("fee").Filter(new() { Has = page.GetByTestId("fee-title").GetByText(title, new() { Exact = true }) });
        await Assertions.Expect(Fee("After school").GetByTestId("fee-price")).ToHaveTextAsync("$410.00 a month");
        await Assertions.Expect(Fee("Zoo trip").GetByTestId("fee-price")).ToHaveTextAsync("$22.50 each time");

        // A service that stops, and comes back.
        await PressAsync(page, "Change Hot lunch");
        await page.GetByLabel("Stop offering it after").SelectOptionAsync(BillingCalendar.Text(next));
        await PressAsync(page, "Stop offering it");
        await Assertions.Expect(page.GetByTestId("fees-status")).ToHaveTextAsync($"Hot lunch ends with {ClaimCalendar.Name(next)}.");
        await Assertions.Expect(Fee("Hot lunch").GetByTestId("fee-next")).ToHaveTextAsync($"Ends with {ClaimCalendar.Name(next)}");
        await PressAsync(page, "Change Hot lunch");
        await PressAsync(page, "Offer it again");
        await Assertions.Expect(Fee("Hot lunch").GetByTestId("fee-next")).ToHaveTextAsync("");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Equal(4, await db.CentreFees.CountAsync(f => f.OrganisationId == organisation.Id));
        Assert.Equal(5, await db.FeePrices.CountAsync(p => p.OrganisationId == organisation.Id));
    }

    [Fact]
    public async Task TheOwner_SeesWhatEachFamilyPays_AndRecordsWhatAlagaCantKnow()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feesfamilies");
        await AddChildrenAsync(organisation);
        await AddPricesAsync(organisation);
        var (_, _, month) = Now();
        var (name, value) = (ClaimCalendar.Name(month), BillingCalendar.Text(month));
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/billing");
        await page.GetByTestId("billing-children").ClickAsync();

        // The month being prepared, with what is in the way first.
        await Assertions.Expect(page.GetByTestId("children-fees-heading")).ToHaveTextAsync($"Feesfamilies Main: {name}");
        await Assertions.Expect(page.GetByTestId("to-settle").GetByRole(AriaRole.Heading)).ToHaveTextAsync("1 child can't be billed yet");
        await Assertions.Expect(page.GetByTestId("to-settle").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            "Ivy Chen: No usual week on file, so Alaga can't tell their fee. Record it on the child's page, or choose the fee.");
        await Assertions.Expect(page.GetByTestId("child-fee-name")).ToHaveTextAsync(["Ivy Chen", "Leo Okafor", "Maya Santos"]);
        await Assertions.Expect(page.GetByTestId("child-fee-total")).ToHaveTextAsync(["–", "$410.00", "$326.25"]);
        await Assertions.Expect(page.GetByTestId("child-fee-payer")).ToHaveTextAsync(["Bo Chen", "Ada Okafor", "Ana Santos"]);
        await Assertions.Expect(page.GetByTestId("child-fee-lines").Last).ToHaveTextAsync("Full time: 100 hours a month or more: $326.25");
        await Assertions.Expect(page.GetByTestId("children-fees-total")).ToHaveTextAsync("$736.25");

        // Maya: a lunch her mother agreed to, added once by two quick clicks, and a discount.
        await page.GetByTestId("children-fees").GetByRole(AriaRole.Link, new() { Name = "Maya Santos" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-billing-name")).ToHaveTextAsync("Maya Santos");
        await Assertions.Expect(page.GetByTestId("bill-payer")).ToHaveTextAsync("The invoice goes to Ana Santos, ana@example.test.");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Maya Santos's page" })).ToBeVisibleAsync();
        await PressAsync(page, "Add the service");
        await Assertions.Expect(page.GetByTestId("service-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Choose the service.", "Choose the parent or guardian who agreed to it."]);
        await page.GetByLabel("Service", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Hot lunch, $45.00" });
        await page.GetByLabel("Who agreed").SelectOptionAsync(new SelectOptionValue { Label = "Ana Santos" });
        await page.GetByRole(AriaRole.Button, new() { Name = "Add the service" }).DblClickAsync();
        await Assertions.Expect(page.GetByTestId("child-billing-status")).ToHaveTextAsync($"Added: Hot lunch from {name}.");
        await Assertions.Expect(page.GetByTestId("bill-line")).ToHaveTextAsync(["Full time: 100 hours a month or more $326.25", "Hot lunch $45.00"]);
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("$371.25");
        await page.GetByLabel("Another amount").FillAsync("200");
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("billing-problems")).ToHaveTextAsync("Enter why they pay another amount.");
        await page.GetByLabel("Why").FillAsync("Staff discount");
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("child-billing-status")).ToHaveTextAsync($"Recorded from {name}.");
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("$245.00");
        await page.GetByText("What was recorded").ClickAsync();
        await Assertions.Expect(page.GetByTestId("billing-history").GetByRole(AriaRole.Listitem)).ToContainTextAsync(
            $"From {name}: the fee from their usual week or program; $200.00 a month (Staff discount).");
        // The lunch stops after this month: the next one's bill is without it.
        await page.GetByLabel("Last month of Hot lunch").SelectOptionAsync(value);
        await PressAsync(page, "Stop Hot lunch");
        await Assertions.Expect(page.GetByTestId("child-billing-status")).ToHaveTextAsync("Stopped: Hot lunch.");
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("$245.00");
        await page.GetByLabel("Month", new() { Exact = true }).SelectOptionAsync(BillingCalendar.Text(month.AddMonths(1)));
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("$200.00");

        // Leo's subsidy comes off his fee, until it is taken back.
        await OpenAsync(page, $"/app/billing/children?month={value}");
        await page.GetByTestId("children-fees").GetByRole(AriaRole.Link, new() { Name = "Leo Okafor" }).ClickAsync();
        await page.GetByLabel("Dollars a month").FillAsync("366");
        await page.GetByLabel("Number on the letter").FillAsync("CC-204");
        await PressAsync(page, "Add the approval");
        await Assertions.Expect(page.GetByTestId("child-billing-status")).ToHaveTextAsync("Added a subsidy of $366.00 a month.");
        await Assertions.Expect(page.GetByTestId("bill-line")).ToHaveTextAsync(["After school $410.00", "Paid by the province: Child Care Subsidy -$366.00"]);
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("$44.00");
        await page.GetByTestId("subsidy").GetByRole(AriaRole.Button).ClickAsync();
        await page.GetByTestId("subsidy").GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("$410.00");
        await Assertions.Expect(page.GetByTestId("subsidy")).ToHaveCountAsync(0);

        // Ivy: another ministry pays the whole fee, so there is no invoice and nothing left to settle.
        await OpenAsync(page, $"/app/billing/children?month={value}");
        await page.GetByTestId("to-settle").GetByRole(AriaRole.Link, new() { Name = "Ivy Chen" }).ClickAsync();
        await page.GetByLabel("Invoice", new() { Exact = true }).SelectOptionAsync("no");
        await page.GetByLabel("Why").FillAsync("Another ministry pays");
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("bill-no-invoice")).ToHaveTextAsync("No invoice: Another ministry pays");
        await page.GetByRole(AriaRole.Link, new() { Name = "← Children's fees" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("children-fees-total")).ToHaveTextAsync("$655.00");
        await Assertions.Expect(page.GetByTestId("to-settle")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("child-fee-lines").First).ToHaveTextAsync("No invoice: Another ministry pays");

        // A last day: she is on this month's list and not on the next one's.
        await page.GetByTestId("children-fees").GetByRole(AriaRole.Link, new() { Name = "Maya Santos" }).ClickAsync();
        await page.GetByLabel("Last day at the centre").FillAsync($"{month:yyyy-MM}-04");
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("child-billing-status")).ToHaveTextAsync($"Recorded from {name}.");
        await OpenAsync(page, $"/app/billing/children?month={BillingCalendar.Text(month.AddMonths(1))}");
        await Assertions.Expect(page.GetByTestId("child-fee-name")).ToHaveTextAsync(["Ivy Chen", "Leo Okafor"]);
        await page.GetByLabel("Month", new() { Exact = true }).SelectOptionAsync(value);
        await Assertions.Expect(page.GetByTestId("child-fee-name")).ToHaveTextAsync(["Ivy Chen", "Leo Okafor", "Maya Santos"]);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Single(await db.ServiceChoices.Where(s => s.OrganisationId == organisation.Id).ToListAsync());
    }

    [Fact]
    public async Task ABillingAdmin_SeesFees_AndNotTheChildsPage()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feesadmin");
        await AddChildrenAsync(organisation);
        await AddPricesAsync(organisation);
        var page = await SignedInAsync(await TestAccounts.CreateAccountAsync(fixture, "fees-admin", Role.BillingAdmin, organisation.Id, null));
        await OpenAsync(page, "/app/billing");
        // The claim's hours come from the children's records, so it isn't theirs.
        await Assertions.Expect(page.GetByTestId("billing-children")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("billing-claim")).ToHaveCountAsync(0);
        await page.GetByTestId("billing-children").ClickAsync();
        await page.GetByTestId("children-fees").GetByRole(AriaRole.Link, new() { Name = "Maya Santos" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("$326.25");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Maya Santos's page" })).ToHaveCountAsync(0);

        // The same page in French.
        await page.GetByTestId("language-choice").ClickAsync();
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await Assertions.Expect(page.GetByTestId("bill-total")).ToHaveTextAsync("326,25 $");
        await OpenAsync(page, "/app/billing/invoices");
        await Assertions.Expect(page.GetByTestId("to-send-summary")).ToHaveTextAsync("2 factures, 736,25 $ en tout.");
    }

    [Fact]
    public async Task AnOntarioOwner_HasNoFees_AndAnEducatorCantOpenThem()
    {
        var ontario = await TestAccounts.CreateOrganisationAsync(fixture, "Feesontario");
        var page = await SignedInAsync(ontario.OwnerEmail);
        await OpenAsync(page, "/app/billing");
        await Assertions.Expect(page.GetByTestId("billing-fees")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("billing-children")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("billing-invoices")).ToHaveCountAsync(0);
        await OpenAsync(page, "/app/billing/fees");
        await Assertions.Expect(page.GetByTestId("fees-no-centres")).ToHaveTextAsync("There is no Alberta centre whose fees you set.");
        await OpenAsync(page, "/app/billing/children");
        await Assertions.Expect(page.GetByTestId("children-fees-no-centres")).ToHaveTextAsync("There is no Alberta centre whose fees you set.");
        await OpenAsync(page, $"/app/billing/children/{Guid.NewGuid()}");
        await Assertions.Expect(page.GetByTestId("child-billing-none")).ToHaveTextAsync("This child isn't at an Alberta centre whose fees you set.");
        await OpenAsync(page, "/app/billing/invoices");
        await Assertions.Expect(page.GetByTestId("invoices-no-centres")).ToHaveTextAsync("There is no Alberta centre whose families you bill.");
        await OpenAsync(page, "/app/billing/charges");
        await Assertions.Expect(page.GetByTestId("charges-no-centres")).ToHaveTextAsync("There is no Alberta centre whose families you bill.");
        await OpenAsync(page, "/app/billing/payments");
        await Assertions.Expect(page.GetByTestId("payments-no-centres")).ToHaveTextAsync("There is no Alberta centre whose families you bill.");
        await OpenAsync(page, $"/app/billing/payments/{Guid.NewGuid()}");
        await Assertions.Expect(page.GetByTestId("account-none")).ToHaveTextAsync("This isn't somebody a centre of yours bills.");

        var educator = await SignedInAsync(await TestAccounts.CreateAccountAsync(fixture, "fees-educator", Role.Educator, ontario.Id, ontario.CentreId));
        foreach (var path in new[] { "/app/billing/fees", "/app/billing/children", "/app/billing/invoices", "/app/billing/charges", "/app/billing/payments" })
        {
            await educator.GotoAsync(WebUrl(path));
            Assert.StartsWith(WebUrl("/app/not-allowed"), educator.Url, StringComparison.Ordinal);
        }
    }

    /// <summary>Makes the centre one in Calgary with three children: Maya full time, one after school, and one without a usual week.</summary>
    private async Task<Child> AddChildrenAsync(TestOrganisation organisation)
    {
        var (now, started) = (DateTimeOffset.UtcNow, Now().ThisMonth.AddMonths(-6));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        (centre.Province, centre.TimeZoneId) = (Provinces.Alberta, Calgary.Id);
        await db.SaveChangesAsync();
        Room RoomOf(string name, AgeGroup group)
        {
            var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = name, AgeGroup = group, LicensedCapacity = 12, CreatedAtUtc = now };
            db.Add(room);
            return room;
        }
        Child ChildOf(string first, string last, string parent, Room room)
        {
            var child = new Child
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = last,
                DateOfBirth = started.AddMonths(-20), StartDate = started, CreatedAtUtc = now,
            };
            var contact = new Contact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = $"{parent} {last}", Email = $"{parent.ToLowerInvariant()}@example.test", CreatedAtUtc = now,
            };
            db.AddRange(child, contact, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id, Relationship = "Parent", IsGuardian = true,
                Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
            });
            return child;
        }
        var (foxes, club) = (RoomOf("Foxes", AgeGroup.DayCare19MonthsTo2Years), RoomOf("Club", AgeGroup.OutOfSchoolCare));
        var maya = ChildOf("Maya", "Santos", "Ana", foxes);
        ChildOf("Leo", "Okafor", "Ada", club);
        ChildOf("Ivy", "Chen", "Bo", foxes);
        var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, StartsOn = started, RecordedAtUtc = now, RecordedByName = "Olive Owner" };
        foreach (var day in Enumerable.Range(1, 5))
        {
            week.Set((DayOfWeek)day, (new TimeOnly(8, 0), new TimeOnly(17, 0)));
        }
        db.Add(week);
        await db.SaveChangesAsync();
        return maya;
    }

    /// <summary>The province's most for full-time care, after-school care and a hot lunch, from this month, and services charged each time.</summary>
    private async Task AddPricesAsync(TestOrganisation organisation, params (FeeKind Kind, string? Name, decimal Amount)[] eachTime)
    {
        var now = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        foreach (var (kind, name, amount) in new (FeeKind, string?, decimal)[] { (FeeKind.FullTime, null, 326.25m), (FeeKind.OutOfSchool, "After school", 410), (FeeKind.Meals, "Hot lunch", 45) }.Concat(eachTime))
        {
            var fee = new CentreFee
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Kind = kind, Name = name, IsEachTime = eachTime.Any(e => e.Name == name),
                RecordedAtUtc = now, RecordedByName = "Olive Owner",
            };
            db.AddRange(fee, new FeePrice
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, FeeId = fee.Id, StartsOn = Now().ThisMonth, Amount = amount, RecordedAtUtc = now, RecordedByName = "Olive Owner",
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task AddFeeAsync(IPage page, string kind, string name, string amount)
    {
        await page.Locator("#fee-kind").SelectOptionAsync(kind);
        await page.GetByLabel("Name on the invoice").FillAsync(name);
        await page.Locator("#fee-amount").FillAsync(amount);
        await PressAsync(page, "Add");
        await Assertions.Expect(page.GetByTestId("fees-status")).ToContainTextAsync($"Added: {name}, ");
    }

    private static Task PressAsync(IPage page, string button) => page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();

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

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
