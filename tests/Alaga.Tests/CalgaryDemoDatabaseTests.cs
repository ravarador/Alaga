using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Billing;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Billing = Alaga.Data.Demo.CalgaryDemoBilling;
using Demo = Alaga.Data.Demo.CalgaryDemoData;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, tasks 10 and 17: a fresh development database has the demo centre in Calgary with a month
/// of attendance behind it, and two months of invoices. Starting again adds nothing, and starting later adds
/// the days and the invoices since, without touching a day or a price list someone made.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class CalgaryDemoDatabaseTests(AspireAppFixture fixture)
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>The services the migration service seeds with, at a time of the test's choosing.</summary>
    private async Task<ServiceProvider> CreateServicesAsync(TimeProvider time)
    {
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(time)
            .AddAlagaIdentitySchema()
            .AddSingleton<ITenantContext>(new FixedTenantContext(TenantScope.System))
            .AddSingleton<IAuditActor>(FixedAuditActor.System)
            .AddDbContext<AlagaDbContext>(options => options.UseSqlServer(connectionString))
            .AddScoped<DemoDataSeeder>();
        services.AddIdentityCore<AlagaUser>().AddEntityFrameworkStores<AlagaDbContext>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task FreshStart_HasTheCalgaryCentre_ItsLogins_AndAMonthOfAttendance()
    {
        await using var services = await CreateServicesAsync(TimeProvider.System);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var centre = await db.Centres.Include(c => c.Organisation).SingleAsync(c => c.Id == Demo.CentreId);
        Assert.Equal((Demo.OrganisationId, Demo.OrganisationName, Demo.CentreName), (centre.OrganisationId, centre.Organisation.Name, centre.Name));
        Assert.Equal((Provinces.Alberta, "America/Edmonton", (TimeOnly?)new TimeOnly(7, 0), (TimeOnly?)new TimeOnly(18, 0)), (centre.Province, centre.TimeZoneId, centre.OpensAt, centre.ClosesAt));
        Assert.False(string.IsNullOrWhiteSpace(centre.WaitlistPolicy));
        // Parents check their children in and out themselves here, and at the Ontario centre staff do (gaps in the plan, task 3).
        Assert.True(centre.ParentsCheckIn);
        Assert.False((await db.Centres.SingleAsync(c => c.Id == DemoData.CentreId)).ParentsCheckIn);

        var users = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        foreach (var login in Demo.Logins)
        {
            var user = await users.FindByEmailAsync(login.Email);
            Assert.NotNull(user);
            Assert.True(await users.CheckPasswordAsync(user, DemoData.Password), login.Email);
            var assignment = Assert.Single(await db.RoleAssignments.Where(r => r.UserId == user.Id).ToListAsync());
            Assert.Equal((login.Role, Demo.OrganisationId, login.WholeOrganisation ? null : (Guid?)Demo.CentreId), (assignment.Role, assignment.OrganisationId, assignment.CentreId));
        }
        // The demo parent is Poppy's guardian, so Poppy is on their own page.
        var parent = await users.FindByEmailAsync(Demo.Logins.Single(l => l.Role == Role.Parent).Email);
        var link = Assert.Single(await db.ChildContacts.Where(c => c.Contact.UserId == parent!.Id).ToListAsync());
        Assert.Equal((Demo.Poppy.Id, true), (link.ChildId, link.IsGuardian));

        Assert.Equal(Demo.Rooms.Count, await db.Rooms.CountAsync(r => r.CentreId == Demo.CentreId));
        Assert.Equal(Demo.Children.Count, await db.Children.CountAsync(c => c.CentreId == Demo.CentreId));
        var foxes = await db.Rooms.SingleAsync(r => r.Id == Demo.Foxes.Id);
        Assert.Equal((AgeGroup.DayCare19MonthsTo2Years, (TimeOnly?)new TimeOnly(12, 30), (int?)120), (foxes.AgeGroup, foxes.RestPeriodStartsAt, foxes.RestPeriodMinutes));

        // Every PIN opens a tablet, and is stored hashed.
        var hasher = new PasswordHasher<StaffMember>();
        foreach (var member in await db.Staff.Where(s => s.CentreId == Demo.CentreId).ToListAsync())
        {
            var pin = Demo.Staff.Single(s => s.Id == member.Id).Pin;
            Assert.Equal(pin is null, member.PinHash is null);
            Assert.True(pin is null || hasher.VerifyHashedPassword(member, member.PinHash!, pin) != PasswordVerificationResult.Failed, member.FullName);
        }

        // Each open day from the first of last month to the day before it was made has exactly the demo's events, punches and report.
        var made = MadeOn(centre);
        foreach (var day in OpenDays(FirstOfLastMonth(made), made))
        {
            Assert.Equal(Demo.AttendanceOn(day, made).Select(e => e.Id).Order(), await EventsOnAsync(db, day));
            Assert.Equal(Demo.PunchesOn(day, made).Count(), await PunchesOnAsync(db, day));
        }
        var reports = OpenDays(FirstOfLastMonth(made), made).Count(d => Demo.ReportOn(d, made).Any());
        Assert.InRange(reports, 15, 45);
        Assert.Equal(reports, await db.ReportSends.CountAsync(s => s.ChildId == Demo.Poppy.Id && s.IsScheduled && s.Date >= FirstOfLastMonth(made) && s.Date < made));

        // Two children come before school and after it, and leave for school in between as their parents allowed (tasks 18 and 19).
        var twice = await db.ChildSchedules.Where(s => s.OrganisationId == Demo.OrganisationId && s.MondayReturns != null).Select(s => s.ChildId).ToListAsync();
        Assert.Equal(Demo.Children.Where(c => c.BeforeSchool).Select(c => c.Id).Order(), twice.Order());
        Assert.Equal(Demo.Permissions.Select(p => p.Id).Order(), (await db.LeavingPermissions.Where(p => p.CentreId == Demo.CentreId).Select(p => p.Id).ToListAsync()).Order());

        // What two families said about the week after: the demo parent's is their own, so they can take it back (gaps in the plan, task 2).
        var said = (await db.AttendanceNotices.Where(n => n.CentreId == Demo.CentreId).ToListAsync()).ToDictionary(n => n.Id);
        var away = said[Demo.Notices.Single(n => n.Child == Demo.Nina).Id];
        Assert.Equal((DayOfWeek.Monday, DayOfWeek.Friday, null), (away.FirstDay.DayOfWeek, away.LastDay.DayOfWeek, away.RecordedByUserId));
        Assert.InRange(away.FirstDay, made, made.AddDays(7));
        var pickup = said[Demo.Notices.Single(n => n.Child == Demo.Poppy).Id];
        Assert.Equal((away.FirstDay.AddDays(2), "Annika Berg", parent!.Id), (pickup.FirstDay, pickup.PersonName, pickup.RecordedByUserId));

        // The playground with its consents, and a walk to the library about which the demo parent hasn't answered yet (gaps in the plan, task 5).
        var outings = (await db.Outings.Include(o => o.Rooms).Where(o => o.CentreId == Demo.CentreId).ToListAsync()).ToDictionary(o => o.Kind);
        Assert.Equal(Demo.Playground(made).Plan, outings[OutingKind.Regular].ToPlan());
        Assert.Equal(3, outings[OutingKind.Regular].Rooms.Count);
        Assert.InRange(outings[OutingKind.OneDay].Day!.Value, made.AddDays(7), made.AddDays(10));
        var answered = await db.OutingConsents.Where(c => c.ChildId == Demo.Poppy.Id).Select(c => new { c.OutingId, c.MayGo, c.SignedByName }).ToListAsync();
        Assert.Equal([new { OutingId = Demo.Playground(made).Id, MayGo = true, SignedByName = "Calgary Parent" }], answered);

        // Anika's plan, which her mother signed and everyone but Sophie has read, with an EpiPen to replace soon (gaps in the plan, task 6).
        var plan = await db.IndividualPlans.SingleAsync(p => p.ChildId == Demo.Anika.Id);
        Assert.Equal(Demo.AnikaPlan, plan.ToContent());
        Assert.Equal(Demo.Anika.Guardian.Name, (await db.IndividualPlanAgreements.SingleAsync(a => a.PlanId == plan.Id)).SignedByName);
        var haveRead = await db.IndividualPlanReadings.Where(r => r.PlanId == plan.Id).Select(r => r.StaffMemberId).ToListAsync();
        Assert.Equal([Demo.Sophie.Id], Demo.Staff.Select(s => s.Id).Except(haveRead));

        // For last month's claim: the staff's wages, and a meeting its director added by hand.
        var wages = Demo.Wages.Select(w => w.Id).ToList();
        Assert.Equal(Demo.Wages.Count, await db.StaffWages.CountAsync(w => wages.Contains(w.Id)));
        var meeting = await db.ClaimHours.SingleAsync(h => h.Id == Demo.TalaMeetingId);
        Assert.Equal((FirstOfLastMonth(made), Demo.Tala.Id, Demo.TalaMeetingMinutes), (meeting.Month, meeting.StaffMemberId, meeting.Minutes));
    }

    [Fact]
    public async Task StartingAgain_AddsNothing()
    {
        await using var services = await CreateServicesAsync(TimeProvider.System);
        // Once more first, in case it has turned midnight in Calgary since the app started.
        await SeedAsync(services);
        var before = await RowsAsync(services);

        await SeedAsync(services);

        Assert.Equal(before, await RowsAsync(services));
        Assert.True(before["AttendanceEvents"] > 1000, $"Only {before["AttendanceEvents"]} attendance events.");
        Assert.True(before.Count(t => t.Value > 0) > 20, $"The demo fills only {before.Count(t => t.Value > 0)} tables.");
    }

    [Fact]
    public async Task StartingWeeksLater_FillsTheDaysSince_AndLeavesADaySomeoneUsed()
    {
        // Everything below is rolled back, so no other test sees a day that hasn't happened.
        await using var services = await CreateServicesAsync(new FixedTime(DateTimeOffset.UtcNow.AddDays(24)));
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var made = MadeOn(await db.Centres.SingleAsync(c => c.Id == Demo.CentreId));
        var later = CentreTime.DayAt(DateTimeOffset.UtcNow.AddDays(24), Demo.TimeZoneId);
        var used = Demo.OpenFrom(made.AddDays(5));
        // The day its calendar has it closed for training (gaps in the plan, task 7).
        var closed = Demo.Calendar(made).Single(e => e.Kind == CalendarKind.Closed).FirstDay;
        var checkedIn = new AttendanceEvent
        {
            Id = Guid.NewGuid(), OrganisationId = Demo.OrganisationId, CentreId = Demo.CentreId, Kind = AttendanceKind.ChildCheckedIn, ChildId = Demo.Poppy.Id,
            RoomId = Demo.Foxes.Id, OccurredAtUtc = At(used, new(8, 3)), ReceivedAtUtc = At(used, new(8, 3)),
        };
        db.AttendanceEvents.Add(checkedIn);
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();

        Assert.Equal([checkedIn.Id], await EventsOnAsync(db, used));
        Assert.Equal(0, await PunchesOnAsync(db, used));
        foreach (var day in OpenDays(made.AddDays(1), later).Where(d => d != used && d != closed))
        {
            Assert.Equal(Demo.AttendanceOn(day, made).Select(e => e.Id).Order(), await EventsOnAsync(db, day));
            Assert.Equal(Demo.PunchesOn(day, made).Count(), await PunchesOnAsync(db, day));
        }
        Assert.Empty(await EventsOnAsync(db, later));
        Assert.Empty(await EventsOnAsync(db, closed));
        Assert.Equal(0, await PunchesOnAsync(db, closed));

        // The schedule reaches the end of the week after, each week planned once.
        var lastFriday = Demo.Monday(later).AddDays(11);
        var planned = (await db.StaffShifts.Where(s => s.CentreId == Demo.CentreId && s.Day > made && s.Day <= lastFriday).Select(s => s.Day).ToListAsync()).GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        Assert.All(OpenDays(made.AddDays(1), lastFriday.AddDays(1)), d => Assert.Equal(d == closed ? 0 : Demo.Shifts.Count, planned.GetValueOrDefault(d)));
        Assert.False(await db.StaffShifts.AnyAsync(s => s.CentreId == Demo.CentreId && s.Day > lastFriday));

        // The walk to the library is over, so there is another one to come.
        var walks = await db.Outings.Where(o => o.CentreId == Demo.CentreId && o.Kind == OutingKind.OneDay).Select(o => o.Day).ToListAsync();
        Assert.Equal(2, walks.Count);
        Assert.Equal(Demo.Library(later).Plan.Day, walks.Max());
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ACentreFromBeforeParentsCheckedIn_LetsThem_UnlessSomeoneTurnedItOff()
    {
        // Gaps in the plan, task 3. Everything below is rolled back.
        await using var services = await CreateServicesAsync(TimeProvider.System);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        async Task<bool> StartedAgainAsync()
        {
            db.ChangeTracker.Clear();
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
            return await db.Centres.Where(c => c.Id == Demo.CentreId).Select(c => c.ParentsCheckIn).SingleAsync();
        }

        // As the migration leaves a centre that was there before: off, and never turned on or off.
        await db.Centres.Where(c => c.Id == Demo.CentreId).ExecuteUpdateAsync(c => c.SetProperty(x => x.ParentsCheckIn, false));
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE [AuditLog] DISABLE TRIGGER ALL; DELETE FROM [AuditLog] WHERE [EntityType] = 'Centre' AND [EntityId] = {0} AND [Changes] LIKE '%ParentsCheckIn%';"
            + " ALTER TABLE [AuditLog] ENABLE TRIGGER ALL;",
            Demo.CentreId.ToString());
        Assert.True(await StartedAgainAsync());

        // A director turns it off, and it stays off.
        (await db.Centres.SingleAsync(c => c.Id == Demo.CentreId)).ParentsCheckIn = false;
        await db.SaveChangesAsync();
        Assert.False(await StartedAgainAsync());
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ACentreFromBeforeSecondVisits_GetsThem_UnlessItsWeekHasChangedSince()
    {
        await using var services = await CreateServicesAsync(TimeProvider.System);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // As it was: the afternoon alone in the week recorded, and nothing about leaving. Rolled back below.
        var days = Enum.GetNames<DayOfWeek>();
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE [ChildSchedules] DISABLE TRIGGER ALL; UPDATE [ChildSchedules] SET "
            + string.Join(", ", days.Select(d => $"[{d}Arrives] = [{d}Returns], [{d}Leaves] = [{d}LeavesAgain], [{d}Returns] = NULL, [{d}LeavesAgain] = NULL"))
            + " WHERE [OrganisationId] = {0} AND [MondayReturns] IS NOT NULL; ALTER TABLE [ChildSchedules] ENABLE TRIGGER ALL;"
            + " ALTER TABLE [LeavingPermissions] DISABLE TRIGGER ALL; DELETE FROM [LeavingPermissions] WHERE [OrganisationId] = {0}; ALTER TABLE [LeavingPermissions] ENABLE TRIGGER ALL;",
            Demo.OrganisationId);
        // Someone has tried the form on Zainab's page since.
        var own = new ChildSchedule
        {
            Id = Guid.NewGuid(), OrganisationId = Demo.OrganisationId, ChildId = Demo.Zainab.Id, StartsOn = CentreTime.DayAt(DateTimeOffset.UtcNow, Demo.TimeZoneId),
            RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Calgary Director",
        };
        own.Set(DayOfWeek.Monday, (new(15, 0), new(17, 0)));
        db.ChildSchedules.Add(own);
        await db.SaveChangesAsync();

        for (var start = 0; start < 2; start++)
        {
            db.ChangeTracker.Clear();
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }

        async Task<List<UsualWeekRow>> WeeksAsync(Demo.CalgaryChild child) =>
            [.. (await db.ChildSchedules.AsNoTracking().Where(s => s.ChildId == child.Id).ToListAsync()).Select(ChildScheduleService.RowOf).OrderBy(w => w.RecordedAtUtc)];
        var aidens = await WeeksAsync(Demo.Aiden);
        Assert.Equal(
            ["Monday to Friday, 3:15 PM to 5:20 PM", "Monday to Friday, 7:15 AM to 8:30 AM and 3:15 PM to 5:20 PM"],
            aidens.Select(w => UsualWeekRules.Describe(w.Days)));
        Assert.Equal(["Monday to Friday, 3:20 PM to 5:30 PM", "Monday, 3:00 PM to 5:00 PM"], (await WeeksAsync(Demo.Zainab)).Select(w => UsualWeekRules.Describe(w.Days)));
        Assert.Equal(Demo.Permissions.Count, await db.LeavingPermissions.CountAsync(p => p.CentreId == Demo.CentreId));
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task FreshStart_HasTwoMonthsOfInvoices_AsTheAppMakesThem_AndNextMonthsToSend()
    {
        // Once more first, in case a month has begun in Calgary since the app started.
        await using var services = await CreateServicesAsync(TimeProvider.System);
        await SeedAsync(services);
        var owner = SignedInDatabase.Person(Demo.OrganisationId, Role.Owner, null, "Calgary Owner");
        var (database, user) = (new SignedInDatabase(fixture, owner), new CurrentUser { User = owner });
        var invoices = new InvoiceService(database, user, new DevelopmentOutbox(), new ConfigurationBuilder().Build(), TimeProvider.System, NullLogger<InvoiceService>.Instance);
        var month = ClaimCalendar.MonthOf((await invoices.TodayAsync(Demo.CentreId))!.Value);
        var families = Demo.Children.Count - 1;

        foreach (var gone in new[] { month.AddMonths(-1), month })
        {
            var sheet = (await invoices.MonthAsync(Demo.CentreId, gone))!;
            // The app would make each the same, and finds nothing else to send.
            Assert.Equal((0, families), (sheet.Drafts.Count, sheet.Sent.Count));
            Assert.All(sheet.Sent, s => Assert.Null(s.TotalNow));
            Assert.Equal(["Dylan Price"], sheet.Unbilled.Select(c => c.Name));
            Assert.All(sheet.Sent, s => Assert.Equal((Billing.HowToPay, gone, s.Invoice.PayerName == "Calgary Parent"), (s.Invoice.HowToPay, s.Invoice.DueOn, s.Invoice.EmailedAtUtc is not null)));
        }
        // Another test may have sent one of next month's.
        var next = (await invoices.MonthAsync(Demo.CentreId, month.AddMonths(1)))!;
        Assert.Equal(families, next.Drafts.Count + next.Sent.Count);
        Assert.Equal(2, next.Drafts.Count(d => d.Lines.Any(l => l.Line.Charge is { Note: "Puppet theatre" })));

        var accounts = (await new PaymentService(database, user, TimeProvider.System).SheetAsync(Demo.CentreId))!.Accounts;
        Assert.Equal(
            ["Elisa Conti: 345.00", "Hodan Osman: -10.00", "Kate Fletcher: 171.25"],
            accounts.Where(a => a.Balance != 0 && a.Name != "Calgary Parent").OrderBy(a => a.Name, StringComparer.Ordinal).Select(a => $"{a.Name}: {Money.Field(a.Balance)}"));
    }

    [Fact]
    public async Task StartingMonthsLater_AddsTheInvoicesOfTheTwoMonthsUntilThen()
    {
        // Past the month whose invoices another test sends, and rolled back like the days above.
        var now = DateTimeOffset.UtcNow.AddDays(100);
        await using var services = await CreateServicesAsync(new FixedTime(now));
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var months = new[] { FirstOfLastMonth(CentreTime.DayAt(now, Demo.TimeZoneId)), FirstOfLastMonth(CentreTime.DayAt(now, Demo.TimeZoneId)).AddMonths(1) };
        var before = await db.Invoices.Where(i => i.CentreId == Demo.CentreId).ToListAsync();
        Assert.DoesNotContain(before, i => months.Contains(i.Month));
        var lastNumber = before.Max(i => i.Number);

        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();

        var families = Demo.Children.Count - 1;
        var added = await db.Invoices.Where(i => i.CentreId == Demo.CentreId && i.Number > lastNumber).OrderBy(i => i.Number).ToListAsync();
        Assert.Equal(Enumerable.Range(lastNumber + 1, 2 * families), added.Select(i => i.Number));
        Assert.Equal(months.SelectMany(m => Enumerable.Repeat(m, families)), added.Select(i => i.Month));
        // Everybody paid for those two months in full.
        var from = months[0].AddDays(-5);
        var paid = await db.FamilyPayments.Where(p => p.CentreId == Demo.CentreId && p.PaidOn >= from).ToListAsync();
        Assert.Equal(2 * families, paid.Count);
        Assert.Equal(added.Sum(i => i.Total), paid.Sum(p => p.Amount));
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ACentreFromBeforeInvoices_GetsThem_UnlessItHasAPriceListOfItsOwn()
    {
        await using var services = await CreateServicesAsync(TimeProvider.System);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        Task<int> InvoicesAsync() => db.Invoices.CountAsync(i => i.CentreId == Demo.CentreId);
        async Task SeedAgainAsync()
        {
            db.ChangeTracker.Clear();
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }

        await RemoveBillingAsync(db);
        Assert.Equal(0, await InvoicesAsync());
        await SeedAgainAsync();
        Assert.Equal(2 * (Demo.Children.Count - 1), await InvoicesAsync());
        Assert.Equal(Billing.Fees.Count, await db.CentreFees.CountAsync(f => f.CentreId == Demo.CentreId));
        Assert.Equal(Billing.HowToPay, await db.Centres.Where(c => c.Id == Demo.CentreId).Select(c => c.HowToPay).SingleAsync());

        // Somebody has tried the price list already: theirs stays as it is, and nothing is billed from another.
        await RemoveBillingAsync(db);
        var own = new CentreFee
        {
            Id = Guid.NewGuid(), OrganisationId = Demo.OrganisationId, CentreId = Demo.CentreId, Kind = FeeKind.FullTime, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Calgary Owner",
        };
        db.CentreFees.Add(own);
        await db.SaveChangesAsync();
        await SeedAgainAsync();
        Assert.Equal([own.Id], await db.CentreFees.Where(f => f.CentreId == Demo.CentreId).Select(f => f.Id).ToListAsync());
        Assert.Equal(0, await InvoicesAsync());
        Assert.Null(await db.Centres.Where(c => c.Id == Demo.CentreId).Select(c => c.HowToPay).SingleAsync());
        await transaction.RollbackAsync();
    }

    /// <summary>Takes the demo centre's prices, invoices and payments out, which its tables allow nobody to do. Only in a transaction that is rolled back.</summary>
    private static async Task RemoveBillingAsync(AlagaDbContext db)
    {
        string[] tables = ["InvoiceLines", "Invoices", "FamilyPayments", "ChildCharges", "ChildSubsidies", "ServiceChoices", "ChildBillings", "FeePrices", "CentreFees"];
        foreach (var table in tables)
        {
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER TABLE [{table}] DISABLE TRIGGER ALL; DELETE FROM [{table}] WHERE [OrganisationId] = {{0}}; ALTER TABLE [{table}] ENABLE TRIGGER ALL;", Demo.OrganisationId);
        }
        await db.Centres.Where(c => c.Id == Demo.CentreId).ExecuteUpdateAsync(s => s.SetProperty(c => c.HowToPay, (string?)null));
    }

    private static DateOnly MadeOn(Centre centre) => CentreTime.DayAt(centre.CreatedAtUtc, centre.TimeZoneId);

    private static DateOnly FirstOfLastMonth(DateOnly day) => new DateOnly(day.Year, day.Month, 1).AddMonths(-1);

    /// <summary>The days the centre is open, from one day to the day before another.</summary>
    private static List<DateOnly> OpenDays(DateOnly from, DateOnly until) =>
        Enumerable.Range(0, until.DayNumber - from.DayNumber).Select(from.AddDays).Where(Demo.IsOpen).ToList();

    private static DateTimeOffset At(DateOnly day, TimeOnly time) =>
        new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), CentreTime.Zone(Demo.TimeZoneId)), TimeSpan.Zero);

    private static async Task<List<Guid>> EventsOnAsync(AlagaDbContext db, DateOnly day)
    {
        var (from, until) = (At(day, TimeOnly.MinValue), At(day.AddDays(1), TimeOnly.MinValue));
        return [.. (await db.AttendanceEvents.Where(e => e.CentreId == Demo.CentreId && e.OccurredAtUtc >= from && e.OccurredAtUtc < until).Select(e => e.Id).ToListAsync()).Order()];
    }

    private static Task<int> PunchesOnAsync(AlagaDbContext db, DateOnly day)
    {
        var (from, until) = (At(day, TimeOnly.MinValue), At(day.AddDays(1), TimeOnly.MinValue));
        return db.TimePunches.CountAsync(p => p.CentreId == Demo.CentreId && p.AtUtc >= from && p.AtUtc < until);
    }

    private static async Task SeedAsync(ServiceProvider services)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
    }

    /// <summary>How many rows the Calgary organisation has in each table, its audit log included.</summary>
    private static async Task<SortedDictionary<string, int>> RowsAsync(ServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var rows = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (table, column) in RowLevelSecurity.Tables)
        {
            rows[table] = await db.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS [Value] FROM [{table}] WHERE [{column}] = {{0}}", Demo.OrganisationId).SingleAsync();
        }
        return rows;
    }
}
