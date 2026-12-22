using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Staff;

/// <summary>Something about a centre's staff as a whole, for the Staff and Inspection pages.</summary>
/// <param name="IsProblem">Whether a rule isn't met, rather than only where the centre stands.</param>
public sealed record StaffingLine(string Text, bool IsProblem);

/// <summary>
/// What Alberta asks of a centre's staff (Alberta plan, task 7), from Schedule 1 of the Early Learning
/// and Child Care Regulation (Alta. Reg. 143/2008). It was read on Dec 22, 2026 in a daycare's copy
/// current to September 30, 2025 and is still to be compared with the King's Printer's (UNVERIFIED,
/// docs/STATUS.md); the province's Child Care Licensing Handbook (September 2025) agrees where it
/// covers the same rules.
/// <list type="bullet">
/// <item>Certificates: every educator in day care and out-of-school care holds Level 1, 2 or 3 (s. 29(1)),
/// and so does every staff member who looks after children in preschool care (s. 30.2(1)). Someone new
/// gets Level 1 within six months and isn't alone with children before then (ss. 29(2) and 30.2(2)).
/// The centre keeps evidence of each certification (s. 23(1)(c)).</item>
/// <item>The program supervisor of day care or out-of-school care holds Level 3 (s. 26(1) and (3)).</item>
/// <item>Record checks: a criminal record check with a vulnerable sector search, dated at most six
/// months before the first day, "and every 3 years after that date" (s. 25(1)(a)). Someone new, staff
/// or volunteer, brings it within eight weeks and isn't alone with children before that (s. 25(2)).</item>
/// <item>First aid: at least one in two primary staff members has it (s. 25(1)(b)), and at least one staff
/// member with it is on duty at all times (s. 25(3), <see cref="StaffingGuard"/>).</item>
/// <item>Under 18: never alone with children (s. 25(1)(a)), and supervised by an adult at Level 2 or
/// higher (s. 25(1.1)). A primary staff member is 16 or older (s. 1(i)).</item>
/// </list>
/// The readings an Alberta director still has to confirm are in docs/design/ratio-spec-alberta.md.
/// </summary>
public static class AlbertaStaffRules
{
    /// <summary>S. 25(2): "within 8 weeks".</summary>
    public const int RecordCheckGraceDays = 8 * 7;

    /// <summary>S. 25(1)(a): "every 3 years".</summary>
    public const int RecordCheckYears = 3;

    /// <summary>S. 25(1)(a): "dated not earlier than 6 months prior to the date of commencement".</summary>
    public const int RecordCheckMaxAgeMonths = 6;

    /// <summary>Ss. 29(2) and 30.2(2): "within 6 months of commencement".</summary>
    public const int FirstLevelGraceMonths = 6;

    /// <summary>S. 1(i): a primary staff member is "16 years of age or older".</summary>
    public const int YoungestEducatorAge = 16;

    /// <summary>The kinds of credential an Alberta centre keeps, in the order the page shows them. There is no offence declaration.</summary>
    public static readonly IReadOnlyList<StaffCredentialKind> Kinds =
        [StaffCredentialKind.EceCertificate, StaffCredentialKind.FirstAid, StaffCredentialKind.VulnerableSectorCheck];

    /// <summary>
    /// Educators: the kind of staff Alaga takes to be a "primary staff member". The program
    /// supervisor's duty is to supervise the program, so they are counted apart (s. 1(l)).
    /// </summary>
    public static bool IsEducator(StaffKind kind) => kind == StaffKind.Employee;

    /// <summary>The last day a new educator may have no certificate: six months after the first day.</summary>
    public static DateOnly FirstLevelDue(DateOnly firstDay) => firstDay.AddMonths(FirstLevelGraceMonths);

