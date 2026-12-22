using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Demo = Alaga.Data.Demo.CalgaryDemoData;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 10: a fresh development database has the demo centre in Calgary with a month of
/// attendance behind it. Starting again adds nothing, and starting weeks later adds the days since,
/// without touching a day someone used.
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
        foreach (var day in OpenDays(made.AddDays(1), later).Where(d => d != used))
        {
            Assert.Equal(Demo.AttendanceOn(day, made).Select(e => e.Id).Order(), await EventsOnAsync(db, day));
            Assert.Equal(Demo.PunchesOn(day, made).Count(), await PunchesOnAsync(db, day));
        }
        Assert.Empty(await EventsOnAsync(db, later));

        // The schedule reaches the end of the week after, each week planned once.
        var lastFriday = Demo.Monday(later).AddDays(11);
        var planned = (await db.StaffShifts.Where(s => s.CentreId == Demo.CentreId && s.Day > made && s.Day <= lastFriday).Select(s => s.Day).ToListAsync()).GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        Assert.All(OpenDays(made.AddDays(1), lastFriday.AddDays(1)), d => Assert.Equal(Demo.Shifts.Count, planned.GetValueOrDefault(d)));
        Assert.False(await db.StaffShifts.AnyAsync(s => s.CentreId == Demo.CentreId && s.Day > lastFriday));
        await transaction.RollbackAsync();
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
