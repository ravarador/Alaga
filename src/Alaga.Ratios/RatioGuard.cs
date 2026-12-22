using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios.Localization;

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
/// <para>
/// Since the Alberta plan's task 4, how the rules work is the rule pack's too: whose age sets the
/// ratio in a mixed group, when it is reduced, and who counts. Alberta's rules, their sources and
/// the readings still to be confirmed are in docs/design/ratio-spec-alberta.md.
/// </para>
/// </summary>
public static class RatioGuard
{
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
    /// <param name="parentVolunteersCount">Whether parents do in this group (<see cref="GuardRule.ParentVolunteersCount"/>): in Alberta, only in preschool care.</param>
    public static bool Counts(AdultKind kind, bool supervisorCounts, bool parentVolunteersCount = true) => kind switch
    {
        AdultKind.Employee or AdultKind.EmployeeStudent => true,
        AdultKind.DutyParent => parentVolunteersCount,
        AdultKind.Supervisor => supervisorCounts,
        _ => false,
    };

    /// <summary>
    /// R4: whether the supervisor counts toward a ratio right now, in a group where they don't
    /// always count. Ontario: with fewer than 5 full-time staff needed, all day; 5 or 6, no more than
    /// half the day's opening minutes; 7 or more, never. (s. 8(5); the manual, Part 3, read Dec 4,
    /// 2026. How "needed" and "half the day" are measured is an interpretation for the advisor,
    /// ratio-spec R4.) Alberta: with fewer than 7, all day (Schedule 1, s. 27(6)). With 7 or more, only
    /// while children are dropped off or picked up or another staff member is unexpectedly absent
    /// (s. 27(7)), which a tablet can't know: the room then says so in a note.
    /// </summary>
    /// <param name="minutesCountedToday">How long the supervisor has already counted today.</param>
    /// <param name="openMinutesToday">The day's opening hours in minutes; 1,440 for a 24-hour centre.</param>
    public static bool SupervisorCounts(int fullTimeStaffNeeded, int minutesCountedToday, int openMinutesToday, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return fullTimeStaffNeeded < rules.SupervisorAllDayBelow
            || (fullTimeStaffNeeded < rules.SupervisorHalfDayBelow && minutesCountedToday * 2 < openMinutesToday);
    }

    /// <summary>R4: full-time staff the centre needs, from each room's licensed capacity and its ratio (R1), added up.</summary>
    public static int FullTimeStaffNeeded(IEnumerable<(GuardRule Rule, int LicensedCapacity)> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return rooms.Sum(r => StaffRequired(r.LicensedCapacity, r.Rule.Staff, r.Rule.Children));
    }

    /// <summary>
    /// The same, for the supervisor of one age group's program: in Alberta the number is what "the
    /// licensed capacity of the program" needs (Schedule 1, s. 27(6)), so a centre's out-of-school
    /// rooms don't add to its day care's. Ontario's rules have no programs: every room counts.
    /// </summary>
    public static int FullTimeStaffNeeded(AgeGroup ageGroup, IEnumerable<(AgeGroup AgeGroup, int LicensedCapacity)> rooms, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(rules);
        return FullTimeStaffNeeded(rooms
            .Where(r => AgeGroups.ProgramOf(r.AgeGroup) == AgeGroups.ProgramOf(ageGroup))
            .Select(r => (rules.For(r.AgeGroup), r.LicensedCapacity)));
    }

