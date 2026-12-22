using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Safety;

/// <summary>A drill or test as the director records it; the day and time at the centre.</summary>
public sealed record DrillInput(
    SafetyDrillKind? Kind, DateOnly? Day, TimeOnly? At, int? Minutes, int? Seconds, int? ChildrenCount, int? StaffCount, string? Notes);

public sealed record DrillRow(
    Guid Id, SafetyDrillKind Kind, DateTimeOffset HeldAtUtc, int? DurationSeconds, int? ChildrenCount, int? StaffCount,
    string? Notes, string RecordedByName);

/// <summary>
/// How often a kind of drill is required, from a day: one version of the rule. A change to the
/// rule is a new version with its own <see cref="EffectiveFrom"/>; an old one isn't edited.
/// </summary>
/// <param name="EveryMonths">1: at least once in each calendar month. More: at least once within that many months of the last.</param>
public sealed record DrillRule(SafetyDrillKind Kind, DateOnly EffectiveFrom, DateOnly? EffectiveTo, int EveryMonths, string Source);

public enum DrillAlert
{
    None,
    DueSoon,
    Overdue,
}

/// <summary>Where a required drill stands at a centre today.</summary>
public sealed record DrillStatus(SafetyDrillKind Kind, string Text, DrillAlert Alert, string Source, IReadOnlyList<DateOnly> MissedMonths)
{
    /// <summary>The missed months as text in the reader's language, for display only.</summary>
    public IReadOnlyList<string> Missed => MissedMonths.Select(DrillRules.Month).ToList();
}

/// <param name="Keeping">How long the province has the records kept, and that Alaga's stay.</param>
public sealed record CentreDrills(
    Guid CentreId, string CentreName, string TimeZoneId, DateOnly Today, TimeOnly Now, IReadOnlyList<DrillStatus> Statuses, IReadOnlyList<DrillRow> Drills,
    string Keeping);

/// <summary>
/// The drill log's rules (Milestone 3.5, task 4), by province. Ontario, O. Reg. 137/15 (e-Laws, read Dec 6, 2026):
/// s. 68(1)(d) and 68(2), para. 1: a fire drill at least once a month, in accordance with the
/// Fire Code (centres in a school follow para. 2 instead: not handled here); s. 68(1)(e): a written
/// record of every fire drill and every test of the fire alarm system and of fire protection
/// equipment, kept at least 12 months; from January 1, 2027, s. 68.2(3) (O. Reg. 197/26): a
/// missing child drill at least once every three months, with a written record kept 12 months.
/// <para>
/// Alberta's child care regulation has no rule on drills; the province's fire code does. As the City of
/// Calgary's and the City of Lethbridge's guides give it (read Dec 22, 2026), the National Fire Code –
/// 2023 Alberta Edition, in force since May 1, 2024, asks for a fire drill monthly in day-care centres
/// (2.8.3.2.), and that no such record be destroyed within five years (Division C, 2.2.1.2.).
/// UNVERIFIED: the code's own text wasn't read. "Monthly" is taken as once in each calendar month, and
/// every centre as a "day-care centre", one with only out-of-school or preschool care too.
/// </para>
/// </summary>
public static class DrillRules
{
    /// <summary>Ontario's rules in force over time, oldest first. Add a version; don't edit one.</summary>
    private static readonly IReadOnlyList<DrillRule> OntarioRules =
    [
        // O. Reg. 137/15, s. 68(2), para. 1, read on e-Laws Dec 6, 2026; in force since the
        // regulation began (August 31, 2015, as the ratio rule pack).
        new(SafetyDrillKind.FireDrill, new DateOnly(2015, 8, 31), null, 1, "O. Reg. 137/15, s. 68(2)"),
        // O. Reg. 137/15, s. 68.2(3)(a), added by O. Reg. 197/26, s. 18, in force January 1, 2027
        // (s. 22(2)), read on e-Laws Dec 6, 2026: a missing child drill at least once every three
        // months; s. 68.2(3)(b) asks for a written record of each, kept at least 12 months.
        new(SafetyDrillKind.MissingChildDrill, new DateOnly(2027, 1, 1), null, 3, "O. Reg. 137/15, s. 68.2(3), from January 1, 2027"),
    ];

    /// <summary>Alberta's, in the same way.</summary>
    private static readonly IReadOnlyList<DrillRule> AlbertaRules =
    [
        new(SafetyDrillKind.FireDrill, new DateOnly(2024, 5, 1), null, 1, "National Fire Code – 2023 Alberta Edition, 2.8.3.2."),
    ];

    /// <summary>A province's rules over time; none for a province Alaga has none for.</summary>
    public static IReadOnlyList<DrillRule> RulesIn(string province) => province switch
    {
        Provinces.Ontario => OntarioRules,
        Provinces.Alberta => AlbertaRules,
        _ => [],
    };

