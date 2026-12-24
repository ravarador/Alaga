using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Data.Demo;

/// <summary>
/// The demo organisation, centre and test logins that a development database starts with,
/// one login for each role in the Milestone 0.2 checklist. Never seeded in Production.
/// </summary>
public static class DemoData
{
    /// <summary>
    /// The password of every test login. These accounts exist only in development and staging
    /// databases, so the password is public on purpose.
    /// </summary>
    public const string Password = "Alaga-Demo-2026";

    public static readonly Guid OrganisationId = new("0a1a6a00-0000-4000-8000-000000000001");
    public const string OrganisationName = "Sunrise Childcare (demo)";

    public static readonly Guid CentreId = new("0a1a6a00-0000-4000-8000-000000000101");

    /// <summary>The demo centres' hours: an 11-hour program, so the longer reduced-ratio windows apply.</summary>
    public static readonly TimeOnly OpensAt = new(7, 0);

    public static readonly TimeOnly ClosesAt = new(18, 0);
    public const string CentreName = "Sunrise Main Street";

    /// <summary>One test login: who it is, and the role it holds.</summary>
    /// <param name="WholeOrganisation">True when the role covers the whole organisation; otherwise it covers the demo centre.</param>
    public sealed record Login(string Email, string DisplayName, Role Role, bool WholeOrganisation);

    public static readonly IReadOnlyList<Login> Logins =
    [
        new("owner@demo.alaga.test", "Demo Owner", Role.Owner, WholeOrganisation: true),
        new("director@demo.alaga.test", "Demo Director", Role.Director, WholeOrganisation: false),
        new("educator@demo.alaga.test", "Demo Educator", Role.Educator, WholeOrganisation: false),
        new("billing@demo.alaga.test", "Demo Billing Admin", Role.BillingAdmin, WholeOrganisation: true),
        new("parent@demo.alaga.test", "Demo Parent", Role.Parent, WholeOrganisation: false),
    ];

    /// <summary>A room at the demo centre.</summary>
    public sealed record DemoRoom(Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity);

    public static readonly DemoRoom ToddlerRoom = new(new("0a1a6a00-0000-4000-8000-000000000111"), "Busy Bees", AgeGroup.Toddler, 15);

    public static readonly DemoRoom PreschoolRoom = new(new("0a1a6a00-0000-4000-8000-000000000112"), "Little Explorers", AgeGroup.Preschool, 24);

    public static readonly DemoRoom InfantRoom = new(new("0a1a6a00-0000-4000-8000-000000000113"), "Tiny Steps", AgeGroup.Infant, 10);

    public static readonly DemoRoom KindergartenRoom = new(new("0a1a6a00-0000-4000-8000-000000000114"), "Kinder Club", AgeGroup.Kindergarten, 26);

    /// <summary>One room per age group up to kindergarten, so the sample spreadsheet's 40 children each have a room.</summary>
    public static readonly IReadOnlyList<DemoRoom> Rooms = [ToddlerRoom, PreschoolRoom, InfantRoom, KindergartenRoom];

    /// <summary>
    /// A child at the demo centre. The age is in months on the day the demo data is first added,
    /// so the children are the right age for their rooms on a fresh database.
    /// </summary>
    public sealed record DemoChild(Guid Id, string FirstName, string LastName, int AgeInMonths, Guid RoomId);

    public static readonly DemoChild Maya = new(new("0a1a6a00-0000-4000-8000-000000001001"), "Maya", "Santos", 22, ToddlerRoom.Id);

    public static readonly DemoChild Leo = new(new("0a1a6a00-0000-4000-8000-000000001002"), "Leo", "Okafor", 26, ToddlerRoom.Id);

    public static readonly DemoChild Aria = new(new("0a1a6a00-0000-4000-8000-000000001003"), "Aria", "Chen", 20, ToddlerRoom.Id);

    public static readonly DemoChild Noah = new(new("0a1a6a00-0000-4000-8000-000000001004"), "Noah", "Tremblay", 40, PreschoolRoom.Id);

    public static readonly DemoChild Zara = new(new("0a1a6a00-0000-4000-8000-000000001005"), "Zara", "Ahmed", 48, PreschoolRoom.Id);

    public static readonly DemoChild Ethan = new(new("0a1a6a00-0000-4000-8000-000000001006"), "Ethan", "Singh", 36, PreschoolRoom.Id);

    // Milestone 1.2, task 8: enough toddlers and infants to walk through the 1.2 checklist with
    // the demo data alone. Busy Bees has 9 toddlers: the 6th checked in with one educator is over
    // ratio, 8 are within the reduced ratio at 7:15 and the 9th is over it (docs/design/ratio-spec.md,
    // section 4, examples 1 to 3). Tiny Steps has 4 infants: over with one educator at any time,
    // because infants never have a reduced ratio (example 5).
    public static readonly DemoChild Olivia = new(new("0a1a6a00-0000-4000-8000-000000001007"), "Olivia", "Martin", 24, ToddlerRoom.Id);

    public static readonly DemoChild Kai = new(new("0a1a6a00-0000-4000-8000-000000001008"), "Kai", "Nakamura", 21, ToddlerRoom.Id);

    public static readonly DemoChild Sofia = new(new("0a1a6a00-0000-4000-8000-000000001009"), "Sofia", "Rossi", 27, ToddlerRoom.Id);

    public static readonly DemoChild Amir = new(new("0a1a6a00-0000-4000-8000-000000001010"), "Amir", "Haddad", 19, ToddlerRoom.Id);

    public static readonly DemoChild Chloe = new(new("0a1a6a00-0000-4000-8000-000000001011"), "Chloe", "Gagnon", 25, ToddlerRoom.Id);