    /// <summary>
    /// How many infants a centre cares for, for the rule that keeps them out of mixed groups. The
    /// regulation counts the infants a centre provides day care to (Schedule 1, s. 27(4)) and the
    /// handbook the ones it is licensed for, so this is the larger: its infant rooms' places, or the
    /// children under the infant age.
    /// </summary>
    /// <param name="agesInMonths">The ages of the centre's children.</param>
    public static int InfantsAtCentre(IEnumerable<(AgeGroup AgeGroup, int LicensedCapacity)> rooms, IEnumerable<int> agesInMonths, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(agesInMonths);
        ArgumentNullException.ThrowIfNull(rules);
        var under = rules.Rules.Where(r => AgeGroups.IsInfant(r.AgeGroup)).Select(r => r.MaxAgeMonths).DefaultIfEmpty(0).Max();
        return Math.Max(
            rooms.Where(r => AgeGroups.IsInfant(r.AgeGroup)).Sum(r => r.LicensedCapacity),
            agesInMonths.Count(m => m < under));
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
        var sources = RatioSources.For(rules.Province, room.AgeGroup);
        var applied = own.MixedAges == MixedAges.OwnWithApproval
            ? MixedAgeRule(room, rules, own, sources, findings)
            : RuleByAges(room, rules, own, sources, findings);

        var childCount = room.Children.Count;
        var supervisorCounts = room.SupervisorCounts || own.SupervisorAlwaysCounts;
        var counting = room.Adults.Count(a => Counts(a.Kind, supervisorCounts, own.ParentVolunteersCount));
        var restOnly = rules.ReducedRatios == ReducedRatios.RestOnly;
        var (isReduced, reducedUntil) = restOnly
            ? RestRatio.Now(applied, room.RestPeriod, room.LocalTime, room.Children)
            : ReducedRatioWindows.EndOfWindow(applied, room.Day, room.RestPeriod, room.LocalTime, room.IsOutdoors) is { } until
                ? (true, until)
                : (false, (TimeOnly?)null);
        var (ratioStaff, ratioChildren) = isReduced
            ? (applied.ReducedStaff!.Value, applied.ReducedChildren!.Value)
            : (applied.Staff, applied.Children);
        var required = StaffRequired(childCount, ratioStaff, ratioChildren);

        // R1.
        if (counting < required)
        {
            findings.Add(new Finding(
                "R1",
                !isReduced
                    ? Words.Of("{0} needs {1} staff for {2}; {3} signed in.", room.RoomName, required, Children(childCount), counting)
                    : restOnly
                        ? Words.Of("{0} needs {1} staff for {2}, even at the rest ratio of {3}:{4}; {5} signed in.",
                            room.RoomName, required, Children(childCount), ratioStaff, ratioChildren, counting)
                        : Words.Of("{0} needs {1} staff for {2}, even at the reduced ratio of {3}:{4}; {5} signed in.",
                            room.RoomName, required, Children(childCount), ratioStaff, ratioChildren, counting),
                isReduced ? sources.Reduced : sources.Ratio));
            if (!isReduced && (restOnly ? WhyNotAtRest(room, applied) : WhyNotReduced(room, applied)) is { } why)
            {
                findings.Add(new Finding("R5", why, sources.Reduced, IsBreach: false));
            }
        }

        // R2.
        if (childCount > applied.MaxGroupSize)
        {
            findings.Add(new Finding(
                "R2",
                Words.Of("{0} has {1}; {2} may have at most {3}.", room.RoomName, Children(childCount), AgeGroupNames.Group(applied.AgeGroup), applied.MaxGroupSize),
                sources.Ratio));
        }

        AddWhoCounts(room.Adults, supervisorCounts, own.ParentVolunteersCount, childCount, rules.Province, sources, findings);
        AddNobodyMayBeAlone(room.Adults, childCount, sources, findings);

        var state = findings.Any(f => f.IsBreach) ? RoomState.Over
            : counting < StaffRequired(childCount + 1, ratioStaff, ratioChildren) || childCount + 1 > applied.MaxGroupSize ? RoomState.AtTheLimit
            : RoomState.Ok;
        var qualifiedPresent = room.Adults.Count(a => a.IsQualified && IsStaff(a.Kind));

        return new RoomVerdict(
            state, applied.AgeGroup, childCount, counting, required, applied.MaxGroupSize,
            isReduced, reducedUntil, findings, qualifiedPresent);
    }