    /// <summary>
    /// The last day someone may have no record check: eight weeks after the first day, or their 18th
    /// birthday if that is later. Until then they are never alone with children anyway.
    /// </summary>
    public static DateOnly FirstRecordCheckDue(DateOnly firstDay, DateOnly? turnsEighteenOn)
    {
        var due = firstDay.AddDays(RecordCheckGraceDays);
        return turnsEighteenOn is { } birthday && birthday > due ? birthday : due;
    }

    /// <summary>Whether a check was already too old on the first day: dated more than six months before it.</summary>
    public static bool WasTooOld(DateOnly check, DateOnly? firstDay) =>
        firstDay is { } start && check < start.AddMonths(-RecordCheckMaxAgeMonths);

    /// <summary>
    /// When the next record check is due: three years after the last one. A first check brought in
    /// during the eight weeks' grace counts from the first day, so the next one isn't later than the
    /// regulation's "every 3 years after that date". That date can be read as the first day or as the
    /// check's own; this is the earlier of the two for a new person (an interpretation for the director).
    /// </summary>
    public static DateOnly NextRecordCheckDue(DateOnly? firstDay, DateOnly lastCheck)
    {
        var from = firstDay is { } start && lastCheck > start && lastCheck <= start.AddDays(RecordCheckGraceDays) ? start : lastCheck;
        return from.AddYears(RecordCheckYears);
    }

    /// <summary>S. 25(1)(b): one in two, rounded up, so 5 educators need 3.</summary>
    public static int FirstAidNeeded(int educators) => (educators + 1) / 2;

    /// <summary>
    /// Whether someone may be alone with children, for the classroom tablet: an adult, and, for someone
    /// new, with their record check in and, for an educator, a first certificate. After six months it is
    /// always true for an adult: by then a missing record is more likely one nobody typed in than one
    /// nobody has, and the Staff page flags it either way.
    /// </summary>
    public static bool MayBeAlone(StaffFacts facts, IReadOnlyCollection<CredentialRow> credentials, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(credentials);
        if (!facts.IsAdult(today))
        {
            return false;
        }
        if (facts.StartDate is not { } start || today > FirstLevelDue(start))
        {
            return true;
        }
        var hasCheck = CredentialRules.Latest(credentials, StaffCredentialKind.VulnerableSectorCheck) is { } check && !WasTooOld(check.IssuedOn, start);
        return hasCheck && (!IsEducator(facts.Kind) || StaffQualifications.LevelOf(facts.Qualification) is not null);
    }

    /// <summary>Where each kind of credential stands for a staff member, in <see cref="Kinds"/> order.</summary>
    public static IReadOnlyList<CredentialState> StatesOf(StaffFacts facts, IReadOnlyCollection<CredentialRow> credentials, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(credentials);
        return
        [
            Certificate(facts, CredentialRules.Latest(credentials, StaffCredentialKind.EceCertificate), today),
            FirstAid(facts, CredentialRules.Latest(credentials, StaffCredentialKind.FirstAid), today),
            RecordCheck(facts, CredentialRules.Latest(credentials, StaffCredentialKind.VulnerableSectorCheck), today),
        ];
    }

