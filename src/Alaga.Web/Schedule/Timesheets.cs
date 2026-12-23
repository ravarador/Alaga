using System.Globalization;
using System.Text;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Alaga.Web.Planner;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Schedule;

/// <summary>
/// A punch as the timesheet counts it: one from the tablet, or one a correction added; voided when
/// a correction says it shouldn't count. <paramref name="Note"/> is the correction's reason.
/// </summary>
public sealed record SheetPunch(Guid Id, TimePunchKind Kind, DateTimeOffset AtUtc, bool Added, bool Voided, string? Note);

/// <summary>Time on the clock that counts: a clock in, the clock out that ended it, and the breaks between.</summary>
public sealed record WorkedStretch(DateTimeOffset InUtc, DateTimeOffset OutUtc, IReadOnlyList<(DateTimeOffset FromUtc, DateTimeOffset ToUtc)> Breaks);

/// <summary>
/// A staff member's day on the timesheet: the first clock in and last clock out, the unpaid break,
/// the minutes worked (breaks taken off) and scheduled, whether a correction counts in it, and what
/// doesn't add up.
/// </summary>
public sealed record TimesheetDay(
    DateOnly Day, DateTimeOffset? FirstIn, DateTimeOffset? LastOut, int BreakMinutes, int WorkedMinutes, int ScheduledMinutes,
    bool Corrected, IReadOnlyList<string> Problems)
{
    /// <summary>What <see cref="WorkedMinutes"/> adds up, for a reader who needs to know when it was (the monthly claim).</summary>
    public IReadOnlyList<WorkedStretch> Stretches { get; init; } = [];
}

/// <summary>A staff member's pay period: each day worked or scheduled, and every punch, voided ones too.</summary>
public sealed record TimesheetStaff(Guid Id, string FullName, IReadOnlyList<TimesheetDay> Days, IReadOnlyList<SheetPunch> Punches)
{
    public int WorkedMinutes => Days.Sum(d => d.WorkedMinutes);

    public int ScheduledMinutes => Days.Sum(d => d.ScheduledMinutes);

    public int ProblemCount => Days.Sum(d => d.Problems.Count);
}

/// <summary>A centre's timesheets for a pay period, from one local day to another.</summary>
public sealed record Timesheet(
    Guid CentreId, string CentreName, string TimeZoneId, DateOnly From, DateOnly To, DateOnly Today, IReadOnlyList<TimesheetStaff> Staff);

/// <summary>A missed punch to add: its kind, local day and time, and why.</summary>
public sealed record AddPunchInput(TimePunchKind? Kind, DateOnly? Day, TimeOnly? At, string? Reason);

/// <summary>The rules for timesheets (Milestone 3.4, task 6).</summary>
public static class TimesheetRules
{
    /// <summary>The longest pay period, so a monthly one fits.</summary>
    public const int MaxDays = 31;

    /// <summary>The two weeks, Monday to Sunday, before the week <paramref name="today"/> is in.</summary>
    public static (DateOnly From, DateOnly To) DefaultPeriod(DateOnly today)
    {
        var monday = PlannerRules.MondayOf(today);
        return (monday.AddDays(-14), monday.AddDays(-1));
    }

    /// <summary>What is wrong with a pay period, or nothing.</summary>
    public static IReadOnlyList<string> CheckPeriod(DateOnly? from, DateOnly? to)
    {
        if (from is not { } first || to is not { } last)
        {
            return [Words.Of("Choose the first and last day of the pay period.")];
        }
        if (last < first)
        {
            return [Words.Of("The last day can't be before the first.")];
        }
        return last.DayNumber - first.DayNumber + 1 > MaxDays ? [Words.Of("Choose a pay period of {0} days or fewer.", MaxDays)] : [];
    }

