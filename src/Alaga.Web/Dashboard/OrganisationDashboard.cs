using Alaga.Data;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Billing;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Dashboard;

/// <summary>One centre's line on the organisation dashboard.</summary>
/// <param name="Balance">What its families owe, or null in a province where Alaga makes no invoices yet.</param>
/// <param name="CanOpenPayments">Whether the person may see who owes it: a regional manager has no billing.</param>
public sealed record CentreOverview(
    Guid CentreId, string Name, DateOnly Today, DateOnly MonthStart,
    int Enrolled, int StartingLater, int LicensedPlaces,
    RatioCompliance Ratio, int StaffChecks, int InspectionGaps,
    CentreBalance? Balance, bool CanOpenPayments)
{
    /// <summary>"12 of 15 places", or "No rooms yet".</summary>
    public string PlacesText => LicensedPlaces == 0
        ? Alaga.Ratios.Localization.Words.Of("{0} enrolled, no rooms yet", Enrolled)
        : Alaga.Ratios.Localization.Words.Of("{0} of {1} places ({2}%)", Enrolled, LicensedPlaces, (int)Math.Round(100.0 * Enrolled / LicensedPlaces));
}

/// <summary>
/// The organisation dashboard (Milestone 4.3, task 2): each centre the person manages, side by
/// side. Enrollment: children who have started, against the rooms' licensed places, and those
/// still to start. Ratios: this month to now, from the attendance kept (<see cref="RatioHistory"/>).
/// Staff checks missing or expired today, and everything the inspection dashboard finds in the 30
/// days to today. Balances: what the families of an Alberta centre owe today; Ontario's come with its
/// invoicing (Milestone 2.2). Nothing is stored.
/// </summary>
public sealed class OrganisationDashboardService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, InspectionService inspection)
{
    public const string Path = "/app/overview";

    public async Task<IReadOnlyList<CentreOverview>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var now = time.GetUtcNow();
        var lines = new List<CentreOverview>();
        foreach (var centre in centres)
        {
            var zone = CentreTime.Zone(centre.TimeZoneId);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            var monthStart = new DateOnly(today.Year, today.Month, 1);

            var children = await db.Children.AsNoTracking().Where(c => c.CentreId == centre.Id)
                .Select(c => new { c.Id, c.DateOfBirth, c.StartDate }).ToListAsync(cancellationToken);
            var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centre.Id).ToListAsync(cancellationToken);
            var enrolled = children.Count(c => c.StartDate is not { } start || start <= today);

            var ratio = await RatioAsync(db, centre, rooms, children.ToDictionary(c => c.Id, c => c.DateOfBirth), zone, monthStart, today, now, cancellationToken);
            var gaps = await inspection.DashboardAsync(centre.Id, InspectionRules.DefaultFrom(today), today, cancellationToken);
            lines.Add(new CentreOverview(
                centre.Id, centre.Name, today, monthStart,
                enrolled, children.Count - enrolled, rooms.Sum(r => r.LicensedCapacity),
                ratio, gaps is null ? 0 : gaps.Credentials.Sum(c => c.Flagged.Count) + gaps.Staffing.Count, gaps?.Count ?? 0,
                BillingAccess.AppliesIn(centre.Province) ? await BillingData.BalanceAsync(db, centre.Id, today, cancellationToken) : null,
                BillingAccess.CanOpen(currentUser.User, centre.Id)));
        }
        return lines;
    }

    private static async Task<RatioCompliance> RatioAsync(
        AlagaDbContext db, Data.Entities.Centre centre, List<Data.Entities.Room> rooms, Dictionary<Guid, DateOnly> birthdays, TimeZoneInfo zone,
        DateOnly monthStart, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pack = await db.RulePacks.AsNoTracking()
            .Include(p => p.RatioRules)
            .Where(p => p.Province == centre.Province && p.EffectiveFrom <= today && (p.EffectiveTo == null || p.EffectiveTo >= today))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);
        if (pack is null || rooms.Count == 0)
        {
            return new RatioCompliance(0, 0);
        }
        var fromUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(monthStart.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.CentreId == centre.Id && e.OccurredAtUtc >= fromUtc && e.OccurredAtUtc <= now)
            .Select(e => new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId))
            .ToListAsync(cancellationToken);
        var byDay = events
            .GroupBy(e => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(e.OccurredAtUtc, zone).DateTime))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<AttendanceRecord>)g.ToList());
        // Only staff who sign in to rooms: a cook or other staff member never counts toward a ratio
        // (as on the classroom tablet).
        var staff = await db.Staff.AsNoTracking().Where(s => s.CentreId == centre.Id && s.Kind != Data.Entities.StaffKind.Other)
            .ToDictionaryAsync(
                s => s.Id,
                s => new HistoryAdult(s.FullName, ServerClassroomStore.AdultKindOf(s.Kind), Data.Entities.StaffQualifications.IsQualified(s.Qualification)),
                cancellationToken);
        var historyRooms = rooms
            .Select(r => new HistoryRoom(r.Id, r.Name, r.AgeGroup, r.LicensedCapacity,
                r.RestPeriodStartsAt is { } start && r.RestPeriodMinutes is { } minutes ? new RestPeriod(start, minutes) : null))
            .ToList();
        var days = Enumerable.Range(0, today.DayNumber - monthStart.DayNumber + 1).Select(monthStart.AddDays);
        var rules = GuardRuleBook.ToGuardRules(pack, pack.RatioRules);
        return RatioHistory.Check(
            days, day => byDay.GetValueOrDefault(day) ?? [], historyRooms, birthdays, staff,
            new ProgramDay(centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours), zone, rules, now,
            rules.ReducedRatios == ReducedRatios.RestOnly ? await NapsAsync(db, centre.Id, fromUtc, cancellationToken) : null);
    }

    /// <summary>
    /// The naps logged at a centre since a day, as their corrections left them, by child. An entry
    /// that corrects another is read whatever its kind: it may have taken a nap out.
    /// </summary>
    private static async Task<ILookup<Guid, ReportEntryRecord>> NapsAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset fromUtc, CancellationToken cancellationToken)
    {
        var entries = await db.ReportEntries.AsNoTracking()
            .Where(e => e.CentreId == centreId && e.OccurredAtUtc >= fromUtc && (e.Kind == ReportEntryKind.Nap || e.ReplacesEntryId != null))
            .ToListAsync(cancellationToken);
        return DailyReport.Current(entries.Select(e => e.ToRecord()))
            .Where(e => e.Kind == ReportEntryKind.Nap)
            .ToLookup(e => e.ChildId);
    }
}
