using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Children;
using Alaga.Web.Concerns;
using Alaga.Web.Documents;
using Alaga.Web.Identity;
using Alaga.Web.IndividualPlans;
using Alaga.Web.Menus;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Alaga.Web.Setup;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Inspection;

/// <summary>A centre the person may run the inspection dashboard for.</summary>
public sealed record InspectionCentre(Guid Id, string Name);

/// <summary>An incident report no guardian has signed.</summary>
public sealed record UnsignedIncident(
    Guid IncidentId, Guid ChildId, string ChildName, DateTimeOffset OccurredAtUtc, string Location,
    DateTimeOffset? FamilyEmailedAtUtc, int? FamilyEmailCount);

/// <summary>A gap in a sleeping child's checks, with the room whose interval it broke.</summary>
public sealed record SleepGapRow(Guid ChildId, string ChildName, string RoomName, int IntervalMinutes, SleepCheckGap Gap);

/// <summary>An infant or toddler room with no sleep check interval set.</summary>
public sealed record RoomWithoutInterval(Guid RoomId, string Name, AgeGroup AgeGroup);

/// <summary>A child whose immunization record is missing or overdue today.</summary>
public sealed record ImmunizationGap(Guid ChildId, string ChildName, string? RoomName, ImmunizationState State);

/// <summary>A child whose family hasn't signed the current version of the handbook or program statement.</summary>
public sealed record DocumentGap(DocumentKind Kind, int Version, Guid ChildId, string ChildName, DateOnly? StartsOn, IReadOnlyList<string> Unsigned);

/// <summary>A serious occurrence with filing checklist items left, or its ministry report overdue.</summary>
public sealed record OccurrenceGap(Guid OccurrenceId, string What, DateTimeOffset OccurredAtUtc, int ItemsLeft, OccurrenceCountdown Countdown);

/// <summary>An Alberta centre's reportable incident with steps left (Alberta plan, task 9).</summary>
public sealed record ReportableIncidentGap(Guid IncidentId, string What, DateTimeOffset OccurredAtUtc, int ItemsLeft, IncidentStanding Standing);

/// <summary>A required drill missed in a month, or overdue now.</summary>
public sealed record DrillGap(SafetyDrillKind Kind, string Text);

/// <summary>An open hazard whose families are still to be told.</summary>
public sealed record HazardGap(Guid HazardId, string Location, DateOnly FoundOn);

/// <summary>A child checked in on a day before today and never checked out.</summary>
public sealed record CheckOutGap(Guid ChildId, string ChildName, DateOnly Day, string? RoomName, DateTimeOffset SinceUtc);

/// <summary>A staff member with policies they aren't trained on (gaps in the plan, task 1).</summary>
public sealed record TrainingGap(Guid StaffId, string FullName, IReadOnlyList<TrainingState> ToDo);