    /// <summary>What is wrong with a punch to add, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> CheckAdd(AddPunchInput input, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Kind is null)
        {
            problems.Add(Words.Of("Choose what to add."));
        }
        if (input.Day is not { } day || input.At is not { } at)
        {
            problems.Add(Words.Of("Choose the day and time."));
        }
        else if (UtcOf(day, at, zone) > now)
        {
            problems.Add(Words.Of("A punch can't be in the future."));
        }
        if (string.IsNullOrWhiteSpace(input.Reason))
        {
            problems.Add(Words.Of("Say why."));
        }
        else if (input.Reason.Trim().Length > TimePunchCorrection.MaxReasonLength)
        {
            problems.Add(Words.Of("Keep the reason to {0} characters.", TimePunchCorrection.MaxReasonLength));
        }
        return problems;
    }

    /// <summary>
    /// A local day and time at the centre, in UTC. A time skipped when clocks go forward is read
    /// as the hour after; a time that happens twice when they go back, as the first.
    /// </summary>
    public static DateTimeOffset UtcOf(DateOnly day, TimeOnly at, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = day.ToDateTime(at, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public static DateOnly LocalDay(DateTimeOffset utc, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, zone).DateTime);

    /// <summary>"7:02 AM" at the centre ("7 h 02" in French).</summary>
    public static string Time(DateTimeOffset utc, TimeZoneInfo zone) =>
        Dates.Format(TimeZoneInfo.ConvertTime(utc, zone), "h:mm tt");

    // The CSV's columns, days, hours and times keep one form whatever the reader's language, so
    // payroll software reads every file the same way (Milestone 4.4); the notes follow the reader.
    private static string CsvTime(DateTimeOffset utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(utc, zone).ToString("h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>Hours as payroll takes them: "7.50".</summary>
    public static string DecimalHours(int minutes) => (minutes / 60m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The punches with the corrections applied: added ones in, voided ones marked.</summary>
    public static IReadOnlyList<SheetPunch> Apply(IEnumerable<PunchRow> punches, IEnumerable<TimePunchCorrection> corrections)
    {
        var all = corrections.ToList();
        var voids = all.Where(c => c.VoidsPunchId is not null).GroupBy(c => c.VoidsPunchId!.Value).ToDictionary(g => g.Key, g => g.First().Reason);
        return punches.Select(p => new SheetPunch(p.Id, p.Kind, p.AtUtc, Added: false, voids.ContainsKey(p.Id), voids.GetValueOrDefault(p.Id)))
            .Concat(all.Where(c => c is { Kind: not null, AtUtc: not null })
                .Select(c => new SheetPunch(c.Id, c.Kind!.Value, c.AtUtc!.Value, Added: true, voids.ContainsKey(c.Id), voids.GetValueOrDefault(c.Id) ?? c.Reason)))
            .OrderBy(p => p.AtUtc)
            .ToList();
    }

    /// <summary>
    /// Each day's hours from the punches that count, oldest first: a clock in to the next clock out
    /// is worked, less the breaks between; it counts on the day it began. A stretch with no clock
    /// out isn't counted, and is named, as is a punch out of turn.
    /// </summary>
    public static IReadOnlyList<TimesheetDay> Days(
        IReadOnlyList<SheetPunch> punches, IReadOnlyDictionary<DateOnly, int> scheduled, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(punches);
        ArgumentNullException.ThrowIfNull(scheduled);
        var days = new SortedDictionary<DateOnly, DayTotals>();
        DayTotals Day(DateTimeOffset at)
        {
            var day = LocalDay(at, zone);
            if (!days.TryGetValue(day, out var totals))
            {
                days[day] = totals = new DayTotals();
            }
            return totals;
        }
        string T(DateTimeOffset at) => Time(at, zone);

        DateTimeOffset? clockedIn = null;
        DateTimeOffset? onBreak = null;
        var breakMinutes = 0;
        var breaks = new List<(DateTimeOffset FromUtc, DateTimeOffset ToUtc)>();
        var corrected = false;
        // A voided punch doesn't count, but its day says it was corrected.
        foreach (var voided in punches.Where(p => p.Voided))
        {
            Day(voided.AtUtc).MarkCorrected();
        }
        foreach (var punch in punches.Where(p => !p.Voided).OrderBy(p => p.AtUtc))
        {
            switch (punch.Kind)
            {
                case TimePunchKind.ClockIn:
                    if (clockedIn is { } open)
                    {
                        Day(open).Unclosed(open, T(open), corrected);
                    }
                    clockedIn = punch.AtUtc;
                    onBreak = null;
                    breakMinutes = 0;
                    breaks = [];
                    corrected = punch.Added;
                    break;
                case TimePunchKind.BreakStart when clockedIn is null:
                    Day(punch.AtUtc).Problems.Add(Words.Of("Break started at {0} without clocking in.", T(punch.AtUtc)));
                    break;
                case TimePunchKind.BreakStart when onBreak is not null:
                    Day(clockedIn!.Value).Problems.Add(Words.Of("Break started at {0} while already on a break.", T(punch.AtUtc)));
                    break;
                case TimePunchKind.BreakStart:
                    onBreak = punch.AtUtc;
                    corrected |= punch.Added;
                    break;
                case TimePunchKind.BreakEnd when clockedIn is null || onBreak is null:
                    Day(punch.AtUtc).Problems.Add(Words.Of("Break ended at {0} without starting one.", T(punch.AtUtc)));
                    break;
                case TimePunchKind.BreakEnd:
                    breakMinutes += Minutes(onBreak!.Value, punch.AtUtc);
                    breaks.Add((onBreak.Value, punch.AtUtc));
                    onBreak = null;
                    corrected |= punch.Added;
                    break;
                case TimePunchKind.ClockOut when clockedIn is null:
                    Day(punch.AtUtc).Problems.Add(Words.Of("Clocked out at {0} without clocking in.", T(punch.AtUtc)));
                    break;
                default:
                    var totals = Day(clockedIn!.Value);
                    if (onBreak is { } breakStarted)
                    {
                        breakMinutes += Minutes(breakStarted, punch.AtUtc);
                        breaks.Add((breakStarted, punch.AtUtc));
                        totals.Problems.Add(Words.Of("Clocked out at {0} during a break: the break counts until then.", T(punch.AtUtc)));
                    }
                    totals.Worked(new WorkedStretch(clockedIn.Value, punch.AtUtc, breaks), breakMinutes, corrected || punch.Added);
                    clockedIn = null;
                    onBreak = null;
                    breakMinutes = 0;
                    breaks = [];
                    corrected = false;
                    break;
            }
        }
        if (clockedIn is { } still)
        {
            if (LocalDay(still, zone) == LocalDay(now, zone))
            {
                Day(still).StillIn(still, T(still), corrected);
            }
            else
            {
                Day(still).Unclosed(still, T(still), corrected);
            }
        }
        foreach (var day in scheduled.Keys.Where(d => !days.ContainsKey(d)))
        {
            days[day] = new DayTotals();
        }
        return days
            .Select(d => new TimesheetDay(d.Key, d.Value.FirstIn, d.Value.LastOut, d.Value.BreakMinutes, d.Value.WorkedMinutes,
                scheduled.GetValueOrDefault(d.Key), d.Value.Corrected, d.Value.Problems) { Stretches = d.Value.Stretches })
            .ToList();
    }

    /// <summary>
    /// The pay period as CSV for payroll, a row per staff member and day, as UTF-8 text. Hours are
    /// decimal; times are local at the centre.
    /// </summary>
    public static string Csv(Timesheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var zone = CentreTime.Zone(sheet.TimeZoneId);
        var text = new StringBuilder();
        text.Append("Staff member,Day,Scheduled hours,Hours worked,First clock in,Last clock out,Unpaid break (minutes),Corrected,Notes\r\n");
        foreach (var member in sheet.Staff)
        {
            foreach (var day in member.Days.Where(d => d.Day >= sheet.From && d.Day <= sheet.To))
            {
                text.AppendJoin(',',
                    Cell(member.FullName),
                    day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DecimalHours(day.ScheduledMinutes),
                    DecimalHours(day.WorkedMinutes),
                    day.FirstIn is { } firstIn ? Cell(CsvTime(firstIn, zone)) : "",
                    day.LastOut is { } lastOut ? Cell(CsvTime(lastOut, zone)) : "",
                    day.BreakMinutes.ToString(CultureInfo.InvariantCulture),
                    day.Corrected ? "Yes" : "No",
                    Cell(string.Join(" ", day.Problems)));
                text.Append("\r\n");
            }
        }
        return text.ToString();
    }

    /// <summary>"timesheets-sunrise-main-street-2026-11-23-to-2026-12-06.csv".</summary>
    public static string FileName(Timesheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return $"timesheets-{InFileName(sheet.CentreName)}{sheet.From:yyyy-MM-dd}-to-{sheet.To:yyyy-MM-dd}.csv";
    }

    /// <summary>A centre's name as a part of a file's name, with a dash after it: "sunrise-main-street-". Nothing when it has no plain letter.</summary>
    internal static string InFileName(string centreName)
    {
        var slug = new string(centreName.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }
        slug = slug.Trim('-');
        return slug.Length > 0 ? slug + "-" : "";
    }

    /// <summary>
    /// A CSV cell: quoted when it holds a comma, quote or line break (RFC 4180), and with a leading
    /// apostrophe when it starts like a formula, so a spreadsheet shows it as text (OWASP, "CSV Injection").
    /// </summary>
    internal static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static int Minutes(DateTimeOffset from, DateTimeOffset to) => Math.Max(0, (int)Math.Floor((to - from).TotalMinutes));

    private sealed class DayTotals
    {
        public DateTimeOffset? FirstIn { get; private set; }

        public DateTimeOffset? LastOut { get; private set; }

        public int BreakMinutes { get; private set; }

        public int WorkedMinutes { get; private set; }

        public bool Corrected { get; private set; }

        public List<string> Problems { get; } = [];

        public List<WorkedStretch> Stretches { get; } = [];

        public void Worked(WorkedStretch stretch, int breakMinutes, bool corrected)
        {
            In(stretch.InUtc, corrected);
            LastOut = LastOut is { } last && last > stretch.OutUtc ? last : stretch.OutUtc;
            BreakMinutes += breakMinutes;
            WorkedMinutes += Math.Max(0, Minutes(stretch.InUtc, stretch.OutUtc) - breakMinutes);
            Stretches.Add(stretch);
        }

        public void Unclosed(DateTimeOffset clockedIn, string time, bool corrected)
        {
            In(clockedIn, corrected);
            Problems.Add(Words.Of("Clocked in at {0} with no clock out: not counted.", time));
        }

        public void StillIn(DateTimeOffset clockedIn, string time, bool corrected)
        {
            In(clockedIn, corrected);
            Problems.Add(Words.Of("Still clocked in since {0}: not counted yet.", time));
        }

        public void MarkCorrected() => Corrected = true;

        private void In(DateTimeOffset clockedIn, bool corrected)
        {
            FirstIn = FirstIn is { } first && first < clockedIn ? first : clockedIn;
            Corrected |= corrected;
        }
    }
}

/// <summary>
/// Timesheets (Milestone 3.4, task 6): a centre's managers (<see cref="StaffAccess"/>) see each
/// staff member's hours for a pay period from the time clock (breaks taken off), against the
/// shifts planned; correct the punches with corrections kept beside them (a missed punch added, a
/// wrong one voided, each with a reason); and export the period as CSV for payroll. Rows go
/// through the tenant-scoped context, so they stay in the organisation and land in the audit log.
/// </summary>
public sealed class TimesheetService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string StaffNotFound = "That staff member wasn't found at this centre.";

    public const string PunchNotFound = "That punch wasn't found.";

    public const string AlreadyVoided = "That punch is already voided.";

    /// <summary>The two weeks before this one at the centre, or null when the centre isn't the person's to manage.</summary>
    public async Task<(DateOnly From, DateOnly To)?> DefaultPeriodAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await CentreAsync(db, centreId, cancellationToken) is { } centre
            ? TimesheetRules.DefaultPeriod(TimesheetRules.LocalDay(time.GetUtcNow(), CentreTime.Zone(centre.TimeZoneId)))
            : null;
    }

    /// <summary>A centre's timesheets for a pay period, or null when the centre isn't the person's to manage or the period is wrong.</summary>
    public async Task<Timesheet?> SheetAsync(Guid centreId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (TimesheetRules.CheckPeriod(from, to).Count > 0)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        // A day either side, so a stretch that began the day before or ends the day after is whole.
        var fromUtc = TimesheetRules.UtcOf(from.AddDays(-1), TimeOnly.MinValue, zone);
        var toUtc = TimesheetRules.UtcOf(to.AddDays(2), TimeOnly.MinValue, zone);
        var punches = await db.TimePunches.AsNoTracking()
            .Where(p => p.CentreId == centreId && p.AtUtc >= fromUtc && p.AtUtc < toUtc)
            .Select(p => new PunchRow(p.Id, p.StaffMemberId, p.Kind, p.AtUtc))
            .ToListAsync(cancellationToken);
        var corrections = await db.TimePunchCorrections.AsNoTracking()
            .Where(c => c.CentreId == centreId && c.AtUtc >= fromUtc && c.AtUtc < toUtc)
            .ToListAsync(cancellationToken);
        var counted = punches.Select(p => p.Id).Concat(corrections.Select(c => c.Id)).ToList();
        corrections.AddRange(await db.TimePunchCorrections.AsNoTracking()
            .Where(c => c.CentreId == centreId && c.VoidsPunchId != null && counted.Contains(c.VoidsPunchId.Value))
            .ToListAsync(cancellationToken));
        var shifts = await ScheduleService.ShiftsAsync(db, centreId, from, to, cancellationToken);
        var staff = await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == centreId && (s.StartDate == null || s.StartDate <= to) && (s.EndDate == null || s.EndDate >= from))
            .Select(s => new { s.Id, s.FullName })
            .ToListAsync(cancellationToken);
        // Anyone with a punch or a shift in the period is listed, even if their dates changed since.
        var listed = staff.Select(s => s.Id).ToHashSet();
        var others = punches.Select(p => p.StaffId).Concat(shifts.Select(s => s.StaffId)).Where(id => !listed.Contains(id)).Distinct().ToList();
        if (others.Count > 0)
        {
            staff.AddRange(await db.Staff.AsNoTracking().Where(s => others.Contains(s.Id)).Select(s => new { s.Id, s.FullName }).ToListAsync(cancellationToken));
        }
        var rows = staff
            .OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
            .Select(s =>
            {
                var sheetPunches = TimesheetRules.Apply(punches.Where(p => p.StaffId == s.Id), corrections.Where(c => c.StaffMemberId == s.Id));
                var scheduled = shifts.Where(x => x.StaffId == s.Id).GroupBy(x => x.Day).ToDictionary(g => g.Key, g => g.Sum(x => x.Minutes));
                var days = TimesheetRules.Days(sheetPunches, scheduled, zone, now).Where(d => d.Day >= from && d.Day <= to).ToList();
                var shown = sheetPunches.Where(p => TimesheetRules.LocalDay(p.AtUtc, zone) is var day && day >= from && day <= to).ToList();
                return new TimesheetStaff(s.Id, s.FullName, days, shown);
            })
            .ToList();
        return new Timesheet(centreId, centre.Name, centre.TimeZoneId, from, to, TimesheetRules.LocalDay(now, zone), rows);
    }

    /// <summary>Adds a missed punch for a staff member at a centre. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddPunchAsync(Guid centreId, Guid staffId, AddPunchInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null || !await db.Staff.AnyAsync(s => s.Id == staffId && s.CentreId == centreId, cancellationToken))
        {
            return [Words.Of(StaffNotFound)];
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var problems = TimesheetRules.CheckAdd(input, zone, time.GetUtcNow());
        if (problems.Count > 0)
        {
            return problems;
        }
        db.TimePunchCorrections.Add(new TimePunchCorrection
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            StaffMemberId = staffId,
            Kind = input.Kind,
            AtUtc = TimesheetRules.UtcOf(input.Day!.Value, input.At!.Value, zone),
            Reason = input.Reason!.Trim(),
            CorrectedAtUtc = time.GetUtcNow(),
            CorrectedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>
    /// Voids a punch, from the tablet or added by a correction, so it doesn't count. Nothing when
    /// saved; otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> VoidAsync(Guid centreId, Guid staffId, Guid punchId, string? reason, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null || !await db.Staff.AnyAsync(s => s.Id == staffId && s.CentreId == centreId, cancellationToken))
        {
            return [Words.Of(StaffNotFound)];
        }
        var exists = await db.TimePunches.AnyAsync(p => p.Id == punchId && p.StaffMemberId == staffId && p.CentreId == centreId, cancellationToken)
            || await db.TimePunchCorrections.AnyAsync(c => c.Id == punchId && c.StaffMemberId == staffId && c.CentreId == centreId && c.Kind != null, cancellationToken);
        if (!exists)
        {
            return [Words.Of(PunchNotFound)];
        }
        if (await db.TimePunchCorrections.AnyAsync(c => c.VoidsPunchId == punchId, cancellationToken))
        {
            return [Words.Of(AlreadyVoided)];
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            return [Words.Of("Say why.")];
        }
        if (reason.Trim().Length > TimePunchCorrection.MaxReasonLength)
        {
            return [Words.Of("Keep the reason to {0} characters.", TimePunchCorrection.MaxReasonLength)];
        }
        db.TimePunchCorrections.Add(new TimePunchCorrection
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            StaffMemberId = staffId,
            VoidsPunchId = punchId,
            Reason = reason.Trim(),
            CorrectedAtUtc = time.GetUtcNow(),
            CorrectedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string TimeZoneId);

    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= TimePunchCorrection.MaxNameLength ? name : name[..TimePunchCorrection.MaxNameLength];
    }
}