    /// <summary>How long the province has the records kept, and that Alaga keeps them all.</summary>
    public static string Keeping(string province) => province switch
    {
        Provinces.Ontario => Words.Of("Records of fire drills and of fire alarm and equipment tests are to be kept at least 12 months (O. Reg. 137/15, s. 68(1)(e)). Alaga keeps them all, and they can't be changed: correct a mistake with a note on a new record."),
        Provinces.Alberta => Words.Of("Records of fire drills and of fire alarm and equipment tests are to be kept at least five years (National Fire Code – 2023 Alberta Edition, Division C, 2.2.1.2.). Alaga keeps them all, and they can't be changed: correct a mistake with a note on a new record."),
        _ => Words.Of("Alaga keeps every record, and they can't be changed: correct a mistake with a note on a new record."),
    };

    public static IReadOnlyList<SafetyDrillKind> Kinds { get; } = Enum.GetValues<SafetyDrillKind>();

    public static string Describe(SafetyDrillKind kind) => kind switch
    {
        SafetyDrillKind.FireDrill => Words.Of("Fire drill"),
        SafetyDrillKind.MissingChildDrill => Words.Of("Missing child drill"),
        SafetyDrillKind.FireAlarmTest => Words.Of("Fire alarm system test"),
        SafetyDrillKind.FireEquipmentTest => Words.Of("Fire protection equipment test"),
        SafetyDrillKind.OtherDrill => Words.Of("Other emergency drill (lockdown, shelter in place)"),
        _ => kind.ToString(),
    };

    /// <summary>Drills are timed and counted; tests aren't.</summary>
    public static bool IsDrill(SafetyDrillKind kind) => kind is SafetyDrillKind.FireDrill or SafetyDrillKind.MissingChildDrill or SafetyDrillKind.OtherDrill;

    /// <summary>What is wrong with a drill or test; empty when it can be recorded.</summary>
    public static IReadOnlyList<string> Check(DrillInput input, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Kind is null)
        {
            problems.Add(Words.Of("Choose what was held."));
        }
        if (input.Day is null || input.At is null)
        {
            problems.Add(Words.Of("Say when it was held: the day and the time."));
        }
        else if (TimesheetRules.UtcOf(input.Day.Value, input.At.Value, zone) > now)
        {
            problems.Add(Words.Of("It can't have been held in the future."));
        }
        if (input.Minutes is < 0 or > 120 || input.Seconds is < 0 or > 59)
        {
            problems.Add(Words.Of("Give how long it took in minutes (up to 120) and seconds (up to 59)."));
        }
        if (input.ChildrenCount is < 0 or > 1000 || input.StaffCount is < 0 or > 1000)
        {
            problems.Add(Words.Of("Give how many took part as a number."));
        }
        if (input.Notes?.Trim() is { Length: > SafetyDrill.MaxNotesLength })
        {
            problems.Add(Words.Of("Keep the notes to {0:N0} characters.", SafetyDrill.MaxNotesLength));
        }
        return problems;
    }

    /// <summary>Seconds from minutes and seconds, or null when neither is given.</summary>
    public static int? DurationOf(int? minutes, int? seconds) =>
        minutes is null && seconds is null ? null : ((minutes ?? 0) * 60) + (seconds ?? 0);

    /// <summary>"2 min 35 s", "45 s".</summary>
    public static string Duration(int seconds) =>
        seconds >= 60 ? (seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds / 60} min {seconds % 60} s") : $"{seconds} s";

    /// <summary>"December 2026".</summary>
    public static string Month(DateOnly day) => Dates.Format(day, "MMMM yyyy");

    /// <summary>"December 3".</summary>
    public static string Day(DateOnly day) => Dates.Format(day, "MMMM d");

    /// <summary>
    /// Where each drill the province requires stands on <paramref name="today"/>, given the days
    /// drills were held. A fire drill is due in each calendar month; the months since the first one
    /// recorded with none are listed as missed. A drill every few months is due within that many
    /// months of the last, or of the day the rule began.
    /// </summary>
    public static IReadOnlyList<DrillStatus> Statuses(IReadOnlyCollection<(SafetyDrillKind Kind, DateOnly Day)> held, DateOnly today, string province)
    {
        ArgumentNullException.ThrowIfNull(held);
        var rules = RulesIn(province);
        var statuses = new List<DrillStatus>();
        foreach (var kind in rules.Select(r => r.Kind).Distinct())
        {
            var rule = rules.LastOrDefault(r => r.Kind == kind && r.EffectiveFrom <= today && (r.EffectiveTo is null || r.EffectiveTo >= today));
            var name = Describe(kind);
            if (rule is null)
            {
                var next = rules.Where(r => r.Kind == kind && r.EffectiveFrom > today).OrderBy(r => r.EffectiveFrom).FirstOrDefault();
                if (next is not null)
                {
                    statuses.Add(new(kind, Words.Of("{0}s are required from {1}, at least once every {2} months.", name, Dates.Format(next.EffectiveFrom, "MMMM d, yyyy"), next.EveryMonths),
                        DrillAlert.None, next.Source, []));
                }
                continue;
            }
            var days = held.Where(h => h.Kind == kind && h.Day <= today).Select(h => h.Day).OrderBy(d => d).ToList();
            if (rule.EveryMonths == 1)
            {
                var monthStart = new DateOnly(today.Year, today.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                var thisMonth = days.LastOrDefault(d => d >= monthStart);
                var missed = new List<DateOnly>();
                if (days.Count > 0)
                {
                    for (var month = new DateOnly(days[0].Year, days[0].Month, 1).AddMonths(1); month < monthStart; month = month.AddMonths(1))
                    {
                        if (!days.Any(d => d >= month && d < month.AddMonths(1)) && month >= new DateOnly(rule.EffectiveFrom.Year, rule.EffectiveFrom.Month, 1))
                        {
                            missed.Add(month);
                        }
                    }
                }
                // The last 12 months only, as Ontario has the records kept that long (s. 68(1)(e)); a longer list helps nobody.
                missed = missed.TakeLast(12).ToList();
                statuses.Add(thisMonth != default
                    ? new(kind, Words.Of("{0}: done this month, {1}.", name, Day(thisMonth)), DrillAlert.None, rule.Source, missed)
                    : new(kind, Words.Of("{0}: none yet in {1}; due by {2}.", name, Month(today), Day(monthEnd)),
                        (monthEnd.DayNumber - today.DayNumber) <= 7 ? DrillAlert.DueSoon : DrillAlert.None, rule.Source, missed));
            }
            else
            {
                var last = days.Where(d => d >= rule.EffectiveFrom).DefaultIfEmpty().Last();
                var due = (last == default ? rule.EffectiveFrom : last).AddMonths(rule.EveryMonths).AddDays(last == default ? -1 : 0);
                var lastText = last == default ? Words.Of("none recorded yet") : Words.Of("last on {0}", Dates.Format(last, "MMMM d, yyyy"));
                var alert = today > due ? DrillAlert.Overdue : (due.DayNumber - today.DayNumber) <= 14 ? DrillAlert.DueSoon : DrillAlert.None;
                statuses.Add(new(kind,
                    today > due
                        ? Words.Of("{0}: overdue; it was due by {1} ({2}).", name, Dates.Format(due, "MMMM d, yyyy"), lastText)
                        : Words.Of("{0}: due by {1} ({2}).", name, Dates.Format(due, "MMMM d, yyyy"), lastText),
                    alert, rule.Source, []));
            }
        }
        return statuses;
    }
}