/// <summary>What the inspection dashboard found for a centre and a period (Milestone 3.6, tasks 1 and 2).</summary>
/// <param name="Province">The centre's province, which decides the records looked at.</param>
public sealed record InspectionDashboard(
    Guid CentreId, string CentreName, string Province, string TimeZoneId, DateOnly From, DateOnly To, DateOnly Today, DateTimeOffset NowUtc,
    IReadOnlyList<UnsignedIncident> UnsignedIncidents,
    IReadOnlyList<StaffCredentialAlert> Credentials,
    IReadOnlyList<RoomWithoutInterval> RoomsWithoutInterval,
    IReadOnlyList<SleepGapRow> SleepGaps)
{
    public IReadOnlyList<ImmunizationGap> Immunizations { get; init; } = [];

    /// <summary>Rules about the staff as a whole that aren't met today (Alberta: first aid and a Level 3 supervisor).</summary>
    public IReadOnlyList<StaffingLine> Staffing { get; init; } = [];

    /// <summary>The handbook or program statement not published in Alaga at all.</summary>
    public IReadOnlyList<DocumentKind> DocumentsMissing { get; init; } = [];

    public IReadOnlyList<DocumentGap> DocumentsUnsigned { get; init; } = [];

    public IReadOnlyList<OccurrenceGap> Occurrences { get; init; } = [];

    public IReadOnlyList<ReportableIncidentGap> ReportableIncidents { get; init; } = [];

    public IReadOnlyList<DrillGap> Drills { get; init; } = [];

    public IReadOnlyList<HazardGap> Hazards { get; init; } = [];

    public IReadOnlyList<CheckOutGap> NotCheckedOut { get; init; } = [];

    /// <summary>
    /// Children whose portable emergency record lacks something, or null where the province asks for
    /// no such record (<see cref="EmergencyRecordRules"/>).
    /// </summary>
    public IReadOnlyList<EmergencyGap>? EmergencyRecords { get; init; }

    /// <summary>
    /// Staff who aren't trained on every policy, or null where the province doesn't ask for that today
    /// (<see cref="TrainingRules.IsRequired"/>).
    /// </summary>
    public IReadOnlyList<TrainingGap>? Training { get; init; }

    /// <summary>
    /// Children with a severe alert and no individualized plan, and plans something is missing about
    /// (<see cref="PlanNeeds"/>).
    /// </summary>
    public IReadOnlyList<PlanGap> Plans { get; init; } = [];

    /// <summary>
    /// The list of allergies and food restrictions to put up, or null where nothing is said about it: the
    /// province doesn't ask for one, and the centre has never put one up.
    /// </summary>
    public AllergyListView? AllergyList { get; init; }

    /// <summary>What is wrong with the list on the wall: that it isn't the one to put up, and each child whose plan has an allergy the list lacks.</summary>
    public int AllergyListCount => AllergyList is { } list ? (list.IsToDo ? 1 : 0) + list.NotOnList.Count : 0;

    /// <summary>
    /// Parents whose concern has no first answer although the day the centre's own policy gives them went by
    /// (<see cref="ParentConcernRules"/>).
    /// </summary>
    public IReadOnlyList<ConcernView> LateConcerns { get; init; } = [];

    /// <summary>Everything found: each line the page lists, and each flag of a staff member.</summary>
    public int Count => UnsignedIncidents.Count + Credentials.Sum(c => c.Flagged.Count) + Staffing.Count + RoomsWithoutInterval.Count + SleepGaps.Count
        + Immunizations.Count + DocumentsMissing.Count + DocumentsUnsigned.Count + SafetyCount + NotCheckedOut.Count
        + (EmergencyRecords?.Count ?? 0) + (Training?.Count ?? 0) + Plans.Count + AllergyListCount + LateConcerns.Count;

    /// <summary>The safety records' part of <see cref="Count"/>.</summary>
    public int SafetyCount => Occurrences.Count + ReportableIncidents.Count + Drills.Count + Hazards.Count;
}

/// <summary>
/// The rules of the inspection dashboard (Milestone 3.6, task 1). The build plan's checklist asks
/// it to list "unsigned incidents, expired checks, gaps in sleep checks". What counts as each is
/// Alaga's reading, from the records it keeps:
/// <list type="bullet">
/// <item>An incident report is unsigned while no guardian has signed it (Milestone 1.6, task 2).
/// One from today isn't listed: the family usually signs at pick-up.</item>
/// <item>A check is expired when a staff credential is missing or overdue today, by
/// <see cref="CredentialRules"/> (O. Reg. 137/15, s. 54, 58, 60 and 62), or <see cref="AlbertaStaffRules"/>,
/// which also asks things of the staff as a whole; due soon isn't a gap yet.</item>
/// <item>A gap in sleep checks is any stretch of a nap longer than the room's interval with no
/// check (<see cref="SleepChecks.Gaps"/>). O. Reg. 137/15, s. 33.1(2)(a) and (c)(vi) (e-Laws, read
/// Dec 5, 2026) ask for periodic direct visual checks of each sleeping child in a licensed infant
/// or toddler age group, at the interval the centre's written sleep policy sets; so an infant or
/// toddler room with no interval set is listed too, as its checks can't be judged.</item>
/// </list>
/// Task 2 adds, from records Alaga already keeps: immunization records missing or overdue today
/// (<see cref="ImmunizationRules"/>, s. 35); the parent handbook and program statement not
/// published, or a family that hasn't signed the current version (s. 45 and 46 ask for it to be
/// given to families; the signature is the centre's own record of it); serious occurrences with
/// filing checklist items left or the ministry report overdue (s. 38); required drills missed in the
/// period or overdue (s. 68 and 68.2, <see cref="DrillRules"/>); open hazards whose families are
/// still to be told (s. 24.3(2), from January 1, 2027); and children never checked out of a day
/// before today.
/// <para>
/// The sections above are for Ontario. In another province the dashboard leaves out what only
/// Ontario asks for: the documents (<see cref="LooksAtDocuments"/>), immunization records
/// (<see cref="ImmunizationRules.IsRequired"/>), serious occurrences and hazards. In Alberta it adds
/// the children whose portable emergency record lacks something, among those who have started
/// (<see cref="EmergencyRecordRules"/>).
/// </para>
/// <para>
/// From January 1, 2027, an Ontario centre's staff who aren't trained on each policy it has to have are
/// listed too, one line for each person (s. 58(1.1), <see cref="TrainingRules"/>; gaps in the plan, task 1).
/// </para>
/// <para>
/// In every province a child with a severe alert and no individualized plan is listed, and a child whose
/// plan no parent agreed to in the last year, that someone who works there hasn't read, or whose
/// medication has expired: one line for each child (<see cref="PlanNeeds"/>, with the provinces' rules in
/// <see cref="IndividualPlanRules"/>; gaps in the plan, task 6).
/// </para>
/// <para>
/// In Ontario, and in any centre that has put one up, the list of allergies and food restrictions is looked
/// at too: whether somebody said that it is up, and whether it still says what the children's records say
/// (s. 43(3), <see cref="AllergyListRules"/>; gaps in the plan, task 10).
/// </para>
/// <para>
/// In every province a parent whose concern went without a first answer past the day the centre's own policy
/// gives them is listed (s. 45.1 has an Ontario centre say when that is, <see cref="ParentConcernRules"/>;
/// gaps in the plan, task 11). One that is only for the owner is on the owner's page alone.
/// </para>
/// </summary>
public static class InspectionRules
{
    /// <summary>The longest period the dashboard looks at: a year, which covers a licensing visit's look back. Alaga's limit.</summary>
    public const int MaxDays = 366;