    public static readonly DemoChild Mateo = new(new("0a1a6a00-0000-4000-8000-000000001012"), "Mateo", "Reyes", 23, ToddlerRoom.Id);

    public static readonly DemoChild Isla = new(new("0a1a6a00-0000-4000-8000-000000001013"), "Isla", "Campbell", 9, InfantRoom.Id);

    public static readonly DemoChild Arjun = new(new("0a1a6a00-0000-4000-8000-000000001014"), "Arjun", "Patel", 12, InfantRoom.Id);

    public static readonly DemoChild Lily = new(new("0a1a6a00-0000-4000-8000-000000001015"), "Lily", "Nguyen", 7, InfantRoom.Id);

    public static readonly DemoChild Owen = new(new("0a1a6a00-0000-4000-8000-000000001016"), "Owen", "Kowalski", 14, InfantRoom.Id);

    public static readonly IReadOnlyList<DemoChild> Children =
        [Maya, Leo, Aria, Noah, Zara, Ethan, Olivia, Kai, Sofia, Amir, Chloe, Mateo, Isla, Arjun, Lily, Owen];

    /// <summary>A demo child's usual week (Milestone 3.4, task 1): the days they come, and when they arrive and leave.</summary>
    public sealed record DemoUsualWeek(Guid Id, DemoChild Child, IReadOnlyList<DayOfWeek> Days, TimeOnly Arrives, TimeOnly Leaves);

