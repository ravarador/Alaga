using Alaga.Data.Entities;
using Alaga.Data.Rules;

namespace Alaga.Ratios;

/// <summary>
/// The live ratio guard (Milestone 1.2, task 2): rules R1 to R9 of docs/design/ratio-spec.md, as
/// plain functions of what a room holds now and the rule pack in force. No database, clock or
/// device code, so the web app and, later, the tablet app give the same answer.
/// The numbers come from the rule pack; the sources are the Ministry's Child Care Centre Licensing
/// Manual, Part 3 (https://www.ontario.ca/document/child-care-centre-licensing-manual/part-3-ratios-and-group-size)
/// and O. Reg. 137/15 (https://www.ontario.ca/laws/regulation/150137). Values from Schedules 1 and
/// 4 are UNVERIFIED against the regulation text until the advisor's review (docs/STATUS.md).
/// R10 (ratios hold off the premises too) needs no code here: children and staff signed out to a
/// trip are still counted as their room.
/// </summary>
public static class RatioGuard
{
    private const string RatioSource = "O. Reg. 137/15, s. 8(1) and Schedule 1.";
    private const string ReducedSource = "O. Reg. 137/15, s. 8(1) and (4).";
    private const string MixedAgeSource = "O. Reg. 137/15, s. 7(2) and s. 8(2) and (3).";
    private const string PremisesSource = "O. Reg. 137/15, s. 8(6).";
    private const string QualifiedSource = "O. Reg. 137/15, Schedule 1.";
    private const string FamilySource = "O. Reg. 137/15, s. 8.1 and Schedule 4.";

    /// <summary>
    /// R1: staff required for this many children at a ratio of <paramref name="staff"/> to
    /// <paramref name="children"/>, rounded up. Infants at 3:10: 4 infants need 2 staff.
    /// </summary>
    public static int StaffRequired(int childCount, int staff, int children)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(childCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(staff);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(children);
        return (childCount * staff + children - 1) / children;
    }

    /// <summary>
    /// R3: whether a person signed in to a room counts toward its ratio. Employees, students who
    /// are employees and duty parents count; the supervisor counts when R4 allows; volunteers,
    /// other students and resource consultants never do (s. 10, s. 11).
    /// </summary>
    public static bool Counts(AdultKind kind, bool supervisorCounts) => kind switch
    {
        AdultKind.Employee or AdultKind.EmployeeStudent or AdultKind.DutyParent => true,
        AdultKind.Supervisor => supervisorCounts,
        _ => false,
    };

    /// <summary>
    /// R4: whether the supervisor counts toward a ratio right now. Fewer than 5 full-time staff
    /// needed: all day. 5 or 6: no more than half the day's opening minutes. 7 or more: never.
    /// (s. 8(5); the manual, Part 3, read Dec 4, 2026. How "needed" and "half the day" are measured
    /// is an interpretation for the advisor, ratio-spec R4.)
    /// </summary>
    /// <param name="minutesCountedToday">How long the supervisor has already counted today.</param>
    /// <param name="openMinutesToday">The day's opening hours in minutes; 1,440 for a 24-hour centre.</param>
    public static bool SupervisorCounts(int fullTimeStaffNeeded, int minutesCountedToday, int openMinutesToday) =>
        fullTimeStaffNeeded switch
        {
            < 5 => true,
            <= 6 => minutesCountedToday * 2 < openMinutesToday,
            _ => false,
        };

    /// <summary>R4: full-time staff the centre needs, from each room's licensed capacity and its ratio (R1), added up.</summary>
    public static int FullTimeStaffNeeded(IEnumerable<(GuardRule Rule, int LicensedCapacity)> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return rooms.Sum(r => StaffRequired(r.LicensedCapacity, r.Rule.Staff, r.Rule.Children));
    }