    /// <summary>The period the dashboard opens on: the 30 days to today.</summary>
    public const int DefaultDays = 30;

    public static DateOnly DefaultFrom(DateOnly today) => today.AddDays(-(DefaultDays - 1));

    /// <summary>What is wrong with a period, or null.</summary>
    public static string? CheckPeriod(DateOnly? from, DateOnly? to, DateOnly today)
    {
        if (from is not { } first || to is not { } last)
        {
            return Words.Of("Choose the first and last day.");
        }
        if (first > last)
        {
            return Words.Of("The first day must be on or before the last.");
        }
        if (last > today)
        {
            return Words.Of("The last day can't be after today.");
        }
        return last.DayNumber - first.DayNumber + 1 > MaxDays ? Words.Of("Choose a period of at most {0} days.", MaxDays) : null;
    }

    /// <summary>
    /// Whether a document not published, or not signed by a family, is a gap: Ontario has the
    /// handbook and program statement given to families (O. Reg. 137/15, s. 45 and 46). Alberta's
    /// Child Care Licensing Handbook (September 2025) names no document families must be given.
    /// </summary>
    public static bool LooksAtDocuments(string province) => province == Provinces.Ontario;

    /// <summary>
    /// The rooms whose sleeping children must be checked: Ontario's infants and toddlers
    /// (s. 33.1(2)(a)). No such rule was found for Alberta, whose rooms have their own age groups.
    /// </summary>
    public static bool NeedsSleepChecks(AgeGroup ageGroup) => ageGroup is AgeGroup.Infant or AgeGroup.Toddler;

    public static string Summary(int count) => count switch
    {
        0 => Words.Of("Nothing missing in these records."),
        1 => Words.Of("1 thing to look at."),
        _ => Words.Of("{0} things to look at.", count),
    };

    public static string Day(DateOnly day) => Alaga.Ratios.Localization.Dates.Format(day, "MMMM d, yyyy");

    public static string Period(DateOnly from, DateOnly to) => from == to ? Day(from) : Alaga.Ratios.Localization.Words.Of("{0} to {1}", Day(from), Day(to));