    private static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>
    /// Every demo child's usual week, from the day they started, within the demo centre's hours
    /// (7:00 AM to 6:00 PM). Most come every weekday; Kai comes Monday, Wednesday and Friday, Amir
    /// Tuesday and Thursday, and Ethan Monday to Wednesday, so the staff schedule's expected counts
    /// change through the week.
    /// </summary>
    public static readonly IReadOnlyList<DemoUsualWeek> UsualWeeks =
    [
        new(new("0a1a6a00-0000-4000-8000-000000007001"), Maya, Weekdays, new(8, 0), new(16, 30)),
        new(new("0a1a6a00-0000-4000-8000-000000007002"), Leo, Weekdays, new(7, 30), new(16, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007003"), Aria, Weekdays, new(8, 30), new(17, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007004"), Noah, Weekdays, new(8, 0), new(16, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007005"), Zara, Weekdays, new(8, 30), new(17, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007006"), Ethan, [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday], new(8, 0), new(15, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007007"), Olivia, Weekdays, new(8, 0), new(17, 30)),
        new(new("0a1a6a00-0000-4000-8000-000000007008"), Kai, [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], new(8, 0), new(16, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007009"), Sofia, Weekdays, new(9, 0), new(15, 30)),
        new(new("0a1a6a00-0000-4000-8000-000000007010"), Amir, [DayOfWeek.Tuesday, DayOfWeek.Thursday], new(8, 0), new(17, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007011"), Chloe, Weekdays, new(7, 45), new(16, 15)),
        new(new("0a1a6a00-0000-4000-8000-000000007012"), Mateo, Weekdays, new(8, 15), new(16, 45)),
        new(new("0a1a6a00-0000-4000-8000-000000007013"), Isla, Weekdays, new(8, 0), new(16, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007014"), Arjun, Weekdays, new(7, 30), new(16, 30)),
        new(new("0a1a6a00-0000-4000-8000-000000007015"), Lily, Weekdays, new(8, 30), new(17, 0)),
        new(new("0a1a6a00-0000-4000-8000-000000007016"), Owen, Weekdays, new(9, 0), new(16, 0)),
    ];

    /// <summary>
    /// The families' answers about photos (Milestone 1.4, task 5), so the 1.4 checklist needs no
    /// setting up: Leo's family declined, Kai's hasn't been asked, every other family agreed. Null
    /// means not asked. Maya's is the demo parent's.
    /// </summary>
    public static (bool IsGiven, string GivenBy)? PhotoConsentOf(DemoChild child) =>
        child.Id == Leo.Id ? (false, "Leo's father, by phone")
        : child.Id == Kai.Id ? null
        : child.Id == Maya.Id ? (true, "Demo Parent, on the enrolment form")
        : (true, $"{child.FirstName}'s family, on the enrolment form");

    /// <summary>A demo observation (Milestone 3.1, task 5): its id, how many days before the seeding day, and what was seen.</summary>
    public sealed record DemoObservation(
        Guid Id, int DaysAgo, string Text, LearningFoundation Foundations, bool SharedWithFamily, IReadOnlyList<DemoChild> Children);

    /// <summary>
    /// Observations for walking through the 3.1 checklist with no setting up: Maya has three shared
    /// with her family and one that isn't, so the demo parent's portfolio shows three; in Busy Bees
    /// some children have observations and Kai, Sofia, Amir and Mateo have none, so the evidence
    /// report names them. None has a photo: photos are files the demo data doesn't make.
    /// </summary>
    public static readonly IReadOnlyList<DemoObservation> Observations =
    [
        new(new("0a1a6a00-0000-4000-8000-000000004001"), 2, "Built a tower of six blocks with Aria and counted them out loud together.",
            LearningFoundation.Belonging | LearningFoundation.Engagement, true, [Maya, Aria]),
        new(new("0a1a6a00-0000-4000-8000-000000004002"), 4, "Was upset at drop-off and settled with her blanket and a story after about ten minutes.",
            LearningFoundation.WellBeing, false, [Maya]),
        new(new("0a1a6a00-0000-4000-8000-000000004003"), 9, "Poured water between two cups at the sensory table, slowly, without spilling.",
            LearningFoundation.WellBeing | LearningFoundation.Engagement, true, [Maya]),
        new(new("0a1a6a00-0000-4000-8000-000000004004"), 40, "Waved and said \"bye-bye\" to each friend at pickup.",
            LearningFoundation.Belonging | LearningFoundation.Expression, true, [Maya]),
        new(new("0a1a6a00-0000-4000-8000-000000004005"), 1, "Climbed the low steps and slid down on his own, then went again.",
            LearningFoundation.WellBeing, false, [Leo]),
        new(new("0a1a6a00-0000-4000-8000-000000004006"), 5, "Pretended to cook soup for the educators and served it in bowls.",
            LearningFoundation.Expression | LearningFoundation.Belonging, true, [Olivia, Chloe]),
        new(new("0a1a6a00-0000-4000-8000-000000004007"), 3, "Sorted the leaves by size and told us which one was the biggest.",
            LearningFoundation.Engagement | LearningFoundation.Expression, true, [Noah]),
    ];

    /// <summary>
    /// A demo activity in Busy Bees' plan (Milestone 3.2, task 3): its id, the weekday of the week
    /// after the seeding day (0 is Monday), and what is planned.
    /// </summary>
    public sealed record DemoPlannedActivity(Guid Id, int Weekday, string Title, string? Description, LearningFoundation Foundations);

    /// <summary>
    /// Busy Bees' plan for the week after the demo data is first made, so the planner opens on a
    /// planned week: something each weekday, Wednesday with two. None is done: marking one done is
    /// for its own day, with children checked in.
    /// </summary>
    public static readonly IReadOnlyList<DemoPlannedActivity> PlannedActivities =
    [
        new(new("0a1a6a00-0000-4000-8000-000000005001"), 0, "Leaf rubbings", "Crayons and leaves from the yard, on the patio if it's dry.",
            LearningFoundation.Engagement | LearningFoundation.Expression),
        new(new("0a1a6a00-0000-4000-8000-000000005002"), 1, "Music circle", "Shakers and the hello song; each child picks a verse.",
            LearningFoundation.Belonging | LearningFoundation.Expression),
        new(new("0a1a6a00-0000-4000-8000-000000005003"), 2, "Water table", null, LearningFoundation.WellBeing | LearningFoundation.Engagement),
        new(new("0a1a6a00-0000-4000-8000-000000005004"), 2, "Story walk", "Around the block, stopping at each page of the story.",
            LearningFoundation.Belonging | LearningFoundation.WellBeing),
        new(new("0a1a6a00-0000-4000-8000-000000005005"), 3, "Painting with sponges", null, LearningFoundation.Expression),
        new(new("0a1a6a00-0000-4000-8000-000000005006"), 4, "Building a block road", "For the toy cars, with ramps.",
            LearningFoundation.Engagement),
    ];

    /// <summary>
    /// What the centre holds about each child's immunization (Milestone 2.6, task 3), so the 2.6
    /// checklist needs no setting up: Kai's updated record is 10 days overdue, Sofia has a medical
    /// exemption, and every other child's record was received when they started, with an update due
    /// in a few months.
    /// </summary>
    public static (ImmunizationStatus Status, DateOnly ReceivedOn, DateOnly? NextDueOn) ImmunizationOf(DemoChild child, DateOnly today) =>
        child.Id == Kai.Id ? (ImmunizationStatus.Record, today.AddDays(-200), today.AddDays(-10))
        : child.Id == Sofia.Id ? (ImmunizationStatus.MedicalExemption, today.AddMonths(-6), null)
        : (ImmunizationStatus.Record, today.AddMonths(-6), today.AddDays(90 + Children.ToList().IndexOf(child) * 7));

    /// <summary>Maya's severe peanut allergy, the badge the Milestone 1.1 checklist looks for.</summary>
    public static readonly Guid MayaPeanutAllergyId = new("0a1a6a00-0000-4000-8000-000000002001");

    /// <summary>Noah's asthma, a medical condition that isn't severe.</summary>
    public static readonly Guid NoahAsthmaId = new("0a1a6a00-0000-4000-8000-000000002002");

    /// <summary>The demo parent login, as Maya's mother and guardian.</summary>
    public static readonly Guid DemoParentContactId = new("0a1a6a00-0000-4000-8000-000000003001");

    /// <summary>Maya's father, who may not pick her up: the red flag in the Milestone 1.1 checklist.</summary>
    public static readonly Guid RestrictedContactId = new("0a1a6a00-0000-4000-8000-000000003002");

    public const string RestrictedContactName = "Daniel Santos";

    /// <summary>Leo's grandmother, an emergency contact who may pick him up.</summary>
    public static readonly Guid GrandmotherContactId = new("0a1a6a00-0000-4000-8000-000000003003");

    /// <summary>
    /// A French-speaking parent at the English-speaking demo centre (Milestone 4.4, task 6): Chloe
    /// Gagnon's mother, whose account is in French, so the 4.4 checklist's "a French-speaking parent
    /// receives system notices in French from an English-speaking centre" can be tried.
    /// </summary>
    public static readonly Login FrenchParent = new("parent.fr@demo.alaga.test", "Camille Gagnon", Role.Parent, WholeOrganisation: false);

    /// <summary>The language on <see cref="FrenchParent"/>'s account.</summary>
    public const string FrenchParentLanguage = "fr";

    /// <summary><see cref="FrenchParent"/> as Chloe's mother and guardian.</summary>
    public static readonly Guid FrenchParentContactId = new("0a1a6a00-0000-4000-8000-000000003004");

    /// <summary>
    /// Someone on Alaga's support staff (Milestone 4.5, task 1), with the demo password and no role
    /// at any customer: they reach a centre only by opening a support session.
    /// </summary>
    public const string SupportEmail = "support@demo.alaga.test";

    public const string SupportName = "Demo Support";

    /// <summary>A staff member at the demo centre.</summary>
    /// <param name="Pin">
    /// Their classroom tablet PIN in the demo (Milestone 1.2, task 8), so the 1.2 checklist needs no
    /// PINs set first. Public on purpose, like <see cref="Password"/>; a PIN still works only on a
    /// tablet a director registered.
    /// </param>
    public sealed record DemoStaff(Guid Id, string FullName, StaffKind Kind, StaffQualification Qualification, string? Reference, string? Pin = null);

    /// <summary>
    /// The demo centre's staff (Milestone 1.1, task 4): three registered early childhood
    /// educators, one of them the supervisor, an educator who isn't qualified, a student on
    /// placement who isn't an employee, and a cook. The registration numbers are made up. The cook has
    /// no PIN: staff of the kind "Other" don't sign in to rooms.
    /// </summary>
    public static readonly IReadOnlyList<DemoStaff> Staff =
    [
        new(new("0a1a6a00-0000-4000-8000-000000004001"), "Grace Mensah", StaffKind.Supervisor, StaffQualification.RegisteredEarlyChildhoodEducator, "DEMO-10001", Pin: "2580"),
        new(new("0a1a6a00-0000-4000-8000-000000004002"), "Liam Fraser", StaffKind.Employee, StaffQualification.RegisteredEarlyChildhoodEducator, "DEMO-10002", Pin: "1357"),
        new(new("0a1a6a00-0000-4000-8000-000000004003"), "Amara Osei", StaffKind.Employee, StaffQualification.RegisteredEarlyChildhoodEducator, "DEMO-10003", Pin: "2468"),
        new(new("0a1a6a00-0000-4000-8000-000000004004"), "Jordan Lee", StaffKind.Employee, StaffQualification.None, null, Pin: "3690"),
        new(new("0a1a6a00-0000-4000-8000-000000004005"), "Sam Rivera", StaffKind.StudentOrVolunteer, StaffQualification.None, null, Pin: "1470"),
        new(new("0a1a6a00-0000-4000-8000-000000004006"), "Rosa Bianchi", StaffKind.Other, StaffQualification.None, null),
    ];

    /// <summary>
    /// A credential of a demo staff member (Milestone 3.3, task 3). Days count from the day the demo
    /// data is added, at the centre, so they drift as time passes, like the demo children's ages.
    /// </summary>
    public sealed record DemoCredential(
        Guid Id, Guid StaffId, StaffCredentialKind Kind, int IssuedDaysAgo, int? ExpiresInDays, string? Reference);

    /// <summary>
    /// The demo staff's credentials: each has what O. Reg. 137/15 asks of them (see
    /// <c>CredentialRules</c>), but two need following up: Liam's first aid expires in 20 days, and
    /// Jordan's expired 10 days ago (for the 3.6 inspection checklist), so the director's home page
    /// shows two alerts, not six. First aid certificates last about three
    /// years and registrations are renewed each year; the numbers are made up.
    /// </summary>
    public static readonly IReadOnlyList<DemoCredential> StaffCredentials =
    [
        // Grace Mensah, the supervisor and a registered early childhood educator.
        new(new("0a1a6a00-0000-4000-8000-000000006001"), Staff[0].Id, StaffCredentialKind.EceRegistration, 200, 165, "DEMO-10001"),
        new(new("0a1a6a00-0000-4000-8000-000000006002"), Staff[0].Id, StaffCredentialKind.FirstAid, 365, 730, "FA-DEMO-2001"),
        new(new("0a1a6a00-0000-4000-8000-000000006003"), Staff[0].Id, StaffCredentialKind.VulnerableSectorCheck, 400, null, "VSC-DEMO-3001"),
        new(new("0a1a6a00-0000-4000-8000-000000006004"), Staff[0].Id, StaffCredentialKind.OffenceDeclaration, 35, null, null),
        // Liam Fraser: first aid expires in 20 days.
        new(new("0a1a6a00-0000-4000-8000-000000006005"), Staff[1].Id, StaffCredentialKind.EceRegistration, 100, 265, "DEMO-10002"),
        new(new("0a1a6a00-0000-4000-8000-000000006006"), Staff[1].Id, StaffCredentialKind.FirstAid, 1075, 20, "FA-DEMO-2002"),
        new(new("0a1a6a00-0000-4000-8000-000000006007"), Staff[1].Id, StaffCredentialKind.VulnerableSectorCheck, 730, null, "VSC-DEMO-3002"),
        new(new("0a1a6a00-0000-4000-8000-000000006008"), Staff[1].Id, StaffCredentialKind.OffenceDeclaration, 60, null, null),
        // Amara Osei.
        new(new("0a1a6a00-0000-4000-8000-000000006009"), Staff[2].Id, StaffCredentialKind.EceRegistration, 300, 65, "DEMO-10003"),
        new(new("0a1a6a00-0000-4000-8000-000000006010"), Staff[2].Id, StaffCredentialKind.FirstAid, 500, 595, "FA-DEMO-2003"),
        new(new("0a1a6a00-0000-4000-8000-000000006011"), Staff[2].Id, StaffCredentialKind.VulnerableSectorCheck, 380, null, "VSC-DEMO-3003"),
        new(new("0a1a6a00-0000-4000-8000-000000006012"), Staff[2].Id, StaffCredentialKind.OffenceDeclaration, 20, null, null),
        // Jordan Lee, an employee counted toward the ratios: first aid and screening, no registration.
        // Jordan's first aid expired 10 days before the demo data is made (Milestone 3.6, task 4), so
        // the inspection dashboard has an expired check to list.
        new(new("0a1a6a00-0000-4000-8000-000000006013"), Staff[3].Id, StaffCredentialKind.FirstAid, 1105, -10, "FA-DEMO-2004"),
        new(new("0a1a6a00-0000-4000-8000-000000006014"), Staff[3].Id, StaffCredentialKind.VulnerableSectorCheck, 390, null, "VSC-DEMO-3004"),
        new(new("0a1a6a00-0000-4000-8000-000000006015"), Staff[3].Id, StaffCredentialKind.OffenceDeclaration, 25, null, null),
        // Sam Rivera, a student on placement, and Rosa Bianchi, the cook: screening only.
        new(new("0a1a6a00-0000-4000-8000-000000006016"), Staff[4].Id, StaffCredentialKind.VulnerableSectorCheck, 390, null, "VSC-DEMO-3005"),
        new(new("0a1a6a00-0000-4000-8000-000000006017"), Staff[4].Id, StaffCredentialKind.OffenceDeclaration, 25, null, null),
        new(new("0a1a6a00-0000-4000-8000-000000006018"), Staff[5].Id, StaffCredentialKind.VulnerableSectorCheck, 390, null, "VSC-DEMO-3006"),
        new(new("0a1a6a00-0000-4000-8000-000000006019"), Staff[5].Id, StaffCredentialKind.OffenceDeclaration, 25, null, null),
    ];

    /// <summary>
    /// A training of the demo staff on the centre's policies (gaps in the plan, task 1). Days count from
    /// the day it is added, as for <see cref="DemoCredential"/>.
    /// </summary>
    public sealed record DemoTraining(int Number, int DaysAgo, string How, IReadOnlyList<string> PolicyKeys, IReadOnlyList<DemoStaff> People)
    {
        public Guid Id => new($"0a1a6a00-0000-4000-8000-00000000f0{Number:D2}");

        public Guid PersonId(DemoStaff member) => new($"0a1a6a00-0000-4000-8000-00000000f1{Number}{Staff.ToList().IndexOf(member)}");
    }

    /// <summary>The policies on Ontario's list that a centre had to have before 2027, as <c>TrainingRules</c> names them.</summary>
    private static readonly IReadOnlyList<string> PoliciesUntil2027 =
    [
        "safe-arrival", "anaphylaxis", "medication", "sleep", "playground", "serious-occurrences", "fire", "emergencies", "program-statement",
        "volunteers", "parents-concerns", "record-checks", "staff-training", "monitoring", "waiting-list",
    ];

    /// <summary>
    /// Who was trained on what. Everyone but Jordan was at the staff meeting; Jordan went through the
    /// policies later, all but severe allergies and medication. After Leo walked through the north gate the
    /// playground policy changed, and Rosa, who was off that day, was trained on it only before that. Nobody
    /// is trained yet on the two policies Ontario asks for from January 1, 2027.
    /// </summary>
    public static readonly IReadOnlyList<DemoTraining> Trainings =
    [
        new(1, 75, "Staff meeting, each policy read and discussed", PoliciesUntil2027, [Staff[0], Staff[1], Staff[2], Staff[5]]),
        new(2, 60, "Read, then talked through with Grace", [.. PoliciesUntil2027.Except(["anaphylaxis", "medication"])], [Staff[3]]),
        new(3, 45, "At the north gate, before outdoor play", ["playground"], [Staff[0], Staff[1], Staff[2], Staff[3]]),
    ];

    /// <summary>
    /// Maya's plan for her peanut allergy (gaps in the plan, task 6). Her mother, the demo parent, is still to
    /// read it and agree, and Jordan and Sam haven't read it yet. What staff do follows the anaphylaxis
    /// emergency plan on allergyaware.ca (January 2025).
    /// </summary>
    public static readonly IndividualPlanContent MayaPlan = new(
        SevereAllergy: true, MedicalNeed: false,
        "Anaphylactic allergy to peanuts",
        "Hives, or swelling of the face, lips or tongue\nCoughing, wheezing or trouble breathing\nVomiting or belly pain\nPale skin, weakness or passing out",
        "1. Give the EpiPen Jr at the first sign, in the outer thigh, and write down the time.\n2. Call 911 and say it is a life-threatening allergic reaction.\n3. If she is no better after 5 minutes, give the second EpiPen Jr.\n4. She goes to the hospital by ambulance, even if she feels better.\n5. Call her mother.",
        "Two EpiPen Jr, in the red bag on the Busy Bees coat hook",
        "The Busy Bees educators, in the red bag",
        "No peanuts in the room, in snacks or in crafts. Children and staff wash their hands after eating.",
        Away: "The red bag goes wherever Maya goes: outdoors, on outings and in an evacuation.",
        Consulted: "Her allergist, whose written plan her mother brought");

    public static readonly Guid MayaPlanId = new("0a1a6a00-0000-4000-8000-00000000f301");

    /// <summary>How long Maya's EpiPens are good for, from the day the demo data is added.</summary>
    public const int MayaMedicationDays = 200;

    /// <summary>Who has read Maya's plan: Grace, Liam and Amara on the tablet, and Rosa, who has no PIN, on paper.</summary>
    public static readonly IReadOnlyList<DemoStaff> MayaPlanReaders = [Staff[0], Staff[1], Staff[2], Staff[5]];

    public static Guid MayaPlanReadingId(DemoStaff reader) => new($"0a1a6a00-0000-4000-8000-00000000f31{Staff.ToList().IndexOf(reader)}");

    /// <summary>
    /// What the centre's calendar has (gaps in the plan, task 7): the photographer in two weeks or so, and a
    /// Friday at least three weeks ahead on which it is closed for training. Nothing is today or next week, so
    /// the demo's days stay as they are. The holidays aren't in it: the director adds them on the page.
    /// </summary>
    public static IReadOnlyList<CalendarEntry> Calendar(DateOnly today)
    {
        var photos = today.AddDays(14);
        photos = photos.AddDays(photos.DayOfWeek switch { DayOfWeek.Saturday => 2, DayOfWeek.Sunday => 1, _ => 0 });
        var training = today.AddDays(21);
        training = training.AddDays(((int)DayOfWeek.Friday - (int)training.DayOfWeek + 7) % 7);
        return
        [
            new(CalendarDayId(photos, 1), CalendarKind.Event, photos, photos, "Picture day", new(9, 0), new(11, 30), "The photographer takes one of each child, and one of each room."),
            new(CalendarDayId(training, 2), CalendarKind.Closed, training, training, "Staff training"),
        ];
    }

    private static Guid CalendarDayId(DateOnly day, int number) => new($"0a1a6a00-0000-4000-8000-{day.DayNumber:D8}f40{number}");

    /// <summary>A day of a demo centre's calendar as it is stored.</summary>
    internal static CalendarDay CalendarDayOf(CalendarEntry entry, Guid organisationId, Guid centreId, DateTimeOffset now, string director) => new()
    {
        Id = entry.Id, OrganisationId = organisationId, CentreId = centreId, Kind = entry.Kind, FirstDay = entry.FirstDay, LastDay = entry.LastDay,
        StartsAt = entry.StartsAt, EndsAt = entry.EndsAt, Title = entry.Title, Note = entry.Note, IsUnplanned = entry.IsUnplanned,
        CreatedAtUtc = now, CreatedByName = director,
    };

    /// <summary>The change of the playground policy, two days after the gate was found not to latch.</summary>
    public static readonly Guid PlaygroundPolicyId = new("0a1a6a00-0000-4000-8000-00000000f201");

    public const string PlaygroundPolicyNote = "A staff member stays at the north gate whenever children are outside";

    /// <summary>
    /// A child on the demo centre's waitlist (Milestone 2.5, task 6), so the waitlist has something
    /// to rank before anyone sends an inquiry. Ages and dates count from the day the demo data is
    /// added, so they drift as time passes, like the demo children's. The parents' addresses are
    /// at example.com, which takes no mail: send an offer to an inquiry of your own instead.
    /// </summary>
    public sealed record DemoInquiry(
        Guid Id, string ChildFirstName, string ChildLastName, int AgeInMonths, int StartsInMonths, int AskedDaysAgo,
        CareDays Days, string ParentName, string ParentEmail, WaitlistPriority Priority, string? Notes);

    /// <summary>
    /// The demo waitlist: a baby in the infant group, Amir's younger brother in the toddler group
    /// with a sibling priority (so he is first though he asked after others), and a preschooler.
    /// None is in the same group as another, and none in the infant group has a priority, so
    /// tests that add their own children to a group find them where they expect.
    /// </summary>
    public static readonly IReadOnlyList<DemoInquiry> Waitlist =
    [
        new(new("0a1a6a00-0000-4000-8000-000000005001"), "Mila", "Kowalczyk", 4, 3, 3, CareDays.Weekdays,
            "Ewa Kowalczyk", "ewa.kowalczyk@example.com", WaitlistPriority.None, "Back to work in the spring."),
        new(new("0a1a6a00-0000-4000-8000-000000005002"), "Theo", "Haddad", 15, 4, 10, CareDays.Monday | CareDays.Tuesday | CareDays.Wednesday,
            "Nadia Haddad", "nadia.haddad@example.com", WaitlistPriority.Sibling, "Amir's younger brother."),
        new(new("0a1a6a00-0000-4000-8000-000000005003"), "Elena", "Petrova", 38, 2, 20, CareDays.Weekdays,
            "Ivan Petrov", "ivan.petrov@example.com", WaitlistPriority.None, null),
    ];

    /// <summary>The demo centre's waitlist policy, which O. Reg. 137/15, s. 75.1(2)(a) requires a centre to have.</summary>
    public const string WaitlistPolicy =
        "Brothers and sisters of children already at Sunrise Main Street, and children of our staff, are offered a place first. "
        + "Everyone else is offered a place in the order they asked, as a place opens in their child's age group. "
        + "There is no fee to join or stay on the waitlist. Use the link in your email to see your child's place at any time.";

    /// <summary>A centre added to the demo organisation for Milestone 4.3, with one room and its children.</summary>
    public sealed record DemoCentre(Guid Id, string Name, DemoRoom Room, IReadOnlyList<DemoChild> Children);

    public static readonly DemoRoom LakeshoreRoom = new(new("0a1a6a00-0000-4000-8000-000000000121"), "Sunflowers", AgeGroup.Preschool, 16);

    public static readonly DemoRoom HillsideRoom = new(new("0a1a6a00-0000-4000-8000-000000000131"), "Acorns", AgeGroup.Toddler, 10);

    /// <summary>
    /// The demo organisation's second and third centres (Milestone 4.3, task 4), so the 4.3
    /// checklist can be walked through: a regional manager of two of the three centres, the
    /// organisation dashboard comparing them, and a child moving between them. Same hours as
    /// Sunrise Main Street.
    /// </summary>
    public static readonly DemoCentre Lakeshore = new(
        new("0a1a6a00-0000-4000-8000-000000000102"), "Sunrise Lakeshore", LakeshoreRoom,
        [
            new(new("0a1a6a00-0000-4000-8000-000000001101"), "Hana", "Kim", 44, LakeshoreRoom.Id),
            new(new("0a1a6a00-0000-4000-8000-000000001102"), "Lucas", "Silva", 50, LakeshoreRoom.Id),
        ]);

    public static readonly DemoCentre Hillside = new(
        new("0a1a6a00-0000-4000-8000-000000000103"), "Sunrise Hillside", HillsideRoom,
        [
            new(new("0a1a6a00-0000-4000-8000-000000001103"), "Mia", "Dubois", 22, HillsideRoom.Id),
        ]);

    public static readonly IReadOnlyList<DemoCentre> MoreCentres = [Lakeshore, Hillside];

    /// <summary>A regional manager of Sunrise Main Street and Sunrise Lakeshore, not Sunrise Hillside (Milestone 4.3, task 4).</summary>
    public static readonly Login RegionalManager = new("regional@demo.alaga.test", "Demo Regional Manager", Role.RegionalManager, WholeOrganisation: false);

    /// <summary>The centres <see cref="RegionalManager"/> looks after.</summary>
    public static readonly IReadOnlyList<Guid> RegionalManagerCentres = [CentreId, Lakeshore.Id];

    /// <summary>
    /// A second, separate organisation, so a tester can check that one organisation never sees
    /// another's data (Milestone 0.3 checklist). It has one centre and one owner login.
    /// </summary>
    public static readonly Guid SecondOrganisationId = new("0a1a6a00-0000-4000-8000-000000000002");
    public const string SecondOrganisationName = "Maple Grove Child Care (demo)";

    public static readonly Guid SecondCentreId = new("0a1a6a00-0000-4000-8000-000000000201");
    public const string SecondCentreName = "Maple Grove West";

    public static readonly IReadOnlyList<Login> SecondOrganisationLogins =
    [
        new("owner@maple.alaga.test", "Maple Owner", Role.Owner, WholeOrganisation: true),
    ];

    /// <summary>
    /// A demo staff member's usual shift (Milestone 3.4, task 7), each weekday: the room (none for
    /// the cook), the local times, and the unpaid break.
    /// </summary>
    public sealed record DemoShiftPattern(int StaffIndex, DemoRoom? Room, TimeOnly StartsAt, TimeOnly EndsAt, int BreakMinutes);

    /// <summary>
    /// The demo staff's week. Six people can't cover four rooms all day: the preschool room has only
    /// Sam, a student who doesn't count toward a ratio, and the early and late hours in Busy Bees
    /// and Tiny Steps have one educator for rooms that need two, so the schedule's ratio check has
    /// hours to highlight, as a real short-staffed week would.
    /// </summary>
    public static readonly IReadOnlyList<DemoShiftPattern> ShiftPatterns =
    [
        new(0, ToddlerRoom, new(7, 0), new(15, 0), 30),
        new(1, ToddlerRoom, new(9, 0), new(17, 30), 30),
        new(2, InfantRoom, new(7, 30), new(15, 30), 30),
        new(3, InfantRoom, new(9, 0), new(17, 0), 30),
        new(4, PreschoolRoom, new(8, 30), new(12, 30), 0),
        new(5, null, new(9, 0), new(14, 0), 0),
    ];

    /// <summary>
    /// The id of a demo shift: <paramref name="week"/> is 0 for the week after the demo data is
    /// made and -2 and -1 for the two weeks before the week it is made in; then the staff member
    /// and the weekday (0 is Monday).
    /// </summary>
    public static Guid ShiftId(int week, int staffIndex, int weekday) =>
        new($"0a1a6a00-0000-4000-8000-0008{week + 2:D2}{staffIndex:D2}{weekday:D4}");

    /// <summary>
    /// A demo punch in the pay period before the week the demo data is made (the two weeks, Monday
    /// to Sunday): the staff member, the day (0 to 13 from the first Monday), the kind (0 clock
    /// in, 1 break start, 2 break end, 3 clock out).
    /// </summary>
    public static Guid PunchId(int staffIndex, int day, int kind) =>
        new($"0a1a6a00-0000-4000-8000-0009{staffIndex:D2}{day:D4}{kind:D2}");

    /// <summary>
    /// The four educators who use the time clock, and how they punched each weekday of the last pay
    /// period: a couple of minutes either side of their shift, with the break in the middle. Liam
    /// forgot to clock out on the first Wednesday (day 2), so Timesheets has a problem to correct.
    /// </summary>
    public static readonly IReadOnlyList<(int StaffIndex, TimeOnly In, TimeOnly BreakStarts, TimeOnly BreakEnds, TimeOnly Out)> PunchPatterns =
    [
        (0, new(6, 58), new(11, 30), new(12, 0), new(15, 2)),
        (1, new(8, 57), new(13, 0), new(13, 30), new(17, 31)),
        (2, new(7, 28), new(11, 0), new(11, 30), new(15, 33)),
        (3, new(8, 59), new(12, 30), new(13, 0), new(17, 1)),
    ];

    /// <summary>The day of the last pay period on which Liam forgot to clock out.</summary>
    public const int MissedClockOutDay = 2;

    /// <summary>
    /// Jordan's request for the Friday of the week after the demo data is made (Milestone 3.4,
    /// task 7), waiting for the director, so the 3.4 checklist can approve it and see the gap.
    /// </summary>
    public static readonly Guid JordanTimeOffId = new("0a1a6a00-0000-4000-8000-000000008001");

    /// <summary>
    /// A demo serious occurrence (Milestone 3.5, task 7), at the demo centre, a number of days before
    /// the demo data is made, at a local time; the ministry was told some hours after, and the
    /// summary posted the next day.
    /// </summary>
    public sealed record DemoOccurrence(
        Guid Id, SeriousOccurrenceCategory Category, string Subcategory, int DaysAgo, TimeOnly At, string WhatHappened, string ActionTaken,
        int ReportedAfterHours, string Reference, Guid NoticeId, string NoticeSummary, string NoticeActionTaken);

    /// <summary>
    /// Two past serious occurrences, so Safety and the yearly analysis have something to show: Leo
    /// through the north gate that didn't latch (reported in 3 hours), and a burst pipe that closed
    /// Tiny Steps (reported after 26 hours, so the analysis names a late report). Both have their
    /// checklist done and a posting notice, which names nobody. The reference numbers are made up.
    /// </summary>
    public static readonly IReadOnlyList<DemoOccurrence> Occurrences =
    [
        new(new("0a1a6a00-0000-4000-8000-00000000a001"), SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing, child found", 47, new(10, 20),
            "During outdoor play, Leo Okafor walked through the north gate, which hadn't latched, and was found on the sidewalk by the fence within two minutes.",
            "Leo was brought inside and checked over; his parents were called; a staff member kept the gate closed for the rest of the day.",
            3, "DEMO-SO-1042", new("0a1a6a00-0000-4000-8000-00000000a011"),
            "A toddler left the outdoor play space through a gate that had not latched and was found next to the fence within two minutes, unhurt.",
            "The child was brought inside and checked over; the parents were called; a staff member kept the gate closed for the rest of the day."),
        new(new("0a1a6a00-0000-4000-8000-00000000a002"), SeriousOccurrenceCategory.UnplannedDisruption, "Flood", 118, new(7, 40),
            "Before opening, a pipe burst in the Tiny Steps washroom and water covered the floor. The infants were cared for in Little Explorers until their families came.",
            "The water was turned off, the room closed for the day, and the plumber called; families of the infants were phoned to pick up early.",
            26, "DEMO-SO-0977", new("0a1a6a00-0000-4000-8000-00000000a012"),
            "A pipe burst in the infant room before opening. The room was closed for the day and the infants were cared for in another room until picked up.",
            "The water was turned off, the room closed for the day, and the plumber called; families of the infants were phoned to pick up early."),
    ];

    /// <summary>The id of a step on a demo serious occurrence: the occurrence (0 or 1) and the step's kind.</summary>
    public static Guid OccurrenceStepId(int occurrence, SeriousOccurrenceStepKind kind) =>
        new($"0a1a6a00-0000-4000-8000-00000000a{occurrence + 1}{(int)kind}0");

    /// <summary>
    /// The demo centre's fire drills (Milestone 3.5, task 7): one on the 10th of each of the six
    /// months before the demo data is made, but none in the month just before it, so Safety lists
    /// that month as missed and this month's as still to do. A fire alarm test two months before.
    /// </summary>
    public static Guid DrillId(int monthsAgo) => new($"0a1a6a00-0000-4000-8000-00000000b0{monthsAgo:D2}");

    /// <summary>The demo fire alarm test, on the 3rd of the month two months before the demo data is made.</summary>
    public static readonly Guid FireAlarmTestId = new("0a1a6a00-0000-4000-8000-00000000b100");

    /// <summary>
    /// The north gate's latch, found the day Leo got out and still open, with the families not yet
    /// told (Milestone 3.5, task 7), so the 3.5 checklist can tell them.
    /// </summary>
    public static readonly Guid GateHazardId = new("0a1a6a00-0000-4000-8000-00000000c001");

    /// <summary>Cleaning products found in an unlocked cupboard, a common hazard put away the same day.</summary>
    public static readonly Guid CupboardHazardId = new("0a1a6a00-0000-4000-8000-00000000c002");

    /// <summary>The step that marked the cupboard hazard removed.</summary>
    public static readonly Guid CupboardRemovedId = new("0a1a6a00-0000-4000-8000-00000000c012");
    /// <summary>
    /// An incident report no guardian has signed (Milestone 3.6, task 4): Aria fell in the playground
    /// three days before the demo data is made, and no guardian of hers has an email address, so the
    /// inspection dashboard lists it.
    /// </summary>
    public static readonly Guid UnsignedIncidentId = new("0a1a6a00-0000-4000-8000-00000000e001");

    /// <summary>How many days before the demo data is made Aria's incident and Isla's nap were.</summary>
    public const int InspectionDaysAgo = 3;

    /// <summary>
    /// Isla's day in Tiny Steps three days before the demo data is made (Milestone 3.6, task 4):
    /// checked in at 8:00, asleep 12:30 to 1:50 PM with checks at 12:45, 1:00 and 1:40, and checked
    /// out at 4:00. Once Tiny Steps checks every 15 minutes (the walk-through sets it, as in 1.6),
    /// the 40 minutes from 1:00 to 1:40 is a gap in sleep checks. Index 0 is the check-in, 1 the nap,
    /// 2 to 4 the checks and 5 the check-out.
    /// </summary>
    public static Guid SleepRecordId(int index) => new($"0a1a6a00-0000-4000-8000-00000000e1{index:D2}");

    /// <summary>
    /// The children whose month in Busy Bees fills the room records pack (Milestone 3.6, task 4):
    /// every weekday of the month before the demo data is made, each checks in and out, has lunch,
    /// and Aria naps. Children no other test follows.
    /// </summary>
    public static readonly IReadOnlyList<DemoChild> PackChildren = [Aria, Olivia];

    /// <summary>The id of a record of the pack month: the day of the month, the child (0 or 1), and what it is (0 in, 1 out, 2 lunch, 3 nap).</summary>
    public static Guid PackRecordId(int dayOfMonth, int child, int kind) =>
        new($"0a1a6a00-0000-4000-8000-0000d0{dayOfMonth:D2}{child:D2}{kind:D2}");
}