    /// <summary>
    /// R6: the minimum adults on the whole premises, whatever the rooms' ratios and during reduced
    /// ratios too. Two adults from 6 children who aren't in an infant group, or from 4 infants;
    /// otherwise one while any child is there. The centre needs the larger of the two (an
    /// interpretation for the advisor, ratio-spec R6). The adults may be staff who don't count
    /// toward a ratio, such as a cook. Where the pack has no number for infants, every child
    /// counts together (Alberta: two adult staff members from 7 children, Schedule 1, s. 28(1)).
    /// </summary>
    /// <param name="infants">Children present in infant groups.</param>
    /// <param name="otherChildren">Every other child present.</param>
    /// <param name="adultsPresent">The adults who count, from <see cref="AdultsOnPremises"/>.</param>
    public static PremisesVerdict CheckPremises(int infants, int otherChildren, int adultsPresent, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        static int Needed(int count, int twoFrom) => count <= 0 ? 0 : count >= twoFrom ? 2 : 1;
        var required = rules.TwoAdultsFromInfants is { } twoFromInfants
            ? Math.Max(Needed(otherChildren, rules.TwoAdultsFromChildren), Needed(infants, twoFromInfants))
            : Needed(infants + otherChildren, rules.TwoAdultsFromChildren);
        if (adultsPresent >= required)
        {
            return new PremisesVerdict(RoomState.Ok, required, adultsPresent, null);
        }
        var children = Children(infants + otherChildren);
        var here = Count(adultsPresent, Words.Of("{0} is here"), Words.Of("{0} are here"));
        return new PremisesVerdict(RoomState.Over, required, adultsPresent, new Finding(
            "R6",
            rules.AdultsMustBeStaff
                ? Words.Of("The centre needs at least {0} on duty for {1}; {2}.",
                    Count(required, Words.Of("{0} adult staff member"), Words.Of("{0} adult staff members")), children, here)
                : Words.Of("The centre needs at least {0} on the premises for {1}; {2}.",
                    Count(required, Words.Of("{0} adult"), Words.Of("{0} adults")), children, here),
            RatioSources.For(rules.Province).Premises));
    }

    /// <summary>
    /// R6: whether a person is one of the adults on the premises. Ontario: anyone signed in. Alberta:
    /// staff members, whether or not they count toward a ratio, but not volunteers, students who
    /// aren't employees or visiting consultants (Schedule 1, s. 28(1)). A parent volunteer is one in
    /// preschool care (s. 28(2)).
    /// </summary>
    /// <param name="kind">What they are for counting, or null for other staff, such as a cook.</param>
    /// <param name="parentVolunteersCount">Whether every child here is in a group whose parents count (<see cref="GuardRule.ParentVolunteersCount"/>).</param>
    public static bool CountsOnPremises(AdultKind? kind, bool parentVolunteersCount, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return !rules.AdultsMustBeStaff
            || kind is null or AdultKind.Employee or AdultKind.Supervisor or AdultKind.EmployeeStudent
            || (kind == AdultKind.DutyParent && parentVolunteersCount);
    }