/// <summary>
/// The drill log (Milestone 3.5, task 4): a centre's managers (<see cref="StaffAccess"/>) record
/// drills and tests, and see where the required drills stand. Rows go through the tenant-scoped
/// context, so they stay in the organisation and land in the audit log.
/// </summary>
public sealed class DrillService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string CentreNotFound = "That centre wasn't found.";

    /// <summary>A centre's drill log, newest first, with where the required drills stand; null when the centre isn't the person's to manage.</summary>
    public async Task<CentreDrills?> LogAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var today = DateOnly.FromDateTime(local);
        var drills = await db.SafetyDrills.AsNoTracking()
            .Where(d => d.CentreId == centreId)
            .OrderByDescending(d => d.HeldAtUtc)
            .Select(d => new DrillRow(d.Id, d.Kind, d.HeldAtUtc, d.DurationSeconds, d.ChildrenCount, d.StaffCount, d.Notes, d.RecordedByName))
            .ToListAsync(cancellationToken);
        var held = drills.Select(d => (d.Kind, TimesheetRules.LocalDay(d.HeldAtUtc, zone))).ToList();
        return new CentreDrills(centre.Id, centre.Name, centre.TimeZoneId, today, new TimeOnly(local.Hour, local.Minute),
            DrillRules.Statuses(held, today, centre.Province), drills, DrillRules.Keeping(centre.Province));
    }

    /// <summary>Records a drill or test. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordAsync(Guid centreId, DrillInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return [Words.Of(CentreNotFound)];
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var problems = DrillRules.Check(input, zone, time.GetUtcNow());
        if (problems.Count > 0)
        {
            return problems;
        }
        var isDrill = DrillRules.IsDrill(input.Kind!.Value);
        db.SafetyDrills.Add(new SafetyDrill
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Kind = input.Kind.Value,
            HeldAtUtc = TimesheetRules.UtcOf(input.Day!.Value, input.At!.Value, zone),
            DurationSeconds = isDrill ? DrillRules.DurationOf(input.Minutes, input.Seconds) : null,
            ChildrenCount = isDrill ? input.ChildrenCount : null,
            StaffCount = isDrill ? input.StaffCount : null,
            Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string TimeZoneId, string Province);

    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId, c.Province))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= SafetyDrill.MaxNameLength ? name : name[..SafetyDrill.MaxNameLength];
    }
}