    /// <summary>"4 policies to do: Sleep supervision, Fire safety and evacuation, …".</summary>
    public static string TrainingGapText(TrainingGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);
        var names = string.Join(", ", gap.ToDo.Select(s => s.Policy.Name));
        return gap.ToDo.Count == 1 ? Words.Of("1 policy to do: {0}.", names) : Words.Of("{0} policies to do: {1}.", gap.ToDo.Count, names);
    }

    /// <summary>Where the intervals the sleep checks are judged by come from.</summary>
    public static string SleepIntervalText(string province) => province == Provinces.Ontario
        ? Words.Of("Each room's interval is the one set now in Rooms, from the centre's sleep policy (O. Reg. 137/15, s. 33.1).")
        : Words.Of("Each room's interval is the one set now in Rooms, from the centre's sleep policy.");

    /// <summary>Where an unsigned report stands with the family.</summary>
    public static string FamilyText(UnsignedIncident incident, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(incident);
        if (incident.FamilyEmailedAtUtc is not { } emailed)
        {
            return Words.Of("The family wasn't emailed; not signed.");
        }
        return incident.FamilyEmailCount is 0
            ? Words.Of("No guardian has an email address, so the family wasn't emailed; not signed.")
            : Words.Of("Emailed to the family {0}; not signed.", Alaga.Shared.DisplayTime.Format(emailed, zone));
    }

    /// <summary>A gap, as the dashboard reads it.</summary>
    public static string GapText(SleepGapRow row, TimeZoneInfo zone, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(row);
        var gap = row.Gap;
        var minutes = (int)Math.Floor(gap.Length(nowUtc).TotalMinutes);
        var from = Time(gap.FromUtc, zone);
        var what = gap.ToUtc is { } to
            ? Words.Of("no check for {0} minutes, from {1} to {2}", minutes, from, Time(to, zone))
            : Words.Of("no check since {0} ({1} minutes), and the nap hasn't been ended", from, minutes);
        return Words.Of("{0}: {1}. {2} checks every {3} minutes.", Day(TimesheetRules.LocalDay(gap.Nap.StartedAtUtc!.Value, zone)), what, row.RoomName, row.IntervalMinutes);
    }

    /// <summary>
    /// The drills an inspector would find missing (task 2): each month of the period with no
    /// required monthly drill (from <see cref="DrillRules.Statuses"/>, which looks back 12 months),
    /// and a drill every few months that is overdue now.
    /// </summary>
    public static IReadOnlyList<DrillGap> DrillGaps(IReadOnlyList<DrillStatus> statuses, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        var gaps = new List<DrillGap>();
        var firstMonth = new DateOnly(from.Year, from.Month, 1);
        foreach (var status in statuses)
        {
            foreach (var start in status.MissedMonths)
            {
                if (start >= firstMonth && start <= to)
                {
                    gaps.Add(new DrillGap(status.Kind, Words.Of("No {0} recorded in {1} ({2}).", DrillRules.Describe(status.Kind).ToLowerInvariant(), DrillRules.Month(start), Words.Of(status.Source))));
                }
            }
            if (status.Alert == DrillAlert.Overdue)
            {
                gaps.Add(new DrillGap(status.Kind, $"{status.Text} ({Words.Of(status.Source)})"));
            }
        }
        return gaps;
    }

    /// <summary>
    /// The children still checked in at the end of a day (task 2): from each day's attendance, the
    /// children whose last event left them present. A day's record that never says when a child
    /// left is a gap in the attendance record; Alaga's check, not a rule read in the regulation.
    /// </summary>
    public static IReadOnlyList<(Guid ChildId, ChildPresence Presence)> NeverCheckedOut(IEnumerable<AttendanceRecord> day) =>
        AttendanceReplay.Replay(day).Children
            .Where(c => c.Value.Status == ChildStatus.Present)
            .Select(c => (c.Key, c.Value))
            .ToList();

    /// <summary>The heading of the safety records: Ontario's serious occurrences and hazards, Alberta's incidents to report, and the drills of both.</summary>
    public static string SafetyHeading(string province, int count) => SeriousOccurrenceRules.AppliesIn(province)
        ? Words.Of("Serious occurrences, drills and hazards ({0})", count)
        : Words.Of("Incidents to report and drills ({0})", count);

    public static string SafetyNoneText(string province) => SeriousOccurrenceRules.AppliesIn(province)
        ? Words.Of("No serious occurrence is open, no required drill was missed, and the families were told of every hazard.")
        : Words.Of("Every incident to report has its checklist done, and no required drill was missed.");

    public static string SafetyNote(string province) => SeriousOccurrenceRules.AppliesIn(province)
        ? Words.Of("Serious occurrences and hazards as they stand today; drills missed in the period's months.")
        : Words.Of("Incidents as they stand today; drills missed in the period's months.");

    /// <summary>"2 checklist items left.", with where its reports to the province stand while one is still to be made.</summary>
    public static string IncidentGapText(ReportableIncidentGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);
        var left = gap.ItemsLeft == 1 ? Words.Of("1 checklist item left.") : Words.Of("{0} checklist items left.", gap.ItemsLeft);
        return gap.Standing.Urgency == IncidentUrgency.Reported ? left : $"{left} {gap.Standing.Text}";
    }

    /// <summary>"Parent handbook" or "Program statement", to start a line.</summary>
    public static string DocumentName(DocumentKind kind) => kind == DocumentKind.ParentHandbook ? Words.Of("Parent handbook") : Words.Of("Program statement");

    public static string DocumentMissingText(DocumentKind kind) => kind == DocumentKind.ParentHandbook
        ? Words.Of("No parent handbook is published in Alaga, so families' receipt of it isn't on record (O. Reg. 137/15, s. 45).")
        : Words.Of("No program statement is published in Alaga, so families' receipt of it isn't on record (O. Reg. 137/15, s. 45(1)(b) and s. 46).");

    public static string DocumentGapText(DocumentGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);
        var who = gap.Unsigned.Count == 0 ? Words.Of("no guardian has an account to sign it") : Words.Of("not signed by {0}", string.Join(", ", gap.Unsigned));
        var name = DocumentName(gap.Kind);
        return gap.StartsOn is { } day
            ? Words.Of("{0}, version {1} (starts {2}): {3}.", name, gap.Version, Day(day), who)
            : Words.Of("{0}, version {1}: {2}.", name, gap.Version, who);
    }

    public static string OccurrenceGapText(OccurrenceGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);
        var left = gap.ItemsLeft switch
        {
            0 => null,
            1 => Words.Of("1 filing checklist item left"),
            var n => Words.Of("{0} filing checklist items left", n),
        };
        var overdue = gap.Countdown.State == CountdownState.Overdue ? gap.Countdown.Text : null;
        return string.Join(" ", new[] { left is null ? null : left + ".", overdue }.Where(t => t is not null));
    }

    public static string CheckOutText(CheckOutGap gap, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(gap);
        return gap.RoomName is null
            ? Words.Of("{0}: never checked out (last checked in or moved at {1}).", Day(gap.Day), Time(gap.SinceUtc, zone))
            : Words.Of("{0}: never checked out (last checked in or moved in {1} at {2}).", Day(gap.Day), gap.RoomName, Time(gap.SinceUtc, zone));
    }

    private static string Time(DateTimeOffset utc, TimeZoneInfo zone) =>
        Dates.Format(TimeZoneInfo.ConvertTime(utc, zone), "h:mm tt");
}