    /// <summary>
    /// R8: how many younger children a group may hold with the director's approval: the rule's
    /// share of the room's licensed capacity, X.5 and up rounded up. The manual's example: 20% of
    /// a toddler room licensed for 13 is 2.6, so 3 infants.
    /// </summary>
    public static int YoungerChildrenAllowed(GuardRule rule, int licensedCapacity)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.MixedAgePercent is not { } percent)
        {
            return 0;
        }
        return (int)Math.Round(percent * licensedCapacity / 100m, MidpointRounding.AwayFromZero);
    }

    /// <summary>Checks one room now: R1, R2, R3, R5 and R8 (ratio-spec section 3).</summary>
    public static RoomVerdict Check(RoomNow room, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(rules);
        var findings = new List<Finding>();
        var own = rules.For(room.AgeGroup);
        var applied = MixedAgeRule(room, rules, own, findings);

        var childCount = room.Children.Count;
        var counting = room.Adults.Count(a => Counts(a.Kind, room.SupervisorCounts));
        var reducedUntil = ReducedRatioWindows.EndOfWindow(applied, room.Day, room.RestPeriod, room.LocalTime, room.IsOutdoors);
        var (ratioStaff, ratioChildren) = reducedUntil is null
            ? (applied.Staff, applied.Children)
            : (applied.ReducedStaff!.Value, applied.ReducedChildren!.Value);
        var required = StaffRequired(childCount, ratioStaff, ratioChildren);

        // R1.
        if (counting < required)
        {
            var reduced = reducedUntil is null ? "" : $", even at the reduced ratio of {ratioStaff}:{ratioChildren}";
            findings.Add(new Finding(
                "R1",
                $"{room.RoomName} needs {required} staff for {Count(childCount, "child", "children")}{reduced}; {counting} signed in.",
                reducedUntil is null ? RatioSource : ReducedSource));
            if (reducedUntil is null && WhyNotReduced(room, applied) is { } why)
            {
                findings.Add(new Finding("R5", why, ReducedSource, IsBreach: false));
            }
        }

        // R2.
        if (childCount > applied.MaxGroupSize)
        {
            findings.Add(new Finding(
                "R2",
                $"{room.RoomName} has {Count(childCount, "child", "children")}; {Article(AgeGroupNames.Describe(applied.AgeGroup))} group may have at most {applied.MaxGroupSize}.",
                RatioSource));
        }

        AddWhoCounts(room.Adults, room.SupervisorCounts, childCount, findings);

        var state = findings.Any(f => f.IsBreach) ? RoomState.Over
            : counting < StaffRequired(childCount + 1, ratioStaff, ratioChildren) || childCount + 1 > applied.MaxGroupSize ? RoomState.AtTheLimit
            : RoomState.Ok;
        var qualifiedPresent = room.Adults.Count(a => a.IsQualified && IsStaff(a.Kind));

        return new RoomVerdict(
            state, applied.AgeGroup, childCount, counting, required, applied.MaxGroupSize,
            reducedUntil is not null, reducedUntil, findings, qualifiedPresent);
    }

    /// <summary>
    /// R6: the minimum adults on the whole premises, whatever the rooms' ratios and during reduced
    /// ratios too. Two adults from 6 children who aren't in an infant group, or from 4 infants;
    /// otherwise one while any child is there. The centre needs the larger of the two (an
    /// interpretation for the advisor, ratio-spec R6). The adults may be staff who don't count
    /// toward a ratio, such as a cook.
    /// </summary>
    /// <param name="infants">Children present in infant groups.</param>
    /// <param name="otherChildren">Every other child present.</param>
    public static PremisesVerdict CheckPremises(int infants, int otherChildren, int adultsPresent, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        static int Needed(int count, int twoFrom) => count <= 0 ? 0 : count >= twoFrom ? 2 : 1;
        var required = Math.Max(Needed(otherChildren, rules.TwoAdultsFromChildren), Needed(infants, rules.TwoAdultsFromInfants));
        if (adultsPresent >= required)
        {
            return new PremisesVerdict(RoomState.Ok, required, adultsPresent, null);
        }
        var children = Count(infants + otherChildren, "child", "children");
        return new PremisesVerdict(RoomState.Over, required, adultsPresent, new Finding(
            "R6",
            $"The centre needs at least {Count(required, "adult", "adults")} on the premises for {children}; {adultsPresent} {(adultsPresent == 1 ? "is" : "are")} here.",
            PremisesSource));
    }

    /// <summary>
    /// R7: the qualified staff a room's enrolment needs: the staff its enrolment requires (R1) times
    /// the rule pack's qualified share, rounded down, and never fewer than 1 (an interpretation
    /// for the advisor, ratio-spec R7). A preschool group of 17 needs 3 staff, so 2 qualified.
    /// The manual says "employed for", so this is a staffing check, not a live alarm.
    /// </summary>
    public static QualifiedCheck CheckQualified(string roomName, GuardRule rule, int enrolled, int qualifiedEmployed)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var staff = StaffRequired(enrolled, rule.Staff, rule.Children);
        var needed = Math.Max(1, staff * rule.QualifiedStaff / rule.QualifiedStaffOf);
        if (qualifiedEmployed >= needed)
        {
            return new QualifiedCheck(true, enrolled, staff, needed, qualifiedEmployed, null);
        }
        return new QualifiedCheck(false, enrolled, staff, needed, qualifiedEmployed, new Finding(
            "R7",
            $"{roomName} needs {Count(needed, "qualified staff member", "qualified staff")} for {Count(enrolled, "child", "children")} enrolled; {qualifiedEmployed} assigned.",
            QualifiedSource));
    }

    /// <summary>
    /// R9: a family age group, under Schedule 4 rather than Schedule 1. Never reduced. "At the
    /// limit" means one more child of 24 months or older would break a rule (an interpretation:
    /// a younger child could break one sooner).
    /// </summary>
    public static FamilyGroupVerdict CheckFamilyGroup(FamilyGroupNow room, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(rules);
        var rule = rules.Family ?? throw new InvalidOperationException("The rule pack has no family age group rule.");
        var findings = new List<Finding>();
        var childCount = room.Children.Count;
        var under24 = room.Children.Count(c => c.AgeMonths < 24);
        var under12 = room.Children.Count(c => c.AgeMonths < rule.ThreeStaffUnderMonths);
        var counting = room.Adults.Count(a => Counts(a.Kind, room.SupervisorCounts));
        var required = FamilyStaffRequired(rule, childCount, under24, under12);
        var qualifiedRequired = required == 0 ? 0 : required < 3 ? 1 : 2;

        if (counting < required)
        {
            findings.Add(new Finding(
                "R9",
                $"{room.RoomName} needs {required} staff for {Count(childCount, "child", "children")}, {under24} under 24 months; {counting} signed in.",
                FamilySource));
        }
        if (childCount > rule.MaxChildren)
        {
            findings.Add(new Finding(
                "R9",
                $"{room.RoomName} has {Count(childCount, "child", "children")}; a family age group may have at most {rule.MaxChildren}.",
                FamilySource));
        }
        if (under24 > rule.MaxUnder24Months)
        {
            findings.Add(new Finding(
                "R9",
                $"{room.RoomName} has {under24} children under 24 months; a family age group may have at most {rule.MaxUnder24Months}.",
                FamilySource));
        }
        AddWhoCounts(room.Adults, room.SupervisorCounts, childCount, findings);

        var state = findings.Any(f => f.IsBreach) ? RoomState.Over
            : counting < FamilyStaffRequired(rule, childCount + 1, under24, under12) || childCount + 1 > rule.MaxChildren ? RoomState.AtTheLimit
            : RoomState.Ok;
        var qualifiedPresent = room.Adults.Count(a => a.IsQualified && IsStaff(a.Kind));
        return new FamilyGroupVerdict(state, childCount, under24, counting, required, qualifiedRequired, qualifiedPresent, findings);
    }

    /// <summary>
    /// R9's staffing lines. They overlap at exactly 6 children; at 6, one staff is enough only if
    /// no more than 3 are under 24 months (an interpretation for the advisor, ratio-spec R9).
    /// </summary>
    private static int FamilyStaffRequired(FamilyGroupRule rule, int childCount, int under24, int under12) =>
        childCount == 0 ? 0
        : childCount > rule.ThreeStaffAboveChildren && under12 > 0 ? 3
        : childCount <= rule.OneStaffMaxChildren && under24 <= rule.OneStaffMaxUnder24Months ? 1
        : 2;

    /// <summary>
    /// R8: the rule that sets the ratio. A room's own, unless it holds children younger than its
    /// age group: without the director's approval that is a breach, and past the approval's limit
    /// the youngest child's age group sets the ratio and maximum for the whole room (s. 7(2)).
    /// The kindergarten limit's extra conditions (children turning 3 that year, care from the first
    /// school day) aren't checked: the guard knows ages, not the school calendar.
    /// </summary>
    private static GuardRule MixedAgeRule(RoomNow room, GuardRules rules, GuardRule own, List<Finding> findings)
    {
        var younger = room.Children.Where(c => c.AgeMonths < own.MinAgeMonths).ToList();
        if (younger.Count == 0)
        {
            return own;
        }
        var youngest = GroupFor(rules, younger.Min(c => c.AgeMonths)) ?? own;
        var ownWords = AgeGroupNames.Describe(own.AgeGroup);
        var youngestWords = AgeGroupNames.Describe(youngest.AgeGroup);
        var youngerText = Count(younger.Count, "child", "children") + $" younger than {Article(ownWords)} group";

        if (room.MixedAgeApproval is null || own.MixedAgePercent is null)
        {
            findings.Add(new Finding(
                "R8",
                $"{room.RoomName} has {youngerText}. {Capitalised(Article(ownWords))} group may include younger children only with the Ministry director's approval; until then {youngestWords} rules apply to the whole room.",
                MixedAgeSource));
            return youngest;
        }

        var allowed = YoungerChildrenAllowed(own, room.LicensedCapacity);
        if (younger.Count <= allowed)
        {
            return own;
        }
        findings.Add(new Finding(
            "R8",
            $"{room.RoomName} has {youngerText}, more than the {allowed} its approval allows ({own.MixedAgePercent}% of {room.LicensedCapacity}), so {youngestWords} rules apply to the whole room.",
            MixedAgeSource,
            IsBreach: false));
        return youngest;
    }

    /// <summary>
    /// The age group a child of this age belongs to: of the groups whose range holds the age, the
    /// one that starts latest, because Schedule 1's ranges overlap (a 50-month-old is kindergarten
    /// age as well as preschool age).
    /// </summary>
    private static GuardRule? GroupFor(GuardRules rules, int ageMonths) =>
        rules.Rules
            .Where(r => ageMonths >= r.MinAgeMonths && ageMonths < r.MaxAgeMonths)
            .MaxBy(r => r.MinAgeMonths);

    /// <summary>Why a room broken on R1 isn't on a reduced ratio, when it would have been in a window.</summary>
    private static string? WhyNotReduced(RoomNow room, GuardRule applied)
    {
        var anyGroup = applied with { ReducedStaff = 1, ReducedChildren = 1 };
        if (ReducedRatioWindows.EndOfWindow(anyGroup, room.Day, room.RestPeriod, room.LocalTime, isOutdoors: false) is null)
        {
            return null;
        }
        if (!applied.MayBeReduced)
        {
            return $"{Capitalised(Article(AgeGroupNames.Describe(applied.AgeGroup)))} group never runs at a reduced ratio.";
        }
        return room.IsOutdoors ? "No group runs at a reduced ratio outdoors." : null;
    }

    /// <summary>R3: notes on people who don't count, and the breach when children are left with only them.</summary>
    private static void AddWhoCounts(IReadOnlyList<AdultInRoom> adults, bool supervisorCounts, int childCount, List<Finding> findings)
    {
        foreach (var group in adults.Where(a => !Counts(a.Kind, supervisorCounts)).GroupBy(a => a.Kind).OrderBy(g => g.Key))
        {
            var n = group.Count();
            var (message, source) = group.Key switch
            {
                AdultKind.Supervisor => ("The supervisor doesn't count toward the ratio right now.", "O. Reg. 137/15, s. 8(5)."),
                AdultKind.Volunteer => ($"{Count(n, "volunteer", "volunteers")} signed in {(n == 1 ? "doesn't" : "don't")} count toward the ratio.", "O. Reg. 137/15, s. 11."),
                AdultKind.Student => ($"{Count(n, "student", "students")} who {(n == 1 ? "isn't an employee doesn't" : "aren't employees don't")} count toward the ratio.", "O. Reg. 137/15, s. 11."),
                _ => ($"{Count(n, "resource consultant", "resource consultants")} signed in {(n == 1 ? "doesn't" : "don't")} count toward the ratio.", "O. Reg. 137/15, s. 10."),
            };
            findings.Add(new Finding("R3", message, source, IsBreach: false));
        }

        if (childCount > 0
            && !adults.Any(a => IsStaff(a.Kind))
            && adults.Any(a => a.Kind is AdultKind.Volunteer or AdultKind.Student))
        {
            findings.Add(new Finding(
                "R3",
                "Children are left with only a volunteer or a student who isn't an employee.",
                "O. Reg. 137/15, s. 11(1)."));
        }
    }

    /// <summary>Employees of any kind, the supervisor included whether or not they count right now.</summary>
    private static bool IsStaff(AdultKind kind) =>
        kind is AdultKind.Employee or AdultKind.Supervisor or AdultKind.EmployeeStudent or AdultKind.DutyParent;

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    /// <summary>"an infant", "a toddler": every age group's name starts with a letter whose sound is its own.</summary>
    private static string Article(string words) => ("aeiou".Contains(words[0], StringComparison.Ordinal) ? "an " : "a ") + words;

    private static string Capitalised(string words) => char.ToUpperInvariant(words[0]) + words[1..];
}