    private static CredentialState Certificate(StaffFacts facts, CredentialRow? latest, DateOnly today)
    {
        const StaffCredentialKind Kind = StaffCredentialKind.EceCertificate;
        var level = StaffQualifications.LevelOf(facts.Qualification);
        if (facts.Kind == StaffKind.Supervisor && facts.SupervisorNeedsLevel3 && level != 3)
        {
            return State(Kind, CredentialAlert.Missing, null,
                Words.Of("A program supervisor in daycare or out-of-school care is certified at Level 3 (Alta. Reg. 143/2008, Schedule 1, s. 26(1) and (3))."), latest);
        }
        if (!IsEducator(facts.Kind) && facts.Kind != StaffKind.Supervisor)
        {
            return State(Kind, CredentialAlert.None, null, Words.Of("Not needed for their kind of staff."), latest, needed: false);
        }
        if (level is null)
        {
            if (facts.StartDate is not { } start)
            {
                return State(Kind, CredentialAlert.Missing, null,
                    Words.Of("Not certified. Someone new needs Level 1 within six months of their first day, and may not be alone with children before they have it (Alta. Reg. 143/2008, Schedule 1, ss. 29(2) and 30.2(2)). Enter their first day on the Staff page to see the date."), latest);
            }
            var due = FirstLevelDue(start);
            return due < today
                ? State(Kind, CredentialAlert.Overdue, due,
                    Words.Of("Not certified. Level 1 was due by {0}, six months after the first day (Alta. Reg. 143/2008, Schedule 1, ss. 29(2) and 30.2(2)).", CredentialRules.Day(due)), latest)
                : State(Kind, CredentialRules.SoonOrNone(due, today), due,
                    Words.Of("Not certified yet. Level 1 is due by {0}, six months after the first day. Until they have it, they may not be alone with children (Alta. Reg. 143/2008, Schedule 1, ss. 29(2) and 30.2(2)).", CredentialRules.Day(due)), latest);
        }
        if (latest?.ExpiresOn is { } expires)
        {
            return CredentialRules.Dated(Kind, latest, expires, today,
                Words.Of("Expired {0}: look them up on the province's website before counting them as certified.", CredentialRules.Day(expires)),
                Words.Of("Expires {0}.", CredentialRules.Day(expires)), Words.Of("Valid until {0}.", CredentialRules.Day(expires))) with { Province = Provinces.Alberta };
        }
        if (latest is null && facts.QualificationReference is null)
        {
            return State(Kind, CredentialAlert.Missing, null,
                Words.Of("Recorded at Level {0}, with no certificate number. The centre keeps evidence of each educator's certification (Alta. Reg. 143/2008, Schedule 1, s. 23(1)(c)).", level), null);
        }
        return State(Kind, CredentialAlert.None, null,
            latest is null ? Words.Of("Level {0}, with the certificate number on the Staff page.", level) : Words.Of("Level {0}, with no expiry date.", level), latest);
    }

    /// <summary>
    /// First aid isn't asked of each person, so nobody is flagged for having none: the centre is, on the
    /// Staff page (<see cref="CentreLines"/>). A certificate about to expire is, to renew it in time, and
    /// one that has expired only while the centre has too few without it.
    /// </summary>
    private static CredentialState FirstAid(StaffFacts facts, CredentialRow? latest, DateOnly today)
    {
        const StaffCredentialKind Kind = StaffCredentialKind.FirstAid;
        if (latest is not { ExpiresOn: { } expires })
        {
            return State(Kind, CredentialAlert.None, null,
                Words.Of("None on file. Not everyone needs one: at least one in two educators does (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b))."), null, needed: false);
        }
        return expires < today
            ? State(Kind, facts.ShortOfFirstAid ? CredentialAlert.Overdue : CredentialAlert.None, expires,
                Words.Of("Expired {0}, so it no longer counts toward the one in two educators who need one (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).", CredentialRules.Day(expires)), latest)
            : State(Kind, CredentialRules.SoonOrNone(expires, today), expires,
                CredentialRules.SoonOrNone(expires, today) == CredentialAlert.DueSoon
                    ? Words.Of("Expires {0}.", CredentialRules.Day(expires))
                    : Words.Of("Valid until {0}.", CredentialRules.Day(expires)), latest);
    }