/// <summary>
/// The inspection dashboard (Milestone 3.6, task 1): for a centre and a period, the gaps an
/// inspector would find in its records. For the centre's managers: owners, regional managers and
/// directors.
/// </summary>
public sealed class InspectionService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    /// <summary>The centres the person manages, by name.</summary>
    public async Task<IReadOnlyList<InspectionCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = await db.Centres.AsNoTracking().Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);
        return centres.Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new InspectionCentre(c.Id, c.Name))
            .ToList();
    }

    /// <summary>Today at a centre, for the period's default; null when the centre isn't the person's to manage.</summary>
    public async Task<DateOnly?> TodayAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var zone = await ZoneAsync(db, centreId, cancellationToken);
        return zone is null ? null : TimesheetRules.LocalDay(time.GetUtcNow(), zone);
    }

    /// <summary>
    /// What the dashboard finds at a centre from <paramref name="from"/> to <paramref name="to"/>
    /// (local days, both included); null when the centre isn't the person's to manage. The period
    /// must pass <see cref="InspectionRules.CheckPeriod"/>.
    /// </summary>
    public async Task<InspectionDashboard?> DashboardAsync(Guid centreId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.Id, c.Name, c.Province, c.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (centre is null || !StaffAccess.CanManage(currentUser.User, centre.Id))
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var today = TimesheetRules.LocalDay(now, zone);
        if (InspectionRules.CheckPeriod(from, to, today) is { } problem)
        {
            throw new ArgumentException(problem, nameof(from));
        }
        var fromUtc = TimesheetRules.UtcOf(from, TimeOnly.MinValue, zone);
        var untilUtc = TimesheetRules.UtcOf(to.AddDays(1), TimeOnly.MinValue, zone);
        var todayUtc = TimesheetRules.UtcOf(today, TimeOnly.MinValue, zone);

        // The centre's children, and those who have moved from it to another centre since: the
        // centre's records still name them (Milestone 4.3, task 3).
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId || db.ChildMoves.Any(m => m.ChildId == c.Id && m.FromCentreId == centreId && m.MovedAtUtc != null))
            .Select(c => new { c.Id, c.FirstName, c.LastName, RoomId = c.CentreId == centreId ? c.RoomId : null })
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        string NameOf(Guid childId) => children.TryGetValue(childId, out var child) ? $"{child.FirstName} {child.LastName}" : Words.Of("A child no longer on file");

        var incidentUntil = untilUtc < todayUtc ? untilUtc : todayUtc;
        var incidents = (await db.Incidents.AsNoTracking()
                .Where(i => i.CentreId == centreId && i.SignedAtUtc == null && i.OccurredAtUtc >= fromUtc && i.OccurredAtUtc < incidentUntil)
                .Select(i => new { i.Id, i.ChildId, i.OccurredAtUtc, i.Location, i.FamilyEmailedAtUtc, i.FamilyEmailCount })
                .ToListAsync(cancellationToken))
            .OrderByDescending(i => i.OccurredAtUtc)
            .Select(i => new UnsignedIncident(i.Id, i.ChildId, NameOf(i.ChildId), i.OccurredAtUtc, i.Location, i.FamilyEmailedAtUtc, i.FamilyEmailCount))
            .ToList();

        var credentials = (await new StaffCredentialService(dbFactory, currentUser, time).AlertsAsync(cancellationToken))
            .Where(a => a.CentreId == centreId)
            .Select(a => a with { Flagged = a.Flagged.Where(s => s.Alert is CredentialAlert.Missing or CredentialAlert.Overdue).ToList() })
            .Where(a => a.Flagged.Count > 0)
            .OrderBy(a => a.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var staffing = await StaffCredentialService.LinesAsync(db, [(centreId, centre.Province, today)], cancellationToken);

        var training = TrainingRules.IsRequired(centre.Province, today)
            ? (await new TrainingService(dbFactory, currentUser, time).ForCentreAsync(centreId, cancellationToken))?.People
                .Where(p => p.ToDo.Count > 0)
                .Select(p => new TrainingGap(p.StaffId, p.FullName, p.ToDo))
                .ToList()
            : null;

        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.CentreId == centreId)
            .Select(r => new { r.Id, r.Name, r.AgeGroup, r.SleepCheckMinutes })
            .ToDictionaryAsync(r => r.Id, cancellationToken);
        var withoutInterval = rooms.Values
            .Where(r => r.SleepCheckMinutes is null && InspectionRules.NeedsSleepChecks(r.AgeGroup))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new RoomWithoutInterval(r.Id, r.Name, r.AgeGroup))
            .ToList();

        var gaps = new List<SleepGapRow>();
        if (rooms.Values.Any(r => r.SleepCheckMinutes is not null))
        {
            var naps = await SleepRecordsAsync(db, centreId, fromUtc, untilUtc, cancellationToken);
            var rooming = await RoomingAsync(db, centreId, naps.Select(n => n.ChildId).Distinct().ToList(), fromUtc, untilUtc, cancellationToken);
            foreach (var child in naps.GroupBy(e => e.ChildId))
            {
                var report = DailyReport.Current(child);
                foreach (var nap in report.Where(e => e.Kind == ReportEntryKind.Nap && e.StartedAtUtc is { } started && started >= fromUtc && started < untilUtc))
                {
                    var started = nap.StartedAtUtc!.Value;
                    var day = TimesheetRules.LocalDay(started, zone);
                    // The room the child was checked in to, or moved to, that day before falling asleep; else their room now.
                    var presence = AttendanceReplay.Replay(rooming[(child.Key, day)].Where(e => e.OccurredAtUtc <= started));
                    var roomId = presence.Children.TryGetValue(child.Key, out var where) && where.RoomId is { } inRoom
                        ? inRoom
                        : children.GetValueOrDefault(child.Key)?.RoomId;
                    if (roomId is not { } id || !rooms.TryGetValue(id, out var room) || room.SleepCheckMinutes is not { } interval)
                    {
                        continue;
                    }
                    IReadOnlyList<ReportEntryRecord> napAndChecks = [nap, .. report.Where(e => e.Kind == ReportEntryKind.SleepCheck)];
                    gaps.AddRange(SleepChecks.Gaps(napAndChecks, interval, now)
                        .Select(g => new SleepGapRow(child.Key, NameOf(child.Key), room.Name, interval, g)));
                }
            }
        }

        // Task 2: the children's own records, as of today.
        var roomNames = rooms.ToDictionary(r => r.Key, r => r.Value.Name);
        var childRows = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new { c.Id, c.FirstName, c.LastName, c.PreferredName, c.RoomId, c.StartDate })
            .ToListAsync(cancellationToken);
        var immunizationRecords = await ImmunizationRules.LatestAsync(db, childRows.Select(c => c.Id).ToList(), cancellationToken);
        var immunizations = childRows
            .Select(c => new ImmunizationGap(
                c.Id, $"{(string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName)} {c.LastName}",
                c.RoomId is { } room ? roomNames.GetValueOrDefault(room) : null,
                ImmunizationRules.StateOf(immunizationRecords.GetValueOrDefault(c.Id), c.StartDate, today, centre.Province)))
            .Where(g => g.State.Alert is ImmunizationAlert.Missing or ImmunizationAlert.Overdue)
            .OrderBy(g => g.ChildName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        List<DocumentKind> documentsMissing = [];
        List<DocumentGap> documentsUnsigned = [];
        if (InspectionRules.LooksAtDocuments(centre.Province))
        {
            var centreEntity = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == centreId, cancellationToken);
            var documents = await DocumentService.LoadAsync(db, centreEntity, now, cancellationToken);
            documentsMissing = DocumentService.KindsIn(centre.Province).Where(k => documents.Current.All(d => d.Current.Kind != k)).ToList();
            documentsUnsigned = documents.Current
                .SelectMany(d => d.Families.Where(f => f.SignedAt is null)
                    .Select(f => new DocumentGap(d.Current.Kind, d.Current.Version, f.ChildId, f.ChildName, f.StartsOn, f.Unsigned)))
                .OrderBy(g => g.Kind).ThenBy(g => g.ChildName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        // Safety records: open now, or missed in the period.
        var occurrences = ((await new SeriousOccurrenceService(dbFactory, currentUser, time).ListAsync(centreId, cancellationToken))?.Occurrences ?? [])
            .Where(o => o.ItemsLeft > 0 || o.Countdown.State == CountdownState.Overdue)
            .Select(o => new OccurrenceGap(o.Id, SeriousOccurrenceRules.Describe(o.Category, o.Subcategory), o.OccurredAtUtc, o.ItemsLeft, o.Countdown))
            .ToList();
        var reportableIncidents = ((await new ReportableIncidentService(dbFactory, currentUser, time).ListAsync(centreId, cancellationToken))?.Incidents ?? [])
            .Where(i => i.ItemsLeft > 0)
            .Select(i => new ReportableIncidentGap(i.Id, ReportableIncidentRules.Describe(i.Kind), i.OccurredAtUtc, i.ItemsLeft, i.Standing))
            .ToList();
        var drillLog = await new DrillService(dbFactory, currentUser, time).LogAsync(centreId, cancellationToken);
        var drills = drillLog is null ? [] : InspectionRules.DrillGaps(drillLog.Statuses, from, to);
        var hazards = HazardRules.AppliesIn(centre.Province) ? await HazardGapsAsync(db, centreId, today, cancellationToken) : [];
        var emergencyRecords = await new EmergencyRecordService(dbFactory, currentUser, time).ForCentreAsync(centreId, cancellationToken);
        var plans = await IndividualPlanService.GapsAsync(db, centreId, today, cancellationToken);
        var allergyList = await AllergyListService.OfAsync(db, centreId, now, cancellationToken);
        var lateConcerns = await ParentConcernService.LateAsync(db, centreId, now, SetupAccess.CanManageOrganisation(currentUser.User), cancellationToken);
        var notCheckedOut = await CheckOutGapsAsync(db, centreId, zone, fromUtc, untilUtc < todayUtc ? untilUtc : todayUtc, roomNames, NameOf, cancellationToken);

        return new InspectionDashboard(
            centre.Id, centre.Name, centre.Province, centre.TimeZoneId, from, to, today, now,
            incidents, credentials, withoutInterval,
            gaps.OrderByDescending(g => g.Gap.FromUtc).ThenBy(g => g.ChildName, StringComparer.CurrentCultureIgnoreCase).ToList())
        {
            Immunizations = immunizations,
            Staffing = (staffing.GetValueOrDefault(centreId) ?? []).Where(l => l.IsProblem).ToList(),
            DocumentsMissing = documentsMissing,
            DocumentsUnsigned = documentsUnsigned,
            Occurrences = occurrences,
            ReportableIncidents = reportableIncidents,
            Drills = drills,
            Hazards = hazards,
            Plans = plans,
            AllergyList = allergyList is { IsRequired: true } or { Posted: not null } ? allergyList : null,
            LateConcerns = lateConcerns,
            NotCheckedOut = notCheckedOut,
            EmergencyRecords = emergencyRecords?.Gaps.Where(g => g.StartsOn is null).ToList(),
            Training = training,
        };
    }

    /// <summary>Open hazards, not common ones, whose families are still to be told on <paramref name="today"/>.</summary>
    private static async Task<List<HazardGap>> HazardGapsAsync(AlagaDbContext db, Guid centreId, DateOnly today, CancellationToken cancellationToken)
    {
        var hazards = await db.Hazards.AsNoTracking()
            .Where(h => h.CentreId == centreId)
            .Select(h => new
            {
                h.Id, h.Location, h.FoundOn, h.IsCommon,
                Told = db.HazardSteps.Any(s => s.HazardId == h.Id && s.Kind == HazardStepKind.FamiliesTold),
                Removed = db.HazardSteps.Any(s => s.HazardId == h.Id && s.Kind == HazardStepKind.Removed),
            })
            .ToListAsync(cancellationToken);
        return hazards
            .Where(h => !h.Removed && HazardRules.Notice(h.IsCommon, h.Told, today) == HazardNotice.Due)
            .OrderByDescending(h => h.FoundOn)
            .Select(h => new HazardGap(h.Id, h.Location, h.FoundOn))
            .ToList();
    }

    /// <summary>The children checked in on a day of the period before today and never checked out, newest day first.</summary>
    private static async Task<List<CheckOutGap>> CheckOutGapsAsync(
        AlagaDbContext db, Guid centreId, TimeZoneInfo zone, DateTimeOffset fromUtc, DateTimeOffset untilUtc,
        Dictionary<Guid, string> roomNames, Func<Guid, string> nameOf, CancellationToken cancellationToken)
    {
        if (untilUtc <= fromUtc)
        {
            return [];
        }
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.CentreId == centreId && e.StaffMemberId == null && e.OccurredAtUtc >= fromUtc && e.OccurredAtUtc < untilUtc)
            .Select(e => new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId))
            .ToListAsync(cancellationToken);
        var gaps = new List<CheckOutGap>();
        foreach (var day in events.GroupBy(e => TimesheetRules.LocalDay(e.OccurredAtUtc, zone)))
        {
            foreach (var (childId, presence) in InspectionRules.NeverCheckedOut(day))
            {
                gaps.Add(new CheckOutGap(childId, nameOf(childId), day.Key,
                    presence.RoomId is { } room ? roomNames.GetValueOrDefault(room) : null, presence.SinceUtc));
            }
        }
        return gaps.OrderByDescending(g => g.Day).ThenBy(g => g.ChildName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// A centre's naps and sleep checks around a period (a day either side, for a nap entered
    /// late), with every correction or removal of them however late it was made: what
    /// <see cref="DailyReport.Current"/> needs.
    /// </summary>
    private static async Task<List<ReportEntryRecord>> SleepRecordsAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset fromUtc, DateTimeOffset untilUtc, CancellationToken cancellationToken)
    {
        var entries = await db.ReportEntries.AsNoTracking()
            .Where(e => e.CentreId == centreId && (e.Kind == ReportEntryKind.Nap || e.Kind == ReportEntryKind.SleepCheck)
                && e.ReplacesEntryId == null && e.OccurredAtUtc >= fromUtc.AddDays(-1) && e.OccurredAtUtc < untilUtc.AddDays(1))
            .ToListAsync(cancellationToken);
        var ids = entries.Select(e => e.Id).ToList();
        while (ids.Count > 0)
        {
            var known = entries.Select(e => e.Id).ToHashSet();
            var later = await db.ReportEntries.AsNoTracking()
                .Where(e => e.CentreId == centreId && e.ReplacesEntryId != null && ids.Contains(e.ReplacesEntryId.Value))
                .ToListAsync(cancellationToken);
            later = later.Where(e => !known.Contains(e.Id)).ToList();
            entries.AddRange(later);
            ids = later.Select(e => e.Id).ToList();
        }
        return entries.Select(e => e.ToRecord()).ToList();
    }

    /// <summary>The children's check-ins, moves and check-outs around a period, and the undos of them, by child and local day.</summary>
    private static async Task<ILookup<(Guid ChildId, DateOnly Day), AttendanceRecord>> RoomingAsync(
        AlagaDbContext db, Guid centreId, List<Guid> childIds, DateTimeOffset fromUtc, DateTimeOffset untilUtc, CancellationToken cancellationToken)
    {
        var zoneId = await db.Centres.AsNoTracking().Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var zone = CentreTime.Zone(zoneId);
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.CentreId == centreId && e.ChildId != null && childIds.Contains(e.ChildId.Value)
                && e.OccurredAtUtc >= fromUtc.AddDays(-1) && e.OccurredAtUtc < untilUtc.AddDays(1))
            .Select(e => new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId))
            .ToListAsync(cancellationToken);
        // An undo may carry no child; find it by the event it takes back, and file it with that event.
        var eventIds = events.Select(e => e.Id).ToList();
        var undos = eventIds.Count == 0
            ? []
            : await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.CentreId == centreId && e.Kind == AttendanceKind.Undone && e.UndoesEventId != null && eventIds.Contains(e.UndoesEventId.Value))
                .Select(e => new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId))
                .ToListAsync(cancellationToken);
        var byId = events.ToDictionary(e => e.Id);
        return events.Where(e => e.Kind != AttendanceKind.Undone)
            .Concat(undos.Select(u => u with { ChildId = byId[u.UndoesEventId!.Value].ChildId, OccurredAtUtc = byId[u.UndoesEventId!.Value].OccurredAtUtc }))
            .ToLookup(e => (e.ChildId!.Value, TimesheetRules.LocalDay(e.OccurredAtUtc, zone)));
    }

    private async Task<TimeZoneInfo?> ZoneAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var zoneId = await db.Centres.AsNoTracking().Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        return zoneId is null || !StaffAccess.CanManage(currentUser.User, centreId) ? null : CentreTime.Zone(zoneId);
    }
}
