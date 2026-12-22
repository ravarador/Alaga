using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Billing;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Schedule;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, tasks 12 and 13, against SQL Server: a Calgary centre's price list within the province's
/// limits, and what each child's family pays in a month. Only the centre's owner, director and billing
/// admins see them, and the database keeps every row as it was recorded.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class BillingDatabaseTests(AspireAppFixture fixture)
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");

    // A Tuesday.
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    private static readonly DateOnly December = new(2026, 12, 1);

    // It has 20 weekdays beside New Year's Day.
    private static readonly DateOnly January = new(2027, 1, 1);

    private static readonly DateOnly February = new(2027, 2, 1);

    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Calgary);

    /// <summary>A clock the test sets, at noon in Calgary on December 22 or another day, that moves a second with each look.</summary>
    private sealed class SteppingTime(DateOnly? day = null) : TimeProvider
    {
        private DateTimeOffset now = At(day ?? Dec22, 12);

        public override DateTimeOffset GetUtcNow() => now += TimeSpan.FromSeconds(1);
    }

    /// <summary>An organisation with two centres in Alberta and one in Ontario, and rooms in the first two.</summary>
    private sealed record Place(Organisation Organisation, Centre Main, Centre West, Centre Toronto, Room Foxes, Room Club, Room Owls)
    {
        public Child Child(string first, string last, Room? room, DateOnly? starts = null, Centre? centre = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = Organisation.Id, CentreId = (centre ?? Main).Id, RoomId = room?.Id, FirstName = first, LastName = last,
            DateOfBirth = new(2024, 5, 1), StartDate = starts ?? new DateOnly(2026, 1, 5), CreatedAtUtc = At(new(2026, 1, 5), 9),
        };

        /// <summary>The same hours on every weekday.</summary>
        public ChildSchedule Week(Child child, int from, int to)
        {
            var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = Organisation.Id, ChildId = child.Id, StartsOn = new(2026, 1, 5), RecordedAtUtc = At(new(2026, 1, 5), 9), RecordedByName = "Olive Owner" };
            foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
            {
                week.Set(day, (new TimeOnly(from, 0), new TimeOnly(to, 0)));
            }
            return week;
        }

        public object[] Contact(Child child, string name, string? email, bool guardian = true, PickupPermission pickup = PickupPermission.MayPickUp)
        {
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = Organisation.Id, FullName = name, Email = email, CreatedAtUtc = At(new(2026, 1, 5), 9) };
            return
            [
                contact,
                new ChildContact
                {
                    Id = Guid.NewGuid(), OrganisationId = Organisation.Id, ChildId = child.Id, ContactId = contact.Id, Relationship = guardian ? "Parent" : "Grandparent",
                    IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = At(new(2026, 1, 5), 9),
                },
            ];
        }

        public AttendanceEvent CheckIn(Child child, Room room, DateOnly day) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = Organisation.Id, CentreId = Main.Id, Kind = AttendanceKind.ChildCheckedIn, ChildId = child.Id, RoomId = room.Id,
            OccurredAtUtc = At(day, 8), ReceivedAtUtc = At(day, 8),
        };

        public ChildMove Move(Child child, Centre from, Centre to, Room room, DateOnly on, bool made) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = Organisation.Id, ChildId = child.Id, FromCentreId = from.Id, ToCentreId = to.Id, ToRoomId = room.Id,
            MovesOn = on, RecordedAtUtc = At(new(2026, 11, 2), 9), RecordedByName = "Olive Owner", MovedAtUtc = made ? At(on, 0) : null,
        };
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = At(new(2026, 1, 5), 9);
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre CentreAt(string part, string province, string zone) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} {part}", Province = province, TimeZoneId = zone, CreatedAtUtc = now,
        };
        Room RoomAt(Centre centre, string called, AgeGroup group) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = called, AgeGroup = group, LicensedCapacity = 12, CreatedAtUtc = now,
        };
        var (main, west) = (CentreAt("main", Provinces.Alberta, Calgary.Id), CentreAt("west", Provinces.Alberta, Calgary.Id));
        var place = new Place(organisation, main, west, CentreAt("Toronto", Provinces.Ontario, "America/Toronto"),
            RoomAt(main, "Foxes", AgeGroup.DayCare19MonthsTo2Years), RoomAt(main, "Club", AgeGroup.OutOfSchoolCare), RoomAt(west, "Owls", AgeGroup.DayCare19MonthsTo2Years));
        await SaveAsync(organisation, place.Main, place.West, place.Toronto, place.Foxes, place.Club, place.Owls);
        return place;
    }

    private async Task SaveAsync(params object[] rows)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private FeeService Fees(ClaimsPrincipal user, TimeProvider? time = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, time ?? new SteppingTime());

    private ChildBillingService Billing(ClaimsPrincipal user, TimeProvider? time = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, time ?? new SteppingTime());

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Main.Id, "Dana Director");

    private static ClaimsPrincipal Bookkeeper(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.BillingAdmin, null, "Bill Books");

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null, "Olive Owner");

    /// <summary>The prices of the tests' main centre: daycare's three, after school, and a hot lunch.</summary>
    private async Task<PriceList> SetPricesAsync(Place place)
    {
        var fees = Fees(Owner(place));
        Assert.Empty(await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.FullTime, new(326.25m, December)));
        Assert.Empty(await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.PartTime, new(230m, December)));
        Assert.Empty(await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.UnderFiftyHours, new(180m, December)));
        Assert.Empty(await fees.AddAsync(place.Main.Id, new(FeeKind.OutOfSchool, "After school", false, new(410m, December))));
        Assert.Empty(await fees.AddAsync(place.Main.Id, new(FeeKind.Meals, "Hot lunch", false, new(45m, December))));
        return (await fees.PricesAsync(place.Main.Id))!.List;
    }

    [Fact]
    public async Task ThePriceList_KeepsEachPriceFromItsMonth_WithinTheProvincesLimits()
    {
        var place = await SavedPlaceAsync("Fees listed");
        var clock = new SteppingTime();
        var fees = Fees(Bookkeeper(place), clock);
        var empty = (await fees.PricesAsync(place.Main.Id))!;
        Assert.Equal((Dec22, true, 326.25m), (empty.Today, empty.HasGrant, empty.ProvinceRule!.FullTimeLimit));
        Assert.Empty(empty.List.Fees);

        Assert.Equal(["The province's limit is $326.25 a month."], await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.FullTime, new(326.26m, December)));
        Assert.Empty(await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.FullTime, new(300m, December)));
        Assert.Empty(await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.FullTime, new(326.25m, February)));
        // Under 50 hours the province sets no limit.
        Assert.Empty(await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.UnderFiftyHours, new(400m, December)));
        Assert.Empty(await fees.AddAsync(place.Main.Id, new(FeeKind.Meals, " Hot lunch ", false, new(45m, December))));
        Assert.Empty(await fees.AddAsync(place.Main.Id, new(FeeKind.FieldTrips, "Zoo trip", true, new(22.50m, December))));
        Assert.Equal(["Hot lunch is on the price list already."], await fees.AddAsync(place.Main.Id, new(FeeKind.Meals, "Hot lunch", false, new(50m, December))));
        // Care is always by the month, whatever is asked.
        Assert.Empty(await fees.AddAsync(place.Main.Id, new(FeeKind.OutOfSchool, "After school", true, new(410m, December))));

        var list = (await fees.PricesAsync(place.Main.Id))!.List;
        Assert.Equal(
            [(FeeKind.FullTime, null, false), (FeeKind.UnderFiftyHours, null, false), (FeeKind.OutOfSchool, "After school", false), (FeeKind.FieldTrips, "Zoo trip", true), (FeeKind.Meals, "Hot lunch", false)],
            list.Fees.Select(f => (f.Kind, f.Name, f.IsEachTime)));
        var full = list.Fees[0];
        Assert.Equal((300m, 300m, 326.25m), (full.PriceIn(December)!.Amount, full.PriceIn(January)!.Amount, full.PriceIn(February)!.Amount));
        Assert.Equal("Bill Books", full.Prices[0].RecordedByName);

        // A new price for a line of the centre's own, then its end and its return.
        var lunch = list.Fees.Single(f => f.Name == "Hot lunch");
        Assert.Empty(await fees.RecordPriceAsync(place.Main.Id, lunch.Id, new(48m, January)));
        Assert.Empty(await fees.SetLastMonthAsync(place.Main.Id, lunch.Id, January));
        lunch = (await fees.PricesAsync(place.Main.Id))!.List.Find(lunch.Id)!;
        Assert.Equal((45m, 48m, true, false), (lunch.PriceIn(December)!.Amount, lunch.PriceIn(January)!.Amount, lunch.IsOfferedIn(January), lunch.IsOfferedIn(February)));
        Assert.Empty(await fees.SetLastMonthAsync(place.Main.Id, lunch.Id, null));
        Assert.True((await fees.PricesAsync(place.Main.Id))!.List.Find(lunch.Id)!.IsOfferedIn(February));
        Assert.Equal(["Choose the last month it is charged."], await fees.SetLastMonthAsync(place.Main.Id, lunch.Id, new(2030, 1, 1)));
        // Daycare's three stay, and a line of one centre isn't another's.
        Assert.Equal([FeeService.FeeNotFound], await fees.SetLastMonthAsync(place.Main.Id, full.Id, January));
        Assert.Equal([FeeService.FeeNotFound], await fees.RecordPriceAsync(place.West.Id, lunch.Id, new(1m, January)));

        // Without the grant the limits don't bind; with it again, a price over them can't be recorded, and no bill is made at one.
        await fees.SetGrantAsync(place.Main.Id, hasGrant: false);
        Assert.Null((await fees.PricesAsync(place.Main.Id))!.List.Rule);
        Assert.Empty(await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.PartTime, new(500m, December)));
        await fees.SetGrantAsync(place.Main.Id, hasGrant: true);
        Assert.Equal(["The province's limit is $230.00 a month."], await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.PartTime, new(500m, December)));

        var log = new AuditLogReader(new SignedInDatabase(fixture, Director(place)), new CurrentUser { User = Director(place) });
        var lines = (await log.PageAsync(null)).Lines.Select(l => string.Join(" | ", l.Details.Prepend(l.Summary))).ToList();
        Assert.Contains("Added to the price list: Full time: 100 hours a month or more", lines);
        Assert.Contains("Price recorded: Full time: 100 hours a month or more | $326.25 from February 2027", lines);
        Assert.Contains("Added to the price list: Zoo trip | Kind: Field trips | Charged each time", lines);
        Assert.Contains("Ended on the price list: Hot lunch | Last month: January 2027", lines);
        Assert.Contains("Back on the price list: Hot lunch", lines);
        Assert.Contains(lines, l => l.EndsWith("| No agreement for the province's grant: no → yes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TwoPeopleSettingTheSameFeeAtOnce_BothPricesAreKept_OnOneLine()
    {
        var place = await SavedPlaceAsync("Fees raced");
        var (olive, bill) = (Fees(Owner(place)), Fees(Bookkeeper(place)));

        var results = await Task.WhenAll(
            olive.RecordHourlyFeeAsync(place.Main.Id, FeeKind.FullTime, new(310m, December)),
            bill.RecordHourlyFeeAsync(place.Main.Id, FeeKind.FullTime, new(320m, December)));

        Assert.All(results, Assert.Empty);
        var fee = Assert.Single((await olive.PricesAsync(place.Main.Id))!.List.Fees);
        Assert.Equal([310m, 320m], fee.Prices.Select(p => p.Amount).Order());
    }

    [Fact]
    public async Task AMonth_HasTheChildrenWhoAreThere_AndWhoComeOrLeaveInIt()
    {
        var place = await SavedPlaceAsync("Fees month");
        await SetPricesAsync(place);
        var maya = place.Child("Maya", "Santos", place.Foxes);
        var (omar, uma) = (place.Child("Omar", "Farah", null), place.Child("Uma", "Shah", place.Foxes, starts: new(2027, 1, 11)));
        // Leo has moved west; Ida will come from there on January 18; Noor leaves for the west on January 11.
        var (leo, ida, noor) = (place.Child("Leo", "Tran", place.Owls, centre: place.West), place.Child("Ida", "Novak", place.Owls, centre: place.West), place.Child("Noor", "Aziz", place.Foxes));
        // Zoe's family has gone: her last day was recorded, and she was taken out of her room, which her last check-in still tells.
        var zoe = place.Child("Zoe", "Marsh", null);
        await SaveAsync(
        [
            maya, omar, uma, leo, ida, noor, zoe, place.Week(maya, 8, 17), place.Week(uma, 8, 17), place.Week(ida, 8, 17), place.Week(noor, 8, 17), place.Week(zoe, 8, 17),
            place.Move(leo, place.Main, place.West, place.Owls, new(2026, 11, 16), made: true), place.Move(ida, place.West, place.Main, place.Foxes, new(2027, 1, 18), made: false),
            place.Move(noor, place.Main, place.West, place.Owls, new(2027, 1, 11), made: false),
            place.CheckIn(zoe, place.Club, new(2026, 8, 20)), place.CheckIn(zoe, place.Foxes, new(2026, 12, 18)),
            .. place.Contact(maya, "Ana Santos", "ana@example.test"), .. place.Contact(zoe, "Mia Marsh", null),
        ]);
        var billing = Billing(Director(place));
        Assert.Empty(await billing.RecordAsync(place.Main.Id, zoe.Id, new(December, null, null, null, false, null, new(2027, 1, 15))));

        async Task<List<string>> BillsAsync(DateOnly month) =>
            [.. (await billing.MonthAsync(place.Main.Id, month))!.Bills.Select(b => $"{b.Name} {(b.UsualMinutes ?? 0) / 60}")];

        // In January: ten days of Zoe's (the 1st is a holiday), Ida's from the 18th, Noor's until the 10th, Uma's from the 11th.
        Assert.Equal(["Ida Novak 90", "Maya Santos 180", "Noor Aziz 45", "Uma Shah 135", "Zoe Marsh 90"], await BillsAsync(January));
        Assert.Equal(["Maya Santos 198", "Noor Aziz 198", "Zoe Marsh 198"], await BillsAsync(December));
        Assert.Equal(["Ida Novak 171", "Maya Santos 171", "Uma Shah 171"], await BillsAsync(February));

        var january = (await billing.MonthAsync(place.Main.Id, January))!;
        Assert.Null(january.LimitsEndOn);
        var (mayas, zoes, idas) = (january.Bills[1], january.Bills[4], january.Bills[0]);
        Assert.Equal((326.25m, "Ana Santos", 230m), (mayas.Total, mayas.Payer!.Name, zoes.Total));
        Assert.Empty(mayas.Problems);
        Assert.Equal(["No parent or guardian on file to send it to."], idas.Problems);
        // The province has set its limits until March 31.
        Assert.Equal(new DateOnly(2027, 3, 31), (await billing.MonthAsync(place.Main.Id, new(2027, 4, 1)))!.LimitsEndOn);

        // A child who isn't there that month has a page, and no bill.
        Assert.Equal("Not at this centre in February 2027.", (await billing.ChildAsync(place.Main.Id, zoe.Id, February))!.Bill.WhyNoInvoice);
        Assert.Null(await billing.ChildAsync(place.Main.Id, Guid.NewGuid(), January));
    }

    [Fact]
    public async Task ALastDay_AlsoEndsTheChildOnTheMonthlyClaim()
    {
        var place = await SavedPlaceAsync("Fees leaving");
        var (maya, leo) = (place.Child("Maya", "Santos", null), place.Child("Leo", "Tran", null));
        await SaveAsync([maya, leo, place.Week(maya, 8, 17), place.CheckIn(maya, place.Foxes, new(2026, 11, 10)), place.CheckIn(maya, place.Foxes, new(2026, 12, 8))]);
        var user = Director(place);
        var (database, current, clock) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SteppingTime());
        var claims = new ClaimService(database, current, new TimesheetService(database, current, clock), clock);
        // Without one, all of December counts for her, and Leo, who has no room and never came that month, isn't on it.
        Assert.Equal(("Maya Santos", 22 * 9 * 60), (await claims.SheetAsync(place.Main.Id, December))!.Children.Select(c => (c.Name, c.UsualMinutes)).Single());

        // Hers was December 9, seven days of nine hours, and his December 4: the centre tells the province about both.
        Assert.Empty(await Billing(user).RecordAsync(place.Main.Id, maya.Id, new(December, null, null, null, false, null, new(2026, 12, 9))));
        Assert.Empty(await Billing(user).RecordAsync(place.Main.Id, leo.Id, new(December, null, null, null, false, null, new(2026, 12, 4))));

        var lines = (await claims.SheetAsync(place.Main.Id, December))!.Children;
        Assert.Equal([("Maya Santos", 63 * 60), ("Leo Tran", null)], lines.Select(c => (c.Name, c.UsualMinutes)));
        Assert.Contains("Left on December 9, 2026: for this month, register them for 50 to 99 hours.", lines[0].Notes.Select(n => n.Text));
        // All of November counts: 20 weekdays beside Remembrance Day.
        Assert.Equal(20 * 9 * 60, Assert.Single((await claims.SheetAsync(place.Main.Id, new(2026, 11, 1)))!.Children).UsualMinutes);
    }

    [Fact]
    public async Task WhoPaysAndWhichFee_ChangeFromAMonth_AndEarlierMonthsStay()
    {
        var place = await SavedPlaceAsync("Fees changed");
        var list = await SetPricesAsync(place);
        var maya = place.Child("Maya", "Santos", place.Foxes);
        var (ana, rui, rosa) = (place.Contact(maya, "Ana Santos", "ana@example.test"), place.Contact(maya, "Rui Santos", "rui@example.test", pickup: PickupPermission.MayNotPickUp),
            place.Contact(maya, "Rosa Lima", null, guardian: false));
        await SaveAsync([maya, place.Week(maya, 8, 17), .. ana, .. rui, .. rosa]);
        var billing = Billing(Director(place));
        async Task<ChildBill> BillAsync(DateOnly month) => (await billing.ChildAsync(place.Main.Id, maya.Id, month))!.Bill;

        // The grandmother pays from January, with a lower fee.
        var grandmother = ((Contact)rosa[0]).Id;
        var input = new BillingInput(January, grandmother, null, 200m, false, " Staff discount ", null);
        Assert.Equal(["Enter why they pay another amount."], await billing.RecordAsync(place.Main.Id, maya.Id, input with { Reason = null }));
        Assert.Equal(["The province's limit is $326.25 a month."], await billing.RecordAsync(place.Main.Id, maya.Id, input with { OwnAmount = 400 }));
        // On the part-time fee the limit is that fee's.
        var partTime = list.Fees.Single(f => f.Kind == FeeKind.PartTime).Id;
        Assert.Equal(["The province's limit is $230.00 a month."], await billing.RecordAsync(place.Main.Id, maya.Id, input with { FeeId = partTime, OwnAmount = 300 }));
        Assert.Equal(["Choose who pays from the people on the child's record."], await billing.RecordAsync(place.Main.Id, maya.Id, input with { PayerContactId = Guid.NewGuid() }));
        Assert.Empty(await billing.RecordAsync(place.Main.Id, maya.Id, input));

        Assert.Equal((326.25m, "Ana Santos"), ((await BillAsync(December)).Total, (await BillAsync(December)).Payer!.Name));
        Assert.Equal((200m, "Rosa Lima"), ((await BillAsync(January)).Total, (await BillAsync(February)).Payer!.Name));
        var sheet = (await billing.ChildAsync(place.Main.Id, maya.Id, January))!;
        Assert.Equal(("Staff discount", "Dana Director"), (Assert.Single(sheet.History).Reason, sheet.History[0].RecordedByName));

        // From February no invoice at all; the amount goes with it.
        Assert.Empty(await billing.RecordAsync(place.Main.Id, maya.Id, input with { StartsOn = February, NoInvoice = true, Reason = "Another ministry pays" }));
        Assert.Equal("Another ministry pays", (await BillAsync(February)).WhyNoInvoice);
        Assert.Equal(200m, (await BillAsync(January)).Total);

        // Whoever pays is kept on file when they are taken off the child's record, and the next bill asks who pays.
        var children = new ChildrenService(
            new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        await children.RemoveContactAsync(((ChildContact)rosa[1]).Id);
        await children.RemoveContactAsync(((ChildContact)rui[1]).Id);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Equal(["Ana Santos", "Rosa Lima"], await db.Contacts.OrderBy(c => c.FullName).Select(c => c.FullName).ToListAsync());
        }
        Assert.Equal(["Whoever paid for them was taken off their record. Choose who pays."], (await BillAsync(January)).Problems);

        // The activity log says so, without the amount.
        var log = new AuditLogReader(new SignedInDatabase(fixture, Director(place)), new CurrentUser { User = Director(place) });
        var lines = (await log.PageAsync(null)).Lines.Select(l => string.Join(" | ", l.Details.Prepend(l.Summary))).ToList();
        Assert.Contains("Billing recorded: Maya Santos | From: January 2027 | Paid by: Rosa Lima | Pays another amount than the price list's | Reason: Staff discount", lines);
        Assert.Contains("Billing recorded: Maya Santos | From: February 2027 | No invoice | Paid by: Rosa Lima | Reason: Another ministry pays", lines);
    }

    [Fact]
    public async Task ServicesAndASubsidy_AreOnTheBill_ForTheirMonths()
    {
        var place = await SavedPlaceAsync("Fees extras");
        var list = await SetPricesAsync(place);
        var leo = place.Child("Leo", "Okafor", place.Club);
        var ada = place.Contact(leo, "Ada Okafor", "ada@example.test");
        await SaveAsync([leo, .. ada]);
        var parent = ((Contact)ada[0]).Id;
        var billing = Billing(Bookkeeper(place));
        async Task<decimal> TotalAsync(DateOnly month) => (await billing.ChildAsync(place.Main.Id, leo.Id, month))!.Bill.Total;
        var lunch = list.Fees.Single(f => f.Name == "Hot lunch").Id;

        Assert.Equal(410m, await TotalAsync(January));
        Assert.Empty(await billing.ChooseServiceAsync(place.Main.Id, leo.Id, new(lunch, January, parent, Dec22)));
        Assert.Equal(["They have Hot lunch already."], await billing.ChooseServiceAsync(place.Main.Id, leo.Id, new(lunch, February, parent, Dec22)));
        Assert.Empty(await billing.RecordSubsidyAsync(place.Main.Id, leo.Id, new(January, new(2027, 6, 1), 366m, " CC-204 ")));
        Assert.Equal((410m, 89m, 89m), (await TotalAsync(December), await TotalAsync(January), await TotalAsync(February)));

        var sheet = (await billing.ChildAsync(place.Main.Id, leo.Id, January))!;
        var (service, subsidy) = (Assert.Single(sheet.Services), Assert.Single(sheet.Subsidies));
        Assert.Equal(("Ada Okafor", Dec22, "Bill Books", "CC-204"), (service.AgreedByName, service.AgreedOn, service.RecordedByName, subsidy.Reference));

        // Stopped after January, once; the subsidy taken back, once.
        Assert.Equal(["Choose the last month it is charged."], await billing.StopServiceAsync(place.Main.Id, service.Id, null));
        Assert.Empty(await billing.StopServiceAsync(place.Main.Id, service.Id, January));
        Assert.Equal([ChildBillingService.EntryNotFound], await billing.StopServiceAsync(place.Main.Id, service.Id, February));
        Assert.Empty(await billing.TakeBackSubsidyAsync(place.Main.Id, leo.Id, subsidy.Id));
        Assert.Equal([ChildBillingService.EntryNotFound], await billing.TakeBackSubsidyAsync(place.Main.Id, leo.Id, subsidy.Id));
        Assert.Equal((455m, 410m), (await TotalAsync(January), await TotalAsync(February)));
        // Chosen again later: from the month after the last one charged.
        Assert.Equal(["They have Hot lunch until January 2027 already."], await billing.ChooseServiceAsync(place.Main.Id, leo.Id, new(lunch, January, parent, Dec22)));
        Assert.Empty(await billing.ChooseServiceAsync(place.Main.Id, leo.Id, new(lunch, February, parent, Dec22)));
        Assert.Equal(455m, await TotalAsync(February));

        var log = new AuditLogReader(new SignedInDatabase(fixture, Director(place)), new CurrentUser { User = Director(place) });
        var lines = (await log.PageAsync(null)).Lines.Select(l => string.Join(" | ", l.Details.Prepend(l.Summary))).ToList();
        Assert.Contains("Optional service chosen: Leo Okafor | Hot lunch | From: January 2027 | Agreed to by Ada Okafor on December 22, 2026", lines);
        Assert.Contains("Optional service stopped: Leo Okafor | Hot lunch | Last month: January 2027", lines);
        Assert.Contains("Subsidy recorded: Leo Okafor | For: January 2027 to June 2027 | Number: CC-204", lines);
        Assert.Contains("Subsidy taken back: Leo Okafor", lines);
        Assert.DoesNotContain(lines, l => l.Contains("366", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ABillingAdmin_IsNotToldWhoMayNotPickAChildUp()
    {
        var place = await SavedPlaceAsync("Fees custody");
        var maya = place.Child("Maya", "Santos", place.Foxes);
        var rui = place.Contact(maya, "Rui Santos", "rui@example.test", pickup: PickupPermission.MayNotPickUp);
        await SaveAsync([maya, place.Week(maya, 8, 17), .. place.Contact(maya, "Ana Santos", null), .. rui]);
        await SetPricesAsync(place);
        var barred = ((Contact)rui[0]).Id;
        async Task<ChildBillingSheet> SheetAsync(ClaimsPrincipal user) => (await Billing(user).ChildAsync(place.Main.Id, maya.Id, January))!;

        // He has the email, and the invoice still goes to the parent who may be given her.
        var (directors, bookkeepers) = (await SheetAsync(Director(place)), await SheetAsync(Bookkeeper(place)));
        Assert.Equal(["Ana Santos", "Rui Santos"], directors.People.Select(p => p.Name));
        Assert.Equal(["Ana Santos"], bookkeepers.People.Select(p => p.Name));
        Assert.Equal((true, "Ana Santos", false, "Ana Santos"), (directors.CanSeeChild, directors.Bill.Payer!.Name, bookkeepers.CanSeeChild, bookkeepers.Bill.Payer!.Name));
        var input = new BillingInput(January, barred, null, null, false, null, null);
        Assert.Equal(["Choose who pays from the people on the child's record."], await Billing(Bookkeeper(place)).RecordAsync(place.Main.Id, maya.Id, input));

        // The director can choose him, for example under a court order. Then the billing admin sees who pays.
        Assert.Empty(await Billing(Director(place)).RecordAsync(place.Main.Id, maya.Id, input));
        Assert.Equal("Rui Santos", (await SheetAsync(Bookkeeper(place))).Bill.Payer!.Name);
    }

    [Fact]
    public async Task OnlyTheCentresOwnerDirectorAndBillingAdmins_OpenIt_AndOntariosCentresHaveNone()
    {
        var place = await SavedPlaceAsync("Fees guarded");
        var other = await SavedPlaceAsync("Fees elsewhere");
        var list = await SetPricesAsync(place);
        var maya = place.Child("Maya", "Santos", place.Foxes);
        var ana = place.Contact(maya, "Ana Santos", "ana@example.test");
        await SaveAsync([maya, place.Week(maya, 8, 17), .. ana]);
        var lunch = list.Fees.Single(f => f.Name == "Hot lunch").Id;
        var director = Billing(Director(place));
        Assert.Empty(await director.ChooseServiceAsync(place.Main.Id, maya.Id, new(lunch, January, ((Contact)ana[0]).Id, Dec22)));
        Assert.Empty(await director.RecordSubsidyAsync(place.Main.Id, maya.Id, new(January, January, 100m, null)));
        var sheet = (await director.ChildAsync(place.Main.Id, maya.Id, January))!;
        var none = new BillingInput(January, null, null, null, false, null, null);

        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.RegionalManager, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Parent, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var (fees, billing) = (Fees(user), Billing(user));
            Assert.DoesNotContain(place.Main.Id, (await fees.CentresAsync()).Concat(await billing.CentresAsync()).Select(c => c.Id));
            Assert.Null(await fees.PricesAsync(place.Main.Id));
            Assert.Equal([BillingAccess.CentreNotFound], await fees.RecordHourlyFeeAsync(place.Main.Id, FeeKind.FullTime, new(1m, January)));
            Assert.Equal([BillingAccess.CentreNotFound], await fees.RecordPriceAsync(place.Main.Id, lunch, new(1m, January)));
            Assert.Equal([BillingAccess.CentreNotFound], await fees.AddAsync(place.Main.Id, new(FeeKind.Meals, "Snack", false, new(1m, January))));
            Assert.Equal([FeeService.FeeNotFound], await fees.SetLastMonthAsync(place.Main.Id, lunch, January));
            await fees.SetGrantAsync(place.Main.Id, hasGrant: false);
            Assert.Null(await billing.TodayAsync(place.Main.Id));
            Assert.Null(await billing.MonthAsync(place.Main.Id, January));
            Assert.Null(await billing.ChildAsync(place.Main.Id, maya.Id, January));
            Assert.Equal([BillingAccess.CentreNotFound], await billing.RecordAsync(place.Main.Id, maya.Id, none));
            Assert.Equal([BillingAccess.CentreNotFound], await billing.ChooseServiceAsync(place.Main.Id, maya.Id, new(lunch, January, null, Dec22)));
            Assert.Equal([ChildBillingService.EntryNotFound], await billing.StopServiceAsync(place.Main.Id, sheet.Services[0].Id, January));
            Assert.Equal([BillingAccess.CentreNotFound], await billing.RecordSubsidyAsync(place.Main.Id, maya.Id, new(January, January, 1m, null)));
            Assert.Equal([ChildBillingService.EntryNotFound], await billing.TakeBackSubsidyAsync(place.Main.Id, maya.Id, sheet.Subsidies[0].Id));
        }

        // The owner has both Alberta centres and never Ontario's, and can't reach one centre's child or entries through the other.
        var owner = Billing(Owner(place));
        Assert.Equal([place.Main.Id, place.West.Id], (await owner.CentresAsync()).Select(c => c.Id));
        Assert.Null(await owner.MonthAsync(place.Toronto.Id, January));
        Assert.Null(await Fees(Owner(place)).PricesAsync(place.Toronto.Id));
        Assert.Null(await owner.ChildAsync(place.West.Id, maya.Id, January));
        Assert.Equal([ChildBillingService.ChildNotFound], await owner.RecordAsync(place.West.Id, maya.Id, none));
        Assert.Equal([ChildBillingService.ChildNotFound], await owner.RecordSubsidyAsync(place.West.Id, maya.Id, new(January, January, 1m, null)));
        Assert.Equal([ChildBillingService.EntryNotFound], await owner.StopServiceAsync(place.West.Id, sheet.Services[0].Id, January));
        Assert.Equal([ChildBillingService.EntryNotFound], await owner.TakeBackSubsidyAsync(place.West.Id, maya.Id, sheet.Subsidies[0].Id));
        var kept = (await director.ChildAsync(place.Main.Id, maya.Id, January))!;
        Assert.Equal((326.25m, null, 0), (kept.Prices.LimitOf(FeeKind.FullTime), kept.Services[0].LastMonth, kept.History.Count));
    }

    [Fact]
    public async Task TheDatabase_KeepsEachRowInItsOrganisation_AndAsItWasRecorded()
    {
        var place = await SavedPlaceAsync("Fees kept");
        var other = await SavedPlaceAsync("Fees outsider");
        var maya = place.Child("Maya", "Santos", place.Foxes);
        await SaveAsync(maya);
        CentreFee Fee(FeeKind kind = FeeKind.Meals, string? name = "Lunch") => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, Kind = kind, Name = name, RecordedAtUtc = At(Dec22, 9), RecordedByName = "Dana",
        };
        var fee = Fee();
        FeePrice Price(DateOnly? startsOn = null, decimal amount = 45) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, FeeId = fee.Id, StartsOn = startsOn ?? January, Amount = amount, RecordedAtUtc = At(Dec22, 9), RecordedByName = "Dana",
        };
        ChildBilling Row(decimal? own = null, bool none = false, string? reason = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, ChildId = maya.Id, StartsOn = January, OwnAmount = own, NoInvoice = none, Reason = reason,
            RecordedAtUtc = At(Dec22, 9), RecordedByName = "Dana",
        };
        ServiceChoice Service(string agreedBy = "Ana") => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = maya.Id, FeeId = fee.Id, FirstMonth = January, AgreedByName = agreedBy, AgreedOn = Dec22,
            RecordedAtUtc = At(Dec22, 9), RecordedByName = "Dana",
        };
        ChildSubsidy Subsidy(DateOnly? last = null, decimal amount = 366) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = maya.Id, FirstMonth = January, LastMonth = last ?? January, Amount = amount,
            RecordedAtUtc = At(Dec22, 9), RecordedByName = "Dana",
        };
        var (price, billing, service, subsidy) = (Price(), Row(), Service(), Subsidy());
        await SaveAsync(fee, price, billing, service, subsidy);

        // Another organisation finds none of them, whatever it asks for, and can't add to this one's.
        await using (var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id)))
        {
            Assert.Equal((0, 0, 0, 0, 0), (await outsider.CentreFees.CountAsync(), await outsider.FeePrices.CountAsync(), await outsider.ChildBillings.CountAsync(), await outsider.ServiceChoices.CountAsync(), await outsider.ChildSubsidies.CountAsync()));
            foreach (var table in new[] { "CentreFees", "FeePrices", "ChildBillings", "ServiceChoices", "ChildSubsidies" })
            {
                Assert.Equal(0, (await outsider.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS [Value] FROM [{table}]").ToListAsync()).Single());
            }
        }
        foreach (object row in new object[] { Fee(name: "Snack"), Price(), Row(), Service(), Subsidy() })
        {
            await using var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
            outsider.Add(row);
            await Assert.ThrowsAsync<TenantViolationException>(() => outsider.SaveChangesAsync());
        }

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        async Task RefusedAsync(string sql, Guid id) => Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, id))).Number);
        // A price and how a child is billed stay as they were; a line of the list can only end, and begin again.
        await RefusedAsync("UPDATE FeePrices SET Amount = 1 WHERE Id = {0}", price.Id);
        await RefusedAsync("DELETE FROM FeePrices WHERE Id = {0}", price.Id);
        await RefusedAsync("UPDATE ChildBillings SET NoInvoice = 0 WHERE Id = {0}", billing.Id);
        await RefusedAsync("DELETE FROM ChildBillings WHERE Id = {0}", billing.Id);
        await RefusedAsync("UPDATE CentreFees SET Name = 'Supper' WHERE Id = {0}", fee.Id);
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE CentreFees SET LastMonth = '2027-02-01' WHERE Id = {0}", fee.Id));
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE CentreFees SET LastMonth = NULL WHERE Id = {0}", fee.Id));
        // A service is stopped once, and a subsidy taken back once.
        await RefusedAsync("UPDATE ServiceChoices SET AgreedByName = 'Nobody' WHERE Id = {0}", service.Id);
        await RefusedAsync("DELETE FROM ServiceChoices WHERE Id = {0}", service.Id);
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE ServiceChoices SET LastMonth = '2027-02-01', StoppedAtUtc = SYSUTCDATETIME(), StoppedByName = 'Dana' WHERE Id = {0}", service.Id));
        await RefusedAsync("UPDATE ServiceChoices SET LastMonth = '2027-06-01' WHERE Id = {0}", service.Id);
        await RefusedAsync("UPDATE ChildSubsidies SET Amount = 1 WHERE Id = {0}", subsidy.Id);
        await RefusedAsync("DELETE FROM ChildSubsidies WHERE Id = {0}", subsidy.Id);
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE ChildSubsidies SET TakenBackAtUtc = SYSUTCDATETIME(), TakenBackByName = 'Dana' WHERE Id = {0}", subsidy.Id));
        await RefusedAsync("UPDATE ChildSubsidies SET TakenBackAtUtc = NULL, TakenBackByName = NULL WHERE Id = {0}", subsidy.Id);

        // Rows that make no sense: daycare's fee with a name, a service without one, care charged each time, a price from mid-month,
        // over the most or below nothing, less than the fee or no invoice without a reason, a subsidy that ends before it starts or of nothing.
        var eachTime = Fee(FeeKind.OutOfSchool, "Club");
        eachTime.IsEachTime = true;
        foreach (object row in new object[]
        {
            Fee(FeeKind.FullTime, "Full"), Fee(FeeKind.Meals, null), Fee(FeeKind.Meals, ""), eachTime, Price(new(2027, 1, 15)), Price(amount: 5000.01m), Price(amount: -1),
            Row(own: 100), Row(none: true), Row(own: -1, reason: "Less"), Service(agreedBy: ""), Subsidy(last: December), Subsidy(amount: 0),
        })
        {
            await using var fresh = await fixture.OpenDatabaseAsync(TenantScope.System);
            fresh.Add(row);
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => fresh.SaveChangesAsync());
            Assert.Equal(547, Assert.IsType<SqlException>(refused.InnerException).Number);
        }
        // Daycare's fee is on a centre's list once, and a service on a child's once at a time.
        await SaveAsync(Fee(FeeKind.FullTime, null), Service());
        foreach (object row in new object[] { Fee(FeeKind.FullTime, null), Service() })
        {
            await using var fresh = await fixture.OpenDatabaseAsync(TenantScope.System);
            fresh.Add(row);
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => fresh.SaveChangesAsync());
            Assert.Equal(2601, Assert.IsType<SqlException>(refused.InnerException).Number);
        }
    }

    [Fact]
    public async Task TheProvincesLimits_AreInTheDatabase()
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.None);
        var rule = await db.ParentFeeRules.SingleAsync(r => r.Province == Provinces.Alberta);

        Assert.Equal((AlbertaFeeRules.Agreement2026.Id, new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), 326.25m, 230m, 100m),
            (rule.Id, rule.EffectiveFrom, rule.EffectiveTo, rule.FullTimeLimit, rule.PartTimeLimit, rule.PreschoolReduction));
    }
}