    private static CredentialState RecordCheck(StaffFacts facts, CredentialRow? latest, DateOnly today)
    {
        const StaffCredentialKind Kind = StaffCredentialKind.VulnerableSectorCheck;
        if (latest is not null && !WasTooOld(latest.IssuedOn, facts.StartDate))
        {
            var next = NextRecordCheckDue(facts.StartDate, latest.IssuedOn);
            return CredentialRules.Dated(Kind, latest, next, today,
                Words.Of("A new check was due by {0}: one is needed every three years (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).", CredentialRules.Day(next)),
                Words.Of("A new check is due by {0}.", CredentialRules.Day(next)),
                Words.Of("Dated {0}; a new check is due by {1}.", CredentialRules.Day(latest.IssuedOn), CredentialRules.Day(next))) with { Province = Provinces.Alberta };
        }
        // The province may exempt a preschool care program for its parent volunteers (s. 25(2.1)).
        var parents = facts.Kind == StaffKind.DutyParent
            ? " " + Words.Of("The province can exempt a preschool care program for its parent volunteers (s. 25(2.1)).")
            : "";
        var why = latest is null
            ? Words.Of("None on file.")
            : Words.Of("The one on file, dated {0}, was more than six months old on the first day (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).", CredentialRules.Day(latest.IssuedOn));
        if (facts.StartDate is not { } start)
        {
            if (facts.TurnsEighteenOn is { } eighteen && eighteen > today)
            {
                return UnderEighteen(eighteen);
            }
            return State(Kind, CredentialAlert.Missing, null,
                why + " " + Words.Of("Someone new brings one within eight weeks of their first day, and may not be alone with children before it is in (Alta. Reg. 143/2008, Schedule 1, s. 25(2)). Enter their first day on the Staff page to see the date.") + parents, latest);
        }
        var due = FirstRecordCheckDue(start, facts.TurnsEighteenOn);
        if (due < today)
        {
            return State(Kind, CredentialAlert.Overdue, due,
                why + " " + Words.Of("It was due by {0} (Alta. Reg. 143/2008, Schedule 1, s. 25(2)).", CredentialRules.Day(due)) + parents, latest);
        }
        if (due == facts.TurnsEighteenOn)
        {
            return UnderEighteen(due);
        }
        // From the first day it is flagged with its date, however far off: until it is in, the person
        // may not be alone with children.
        return State(Kind, start <= today ? CredentialAlert.DueSoon : CredentialRules.SoonOrNone(due, today), due,
            why + " " + Words.Of("Due by {0}, eight weeks after the first day. Until it is in, they may not be alone with children (Alta. Reg. 143/2008, Schedule 1, s. 25(2)).", CredentialRules.Day(due)) + parents, latest);

        CredentialState UnderEighteen(DateOnly birthday) =>
            State(Kind, CredentialRules.SoonOrNone(birthday, today), birthday,
                Words.Of("Under 18 until {0}, so never alone with children (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a) and (1.1)). They need a check by that day.", CredentialRules.Day(birthday)), latest);
    }

    /// <summary>
    /// Where the centre stands on first aid (s. 25(1)(b)) and on having a program supervisor at Level 3
    /// (s. 26(1)(a) and (3)(a)), from its staff who have started and haven't left.
    /// </summary>
    /// <param name="educators">How many educators there are.</param>
    /// <param name="withFirstAid">How many of them have a first aid certificate on file that is still valid.</param>
    /// <param name="needsSupervisor">Whether the centre runs day care or out-of-school care.</param>
    /// <param name="hasSupervisor">Whether a program supervisor at Level 3 is on staff.</param>
    public static IReadOnlyList<StaffingLine> CentreLines(int educators, int withFirstAid, bool needsSupervisor, bool hasSupervisor)
    {
        var lines = new List<StaffingLine>();
        if (needsSupervisor && !hasSupervisor)
        {
            lines.Add(new(Words.Of("No program supervisor at Level 3 is on staff. Daycare and out-of-school care must employ one (Alta. Reg. 143/2008, Schedule 1, s. 26(1) and (3))."), true));
        }
        if (educators > 0)
        {
            var needed = FirstAidNeeded(educators);
            lines.Add(new(
                Words.Of("First aid: valid certificates on file for {0} of {1} educators; at least {2} needed (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).", withFirstAid, educators, needed),
                withFirstAid < needed));
        }
        return lines;
    }

    private static CredentialState State(StaffCredentialKind kind, CredentialAlert alert, DateOnly? due, string text, CredentialRow? latest, bool needed = true) =>
        new(kind, needed, alert, due, text, latest) { Province = Provinces.Alberta };
}