    /// <summary>
    /// R6: how many adults on the premises the people here make. Ontario: everyone signed in. Alberta:
    /// the staff members (<see cref="CountsOnPremises"/>) who are 18 or older. In preschool care the two
    /// needed are staff members "at least one of whom is an adult" (Schedule 1, s. 28(1)(c)), so while
    /// every child here is in preschool care, one adult lets the staff under 18 count too.
    /// </summary>
    /// <param name="people">Each person here: what they are for counting (null for other staff, such as a cook), and whether they are 18 or older.</param>
    /// <param name="preschoolCareOnly">Whether every child here is in a group whose parents count (<see cref="GuardRule.ParentVolunteersCount"/>).</param>
    public static int AdultsOnPremises(IEnumerable<(AdultKind? Kind, bool IsAdult)> people, bool preschoolCareOnly, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(rules);
        var counting = people.Where(p => CountsOnPremises(p.Kind, preschoolCareOnly, rules)).ToList();
        var adults = counting.Count(p => p.IsAdult);
        return !rules.AdultsMustBeStaff || (preschoolCareOnly && adults > 0) ? counting.Count : adults;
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
            Words.Of("{0} needs {1} for {2} enrolled; {3} assigned.",
                roomName, Count(needed, Words.Of("{0} qualified staff member"), Words.Of("{0} qualified staff")), Children(enrolled), qualifiedEmployed),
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
                Words.Of("{0} needs {1} staff for {2}, {3} under 24 months; {4} signed in.", room.RoomName, required, Children(childCount), under24, counting),
                FamilySource));
        }
        if (childCount > rule.MaxChildren)
        {
            findings.Add(new Finding(
                "R9",
                Words.Of("{0} has {1}; a family age group may have at most {2}.", room.RoomName, Children(childCount), rule.MaxChildren),
                FamilySource));
        }
        if (under24 > rule.MaxUnder24Months)
        {
            findings.Add(new Finding(
                "R9",
                Words.Of("{0} has {1} children under 24 months; a family age group may have at most {2}.", room.RoomName, under24, rule.MaxUnder24Months),
                FamilySource));
        }
        AddWhoCounts(room.Adults, room.SupervisorCounts, parentVolunteersCount: true, childCount, rules.Province, RatioSources.For(rules.Province), findings);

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
    private static GuardRule MixedAgeRule(RoomNow room, GuardRules rules, GuardRule own, RatioSources sources, List<Finding> findings)
    {
        var younger = room.Children.Where(c => c.AgeMonths < own.MinAgeMonths).ToList();
        if (younger.Count == 0)
        {
            return own;
        }
        var youngest = GroupFor(rules, younger.Min(c => c.AgeMonths)) ?? own;
        var ownGroup = AgeGroupNames.Group(own.AgeGroup);
        var youngestWords = AgeGroupNames.Describe(youngest.AgeGroup);
        var youngerText = Words.Of("{0} younger than {1}", Children(younger.Count), ownGroup);

        if (room.MixedAgeApproval is null || own.MixedAgePercent is null)
        {
            findings.Add(new Finding(
                "R8",
                Words.Of("{0} has {1}. {2} may include younger children only with the Ministry director's approval; until then {3} rules apply to the whole room.",
                    room.RoomName, youngerText, Capitalised(ownGroup), youngestWords),
                sources.MixedAges));
            return youngest;
        }

        var allowed = YoungerChildrenAllowed(own, room.LicensedCapacity);
        if (younger.Count <= allowed)
        {
            return own;
        }
        findings.Add(new Finding(
            "R8",
            Words.Of("{0} has {1}, more than the {2} its approval allows ({3}% of {4}), so {5} rules apply to the whole room.",
                room.RoomName, youngerText, allowed, own.MixedAgePercent, room.LicensedCapacity, youngestWords),
            sources.MixedAges,
            IsBreach: false));
        return youngest;
    }

    /// <summary>
    /// R8 where the children's own ages pick the rule, whatever the room is for (Alberta). Each child
    /// belongs to an age group of the room's program: day care, out-of-school care or preschool care.
    /// <list type="bullet">
    /// <item>Day care: the group most of the children are in sets the ratio, and the largest group
    /// with it (Schedule 1, s. 27(3)); the younger of two equal groups (the province's licensing
    /// handbook, September 2025, "Mixed-age groups"). When there are three or more and none has over
    /// half, there is no majority to go by, so the youngest child's (an interpretation).</item>
    /// <item>Preschool care: the youngest child's (<see cref="MixedAges.Youngest"/>).</item>
    /// <item>Out-of-school care has one age group, so its rule never changes.</item>
    /// </list>
    /// A child younger than the program takes has no ratio there: that is a breach, and the room goes
    /// by the program's youngest group. The oldest group has no upper age.
    /// </summary>
    private static GuardRule RuleByAges(RoomNow room, GuardRules rules, GuardRule own, RatioSources sources, List<Finding> findings)
    {
        if (room.Children.Count == 0)
        {
            return own;
        }
        var program = AgeGroups.ProgramOf(own.AgeGroup);
        var groups = rules.Rules.Where(r => AgeGroups.ProgramOf(r.AgeGroup) == program).OrderBy(r => r.MinAgeMonths).ToList();
        var here = room.Children
            .GroupBy(c => groups.LastOrDefault(g => g.MinAgeMonths <= c.AgeMonths) ?? groups[0])
            .OrderBy(g => g.Key.MinAgeMonths)
            .Select(g => (Rule: g.Key, Children: g.Count()))
            .ToList();
        AddTooYoung(room, groups[0], program, sources, findings);
        AddInfantsApart(room, rules, here, sources, findings);

        var youngest = here[0].Rule;
        if (own.MixedAges == MixedAges.Youngest)
        {
            if (youngest != own)
            {
                findings.Add(new Finding(
                    "R8",
                    Words.Of("{0} follows the ratio for {1}: its youngest children are that age.", room.RoomName, AgeGroupNames.Group(youngest.AgeGroup)),
                    sources.MixedAges,
                    IsBreach: false));
            }
            return youngest;
        }

        var majority = here.Where(g => g.Children * 2 > room.Children.Count).Select(g => g.Rule).FirstOrDefault();
        var applied = majority ?? youngest;
        if (applied != own)
        {
            findings.Add(new Finding(
                "R8",
                majority is not null
                    ? Words.Of("{0} follows the ratio for {1}: {2} of its {3} children are that age.",
                        room.RoomName, AgeGroupNames.Group(applied.AgeGroup), here.First(g => g.Rule == applied).Children, room.Children.Count)
                    : Words.Of("{0} follows the ratio for {1}, the youngest here: no age group has more than half of the children.",
                        room.RoomName, AgeGroupNames.Group(applied.AgeGroup)),
                sources.MixedAges,
                IsBreach: false));
        }
        return applied;
    }

    /// <summary>
    /// Children younger than the room's program takes: preschool care is for children of 19 months
    /// and older, and out-of-school care for kindergarten and school-aged children, who are 4 or
    /// older (Schedule 1, s. 1, the definitions). The rules have no ratio for them there.
    /// </summary>
    private static void AddTooYoung(RoomNow room, GuardRule youngest, CareProgram? program, RatioSources sources, List<Finding> findings)
    {
        var tooYoung = room.Children.Count(c => c.AgeMonths < youngest.MinAgeMonths);
        if (tooYoung > 0 && program is { } name)
        {
            findings.Add(new Finding(
                "R8",
                youngest.MinAgeMonths % 12 == 0
                    ? Words.Of("{0} has {1} under {2} years. {3} is for children that age and older.", room.RoomName, Children(tooYoung), youngest.MinAgeMonths / 12, AgeGroupNames.Program(name))
                    : Words.Of("{0} has {1} under {2} months. {3} is for children that age and older.", room.RoomName, Children(tooYoung), youngest.MinAgeMonths, AgeGroupNames.Program(name)),
                sources.Programs));
        }
    }

    /// <summary>
    /// Infants in a mixed group in the hours the rules keep them apart, at a centre with enough
    /// infants for the rule to apply and no exemption. The two infant groups are two age groups of the
    /// regulation's table, so they are apart from each other too, as the province's chart of February
    /// 2021 shows (only the groups from 19 months on are marked as ones that may mix all day).
    /// </summary>
    private static void AddInfantsApart(RoomNow room, GuardRules rules, List<(GuardRule Rule, int Children)> here, RatioSources sources, List<Finding> findings)
    {
        var infants = here.Where(g => AgeGroups.IsInfant(g.Rule.AgeGroup)).Sum(g => g.Children);
        if (rules.InfantsApart is { } apart && here.Count > 1 && infants > 0
            && room.InfantsAtCentre >= apart.FromInfants && room.MixedAgeApproval is null
            && room.LocalTime >= apart.From && room.LocalTime < apart.Until)
        {
            findings.Add(new Finding(
                "R8",
                Words.Of("{0} has {1} in a group of mixed ages. From {2} to {3}, a centre with {4} or more infants keeps each infant age group on its own, unless it has an exemption.",
                    room.RoomName, Count(infants, Words.Of("{0} infant"), Words.Of("{0} infants")),
                    Dates.Format(apart.From, "h:mm tt"), Dates.Format(apart.Until, "h:mm tt"), apart.FromInfants),
                sources.InfantsApart));
        }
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
            return Words.Of("{0} never runs at a reduced ratio.", Capitalised(AgeGroupNames.Group(applied.AgeGroup)));
        }
        return room.IsOutdoors ? Words.Of("No group runs at a reduced ratio outdoors.") : null;
    }

    /// <summary>Why a room broken on R1 isn't on its rest ratio, in its rest period: a child is up.</summary>
    private static string? WhyNotAtRest(RoomNow room, GuardRule applied)
    {
        var up = room.Children.Count(c => c.IsResting == false);
        return applied.MayBeReduced && up > 0 && RestRatio.IsIn(room.RestPeriod, room.LocalTime)
            ? Count(up,
                Words.Of("The rest ratio doesn't apply while {0} child is up."),
                Words.Of("The rest ratio doesn't apply while {0} children are up."))
            : null;
    }

    /// <summary>R3: notes on people who don't count, and the breach when children are left with only them.</summary>
    private static void AddWhoCounts(
        IReadOnlyList<AdultInRoom> adults, bool supervisorCounts, bool parentVolunteersCount, int childCount,
        string province, RatioSources sources, List<Finding> findings)
    {
        var isAlberta = province == Provinces.Alberta;
        foreach (var group in adults.Where(a => !Counts(a.Kind, supervisorCounts, parentVolunteersCount)).GroupBy(a => a.Kind).OrderBy(g => g.Key))
        {
            var n = group.Count();
            var (message, source) = group.Key switch
            {
                AdultKind.Supervisor when isAlberta => (Words.Of("The supervisor counts toward the ratio only while children are being dropped off or picked up, or when another staff member is unexpectedly absent."), sources.Supervisor),
                AdultKind.Supervisor => (Words.Of("The supervisor doesn't count toward the ratio right now."), sources.Supervisor),
                AdultKind.DutyParent => (Count(n, Words.Of("{0} parent volunteer signed in doesn't count toward the ratio."), Words.Of("{0} parent volunteers signed in don't count toward the ratio.")), sources.Volunteers),
                AdultKind.Volunteer => (Count(n, Words.Of("{0} volunteer signed in doesn't count toward the ratio."), Words.Of("{0} volunteers signed in don't count toward the ratio.")), sources.Volunteers),
                AdultKind.Student => (Count(n, Words.Of("{0} student who isn't an employee doesn't count toward the ratio."), Words.Of("{0} students who aren't employees don't count toward the ratio.")), sources.Volunteers),
                _ => (Count(n, Words.Of("{0} resource consultant signed in doesn't count toward the ratio."), Words.Of("{0} resource consultants signed in don't count toward the ratio.")), sources.Consultants),
            };
            findings.Add(new Finding("R3", message, source, IsBreach: false));
        }

        // Ontario forbids it outright (s. 11(1)). In Alberta the ratio itself already asks for staff who count.
        if (province == Provinces.Ontario
            && childCount > 0
            && !adults.Any(a => IsStaff(a.Kind))
            && adults.Any(a => a.Kind is AdultKind.Volunteer or AdultKind.Student))
        {
            findings.Add(new Finding(
                "R3",
                Words.Of("Children are left with only a volunteer or a student who isn't an employee."),
                "O. Reg. 137/15, s. 11(1)."));
        }
    }

    /// <summary>
    /// A note when everyone signed in to a room with children is someone who may not be alone with
    /// them (Alberta: <see cref="AdultInRoom.MayBeAlone"/>). A note and not a breach: the rule is about
    /// care without "regular monitoring, support, and guidance" from someone on duty (the licensing
    /// handbook, "Unsupervised access to children"), which a tablet can't see. It doesn't say why: the
    /// tablet is in the room, and the reason is on the person's page in the office.
    /// </summary>
    private static void AddNobodyMayBeAlone(IReadOnlyList<AdultInRoom> adults, int childCount, RatioSources sources, List<Finding> findings)
    {
        if (childCount > 0 && adults.Count > 0 && adults.All(a => !a.MayBeAlone))
        {
            findings.Add(new Finding(
                "R11",
                adults.Count == 1
                    ? Words.Of("{0} may not be alone with the children yet: another staff member has to supervise this room too.", adults[0].Name)
                    : Words.Of("None of the {0} people signed in may be alone with the children yet: another staff member has to supervise this room too.", adults.Count),
                sources.Alone,
                IsBreach: false));
        }
    }

    /// <summary>Employees of any kind, the supervisor included whether or not they count right now.</summary>
    private static bool IsStaff(AdultKind kind) =>
        kind is AdultKind.Employee or AdultKind.Supervisor or AdultKind.EmployeeStudent or AdultKind.DutyParent;

    /// <summary>"1 child" or "3 children", in the words shown now: <paramref name="one"/> and <paramref name="many"/> are translated, with {0} for the number.</summary>
    private static string Count(int n, string one, string many) => string.Format(System.Globalization.CultureInfo.CurrentCulture, n == 1 ? one : many, n);

    private static string Children(int n) => Count(n, Words.Of("{0} child"), Words.Of("{0} children"));

    private static string Capitalised(string words) => char.ToUpperInvariant(words[0]) + words[1..];
}
