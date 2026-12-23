using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Data.Demo;

/// <summary>
/// A demo centre in Calgary (Alberta plan, task 10), so Alaga can be shown to an Alberta daycare, and
/// the Alberta checklist walked through, with nothing to set up first. It is an organisation of its
/// own, as a Calgary customer would be, so nothing of the Ontario demo (<see cref="DemoData"/>)
/// changes. Everyone in it is made up, the phone numbers are 555-01 numbers, which are kept for
/// fiction, and every reference starts with DEMO.
/// <para>
/// Five rooms, one for each age group a Calgary centre of this size would have, are full enough for
/// Alberta's rules to show: a seventh toddler puts one educator over 1 to 6. A few things are left for
/// the director to follow up, and each is said where it is made. Ages and days count from the day the
/// demo data is first made, at the centre.
/// </para>
/// </summary>
public static class CalgaryDemoData
{
    public static readonly Guid OrganisationId = new("0a1a6a00-0000-4000-8000-000000000003");
    public const string OrganisationName = "Prairie Sky Childcare (demo)";

    public static readonly Guid CentreId = new("0a1a6a00-0000-4000-8000-000000000301");
    public const string CentreName = "Prairie Sky Calgary";
    public const string TimeZoneId = "America/Edmonton";

    /// <summary>The test logins, with <see cref="DemoData.Password"/>. The parent is Poppy Lindgren's mother.</summary>
    public static readonly IReadOnlyList<DemoData.Login> Logins =
    [
        new("owner@calgary.alaga.test", "Calgary Owner", Role.Owner, WholeOrganisation: true),
        new("director@calgary.alaga.test", "Calgary Director", Role.Director, WholeOrganisation: false),
        new("educator@calgary.alaga.test", "Calgary Educator", Role.Educator, WholeOrganisation: false),
        new("parent@calgary.alaga.test", "Calgary Parent", Role.Parent, WholeOrganisation: false),
    ];

    // Ids are fixed, so a row is added once: what it is, then its number. CalgaryDemoBilling has 21 to 26, and 8 and 9 for the days.
    internal static Guid Id(int what, int number) => new($"0a1a6a00-0000-4000-8001-{what:D4}{number:D8}");

    // Something on one day: the day, whose it is, and which of theirs that day.
    internal static Guid DayId(int what, DateOnly day, int whose, int which) =>
        new($"0a1a6a00-0000-4000-80{what:D2}-{day.Year % 100:D2}{day.Month:D2}{day.Day:D2}{whose:D3}{which:D3}");

    // The largest group Alberta allows in each room, except Homework Club's, which could be 30.
    public static readonly DemoData.DemoRoom Cubs = new(Id(1, 1), "Cubs", AgeGroup.Infant12To18Months, 8);
    public static readonly DemoData.DemoRoom Foxes = new(Id(1, 2), "Foxes", AgeGroup.DayCare19MonthsTo2Years, 12);
    public static readonly DemoData.DemoRoom Bears = new(Id(1, 3), "Bears", AgeGroup.DayCare3Years, 16);
    public static readonly DemoData.DemoRoom Owls = new(Id(1, 4), "Owls", AgeGroup.DayCare4YearsAndOlder, 20);
    public static readonly DemoData.DemoRoom HomeworkClub = new(Id(1, 5), "Homework Club", AgeGroup.OutOfSchoolCare, 15);

    public static readonly IReadOnlyList<DemoData.DemoRoom> Rooms = [Cubs, Foxes, Bears, Owls, HomeworkClub];

    /// <summary>
    /// When Foxes and Bears lie down after lunch: at rest one educator may have twice as many children
    /// (s. 27(2)), which covers the staff's breaks. Babies sleep when they need to, and Owls don't nap.
    /// </summary>
    public static (TimeOnly StartsAt, int Minutes)? RestPeriodOf(DemoData.DemoRoom room) =>
        room == Foxes ? (new TimeOnly(12, 30), 120) : room == Bears ? (new TimeOnly(13, 0), 90) : null;

    /// <summary>Each sleeping baby is checked every 15 minutes: the demo centre's own policy.</summary>
    public static int? SleepCheckMinutesOf(DemoData.DemoRoom room) => room == Cubs ? 15 : null;

    /// <summary>A demo child, with their usual day and the two people on their file.</summary>
    /// <param name="AgeInMonths">On the day the demo data is first made.</param>
    /// <param name="Guardian">Their parent, and what they are to the child. The parent may pick the child up.</param>
    /// <param name="Emergency">Whom to call when no parent can be reached, so not a parent.</param>
    /// <param name="Days">The days they come; null for every weekday.</param>
    /// <param name="BeforeSchool">They also come before school, from <see cref="BeforeSchoolFrom"/> to <see cref="BeforeSchoolUntil"/>.</param>
    public sealed record CalgaryChild(
        int Number, string FirstName, string LastName, int AgeInMonths, DemoData.DemoRoom Room, TimeOnly Arrives, TimeOnly Leaves,
        (string Name, string Is) Guardian, (string Name, string Is)? Emergency, IReadOnlyList<DayOfWeek>? Days = null, bool BeforeSchool = false)
    {
        public Guid Id => CalgaryDemoData.Id(2, Number);

        public Guid GuardianId => CalgaryDemoData.Id(3, Number);

        public Guid EmergencyId => CalgaryDemoData.Id(4, Number);

        /// <summary>Six months before the demo data is made, or when they turned one: Cubs takes nobody younger.</summary>
        public int StartedMonthsAgo => Math.Min(6, AgeInMonths - 12);

        public bool ComesOn(DayOfWeek day) =>
            Days?.Contains(day) ?? day is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

        /// <summary>Their usual visits on a day they come, in order.</summary>
        public IReadOnlyList<(TimeOnly From, TimeOnly Until)> Visits =>
            BeforeSchool ? [(BeforeSchoolFrom, BeforeSchoolUntil), (Arrives, Leaves)] : [(Arrives, Leaves)];
    }

    public static readonly TimeOnly BeforeSchoolFrom = new(7, 15);
    public static readonly TimeOnly BeforeSchoolUntil = new(8, 30);

    /// <summary>The demo parent's child.</summary>
    public static readonly CalgaryChild Poppy = new(4, "Poppy", "Lindgren", 22, Foxes, new(8, 0), new(16, 30), ("Calgary Parent", "Mother"), ("Ingrid Lindgren", "Grandmother"));

    /// <summary>Has a severe allergy to tree nuts.</summary>
    public static readonly CalgaryChild Anika = new(6, "Anika", "Bhatt", 25, Foxes, new(7, 40), new(16, 10), ("Ritu Bhatt", "Mother"), ("Sanjay Bhatt", "Grandfather"));

    /// <summary>His father may not pick him up.</summary>
    public static readonly CalgaryChild Theo = new(7, "Theo", "Blackwood", 27, Foxes, new(8, 15), new(17, 0), ("Hazel Blackwood", "Mother"), ("Joan Ferris", "Aunt"));

    /// <summary>Her mother said no to the library.</summary>
    public static readonly CalgaryChild Saoirse = new(8, "Saoirse", "Quinn", 29, Foxes, new(7, 25), new(16, 0), ("Maeve Quinn", "Mother"), ("Declan Quinn", "Grandfather"));

    /// <summary>One day of last month nobody checked him out.</summary>
    public static readonly CalgaryChild Kofi = new(9, "Kofi", "Asante", 31, Foxes, new(8, 30), new(17, 20), ("Efua Asante", "Mother"), ("Kwame Asante", "Uncle"));

    public static readonly CalgaryChild Elsie = new(10, "Elsie", "Novak", 33, Foxes, new(9, 10), new(17, 10), ("Hana Novak", "Mother"), ("Jan Novak", "Grandfather"));

    /// <summary>Comes on Tuesdays and Thursdays only.</summary>
    public static readonly CalgaryChild Diego = new(13, "Diego", "Ramos", 42, Bears, new(8, 30), new(15, 30), ("Lucia Ramos", "Mother"), ("Pablo Ramos", "Grandfather"),
        [DayOfWeek.Tuesday, DayOfWeek.Thursday]);

    public static readonly CalgaryChild Rowan = new(11, "Rowan", "Fletcher", 38, Bears, new(8, 10), new(16, 15), ("Kate Fletcher", "Mother"), ("Tom Fletcher", "Uncle"));

    public static readonly CalgaryChild Nina = new(14, "Nina", "Volkov", 44, Bears, new(8, 5), new(16, 20), ("Irina Volkov", "Mother"), ("Anton Volkov", "Grandfather"));

    public static readonly CalgaryChild Mei = new(16, "Mei", "Tanaka", 50, Owls, new(8, 40), new(16, 45), ("Yuki Tanaka", "Mother"), ("Kenta Tanaka", "Grandfather"));

    /// <summary>Was away for the whole of last month.</summary>
    public static readonly CalgaryChild Jasper = new(15, "Jasper", "Lavoie", 45, Bears, new(8, 40), new(16, 0), ("Renee Lavoie", "Mother"), ("Marc Lavoie", "Uncle"));

    /// <summary>Has nobody on file to call when her parent can't be reached.</summary>
    public static readonly CalgaryChild Fatima = new(18, "Fatima", "Siddiqui", 55, Owls, new(9, 0), new(16, 40), ("Sana Siddiqui", "Mother"), null);

    /// <summary>Has asthma.</summary>
    public static readonly CalgaryChild Oscar = new(17, "Oscar", "Grant", 53, Owls, new(8, 40), new(16, 50), ("Leah Grant", "Mother"), ("Peter Grant", "Grandfather"));

    /// <summary>Pays less than the price list says, for a reason (<see cref="CalgaryDemoBilling"/>).</summary>
    public static readonly CalgaryChild Layla = new(12, "Layla", "Hassan", 40, Bears, new(8, 20), new(16, 10), ("Mona Hassan", "Mother"), ("Karim Hassan", "Uncle"));

    public static readonly CalgaryChild Hugo = new(19, "Hugo", "Bergeron", 57, Owls, new(8, 50), new(16, 30), ("Claire Bergeron", "Mother"), ("Luc Bergeron", "Grandfather"));

    public static readonly CalgaryChild Aiden = new(21, "Aiden", "Murray", 75, HomeworkClub, new(15, 15), new(17, 20), ("Beth Murray", "Mother"), ("Colin Murray", "Uncle"), BeforeSchool: true);

    /// <summary>The province pays most of her care.</summary>
    public static readonly CalgaryChild Zainab = new(22, "Zainab", "Osman", 84, HomeworkClub, new(15, 20), new(17, 30), ("Hodan Osman", "Mother"), ("Ali Osman", "Uncle"), BeforeSchool: true);

    public static readonly CalgaryChild Lukas = new(23, "Lukas", "Weber", 92, HomeworkClub, new(15, 20), new(17, 0), ("Anna Weber", "Mother"), ("Jonas Weber", "Uncle"));

    /// <summary>Her mother hasn't paid this month.</summary>
    public static readonly CalgaryChild Chiara = new(24, "Chiara", "Conti", 101, HomeworkClub, new(15, 25), new(17, 40), ("Elisa Conti", "Mother"), ("Marco Conti", "Grandfather"));

    /// <summary>Nobody has chosen his fee yet, so he can't be billed.</summary>
    public static readonly CalgaryChild Dylan = new(25, "Dylan", "Price", 112, HomeworkClub, new(15, 25), new(17, 45), ("Carys Price", "Mother"), ("Gareth Price", "Uncle"));

    /// <summary>
    /// 25 children. Each room's come once its first educator is there and leave before the last one
    /// does (<see cref="Shifts"/>), and only six are left in Foxes once one of its two has gone home.
    /// </summary>
    public static readonly IReadOnlyList<CalgaryChild> Children =
    [
        new(1, "Wren", "Halliday", 14, Cubs, new(8, 5), new(16, 20), ("Nora Halliday", "Mother"), ("Paul Halliday", "Grandfather")),
        new(2, "Idris", "Farah", 15, Cubs, new(8, 15), new(16, 0), ("Amina Farah", "Mother"), ("Yusuf Farah", "Uncle")),
        new(3, "Juniper", "Cole", 17, Cubs, new(8, 45), new(16, 15), ("Dana Cole", "Mother"), ("Megan Cole", "Aunt")),
        Poppy,
        new(5, "Mateus", "Oliveira", 24, Foxes, new(7, 10), new(15, 20), ("Paula Oliveira", "Mother"), ("Rui Oliveira", "Uncle")),
        Anika,
        Theo,
        Saoirse,
        Kofi,
        Elsie,
        Rowan,
        Layla,
        Diego,
        Nina,
        Jasper,
        Mei,
        Oscar,
        Fatima,
        Hugo,
        new(20, "Ruby", "McAllister", 60, Owls, new(9, 5), new(16, 50), ("Jean McAllister", "Mother"), ("Iris McAllister", "Grandmother")),
        Aiden,
        Zainab,
        Lukas,
        Chiara,
        Dylan,
    ];

    /// <summary>The demo parent's phone and everyone else's: 403-555-0101 to 0125 for parents, 0151 to 0175 for the others.</summary>
    public static string GuardianPhone(CalgaryChild child) => $"403-555-01{child.Number:D2}";

    /// <summary>See <see cref="GuardianPhone"/>.</summary>
    public static string EmergencyPhone(CalgaryChild child) => $"403-555-01{child.Number + 50:D2}";

    /// <summary>The id of what links a child to someone on their file: 0 for the parent, 1 for the person to call.</summary>
    public static Guid ChildContactId(CalgaryChild child, int which) => Id(5, (child.Number * 10) + which);

    /// <summary>Theo's father, who may not pick him up.</summary>
    public const string RestrictedContactName = "Marcus Blackwood";

    public static readonly Guid RestrictedContactId = Id(6, 1);

    public static readonly Guid AnikaAllergyId = Id(7, 1);

    public static readonly Guid OscarAsthmaId = Id(7, 2);

    /// <summary>The id of the usual week, immunization record or photo consent of a child.</summary>
    public static Guid UsualWeekId(CalgaryChild child) => Id(8, child.Number);

    /// <summary>The usual week of a child who comes before school, for a demo made when a day could hold one visit only.</summary>
    public static Guid UsualWeekWithBothVisitsId(CalgaryChild child) => Id(28, child.Number);

    /// <summary>
    /// What parents allowed (Alberta plan, task 18): Aiden and Zainab leave for school in the morning, and
    /// Dylan may go home on his own.
    /// </summary>
    public static readonly IReadOnlyList<DemoPermission> Permissions =
    [
        new(Aiden, LeavingFor.School, new(8, 25), "Ben walks him to the school next door"),
        new(Zainab, LeavingFor.School, new(8, 25), "Ben walks her to the school next door"),
        new(Dylan, LeavingFor.Home, new(17, 30), "Lives across the street; his mother watches from her door"),
    ];

    /// <summary>A parent's permission for a child to leave with nobody from the pickup list.</summary>
    public sealed record DemoPermission(CalgaryChild Child, LeavingFor LeavesFor, TimeOnly LeavesAt, string How)
    {
        public Guid Id => CalgaryDemoData.Id(27, Child.Number);
    }

    /// <summary>
    /// What two families said about the week after the demo data is added (gaps in the plan, task 2): Nina is
    /// away all week, as her mother said on the phone, and on Wednesday a friend picks Poppy up, as the demo
    /// parent wrote on their own page, where they can take it back.
    /// </summary>
    public static readonly IReadOnlyList<DemoNotice> Notices =
    [
        new(Nina, AttendanceNoticeKind.Away, HeardBy.Phone, Weekday: 0, Days: 5, Reason: AwayReason.Vacation),
        new(Poppy, AttendanceNoticeKind.Pickup, HeardBy.FamilyPage, Weekday: 2, At: new(15, 30), Person: new("Annika Berg", "Family friend", "403-555-0130")),
    ];

    /// <summary>What a child's parent said about a day of the next week, or several.</summary>
    /// <param name="Weekday">The first day: 0 is Monday.</param>
    public sealed record DemoNotice(
        CalgaryChild Child, AttendanceNoticeKind Kind, HeardBy Heard, int Weekday, int Days = 1, TimeOnly? At = null, AwayReason? Reason = null, NamedPerson? Person = null)
    {
        public Guid Id => CalgaryDemoData.Id(31, Child.Number);
    }

    /// <summary>The phone the educators take along on an outing.</summary>
    public const string OutingPhone = "403-555-0140";

    /// <summary>
    /// The place three rooms go to most mornings (gaps in the plan, task 5). Parents signed for it with the
    /// enrolment forms, except Fatima's mother, who hasn't answered yet.
    /// </summary>
    public static DemoOuting Playground(DateOnly madeOn) => new(
        Id(32, 1),
        new OutingPlan(
            OutingKind.Regular, "Playground on the next block", "Free play on the slides and swings, and in the sand", null, null, null,
            "Most mornings, for about 45 minutes", "On foot, 5 minutes", "The rooms' usual educators, with the same ratios as inside",
            $"{OutingPhone}, the phone the educators take along"),
        [(Id(33, 1), Foxes), (Id(33, 2), Bears), (Id(33, 3), Owls)],
        Children.Where(c => (c.Room == Foxes || c.Room == Bears || c.Room == Owls) && c != Fatima)
            .Select(c => new DemoConsent(Id(34, c.Number), c, MayGo: true, madeOn.AddMonths(-c.StartedMonthsAgo))).ToList());

    /// <summary>
    /// A walk to the library in a week, when tablets show it already, or on the Monday after when that is a
    /// weekend (gaps in the plan, task 5). Saoirse stays at the centre, and four families haven't answered
    /// yet, the demo parent among them.
    /// </summary>
    public static DemoOuting Library(DateOnly today)
    {
        var inAWeek = today.AddDays(7);
        var day = inAWeek.AddDays(inAWeek.DayOfWeek switch { DayOfWeek.Saturday => 2, DayOfWeek.Sunday => 1, _ => 0 });
        CalgaryChild[] notAnswered = [Poppy, Elsie, Nina, Jasper];
        return new(
            DayId(10, day, 0, 0),
            new OutingPlan(
                OutingKind.OneDay, "Public library", "Story time, and then each child chooses a book", day, new(9, 30), new(11, 15), null,
                "On foot, 10 minutes each way", "3 educators for up to 12 children", $"{OutingPhone}, the phone the educators take along",
                "Please dress your child for the walk."),
            [(DayId(11, day, 1, 0), Foxes), (DayId(11, day, 2, 0), Bears)],
            Children.Where(c => (c.Room == Foxes || c.Room == Bears) && !notAnswered.Contains(c))
                .Select(c => new DemoConsent(DayId(12, day, c.Number, 0), c, MayGo: c != Saoirse, today)).ToList());
    }

    /// <summary>An outing with its rooms, and what families signed on paper about it.</summary>
    public sealed record DemoOuting(Guid Id, OutingPlan Plan, IReadOnlyList<(Guid Id, DemoData.DemoRoom Room)> Rooms, IReadOnlyList<DemoConsent> Consents);

    public sealed record DemoConsent(Guid Id, CalgaryChild Child, bool MayGo, DateOnly SignedOn);

    /// <summary>
    /// What the centre's calendar has (gaps in the plan, task 7): a potluck in two weeks or so, a Friday at
    /// least three weeks ahead on which the centre is closed for training, and a Friday after it without
    /// school, when the Homework Club's children come for the whole day. Nothing is today or next week, so the
    /// demo's days stay as they are. The holidays aren't in it: the director adds them on the page.
    /// </summary>
    public static IReadOnlyList<CalendarEntry> Calendar(DateOnly today)
    {
        var potluck = OpenFrom(today.AddDays(14));
        var training = OpenFriday(today.AddDays(21));
        var noSchool = OpenFriday(training.AddDays(1));
        return
        [
            new(DayId(13, potluck, 0, 0), CalendarKind.Event, potluck, potluck, "Family potluck", new(17, 0), new(18, 30), "Bring a dish to share, without nuts please."),
            new(DayId(13, training, 1, 0), CalendarKind.Closed, training, training, "Staff training"),
            new(DayId(13, noSchool, 2, 0), CalendarKind.NoSchool, noSchool, noSchool, "Professional development day", RoomIds: [HomeworkClub.Id]),
        ];
    }

    /// <summary>The room a day in the calendar is about.</summary>
    public static Guid CalendarRoomId(CalendarEntry entry) => DayId(14, entry.FirstDay, 0, 0);

    /// <summary>The first open Friday on or after a day.</summary>
    private static DateOnly OpenFriday(DateOnly day)
    {
        while (day.DayOfWeek != DayOfWeek.Friday || !IsOpen(day))
        {
            day = day.AddDays(1);
        }
        return day;
    }

    /// <summary>
    /// Anika's plan for her tree-nut allergy (gaps in the plan, task 6). Her mother signed it on paper, and
    /// everyone but Sophie, who is new, has read it. Her EpiPens expire in <see cref="AnikaMedicationDays"/>
    /// days, so the director is told to ask for new ones. What staff do follows the anaphylaxis emergency
    /// plan on allergyaware.ca (January 2025).
    /// </summary>
    public static readonly IndividualPlanContent AnikaPlan = new(
        SevereAllergy: true, MedicalNeed: false,
        "Anaphylactic allergy to tree nuts, such as almonds, cashews and walnuts",
        "Hives, or swelling of the face, lips or tongue\nCoughing, wheezing or trouble breathing\nVomiting or belly pain\nPale skin, weakness or passing out",
        "1. Give the EpiPen Jr at the first sign, in the outer thigh, and write down the time.\n2. Call 911 and say it is a life-threatening allergic reaction.\n3. If she is no better after 5 minutes, give the second EpiPen Jr.\n4. She goes to the hospital by ambulance, even if she feels better.\n5. Call her mother.",
        "Two EpiPen Jr, in the red bag by the Foxes door: up high, out of the children's reach, and never locked",
        "The Foxes educators, in the red bag",
        "No tree nuts in the room, in snacks or in crafts. Elena checks each label before she cooks.",
        Away: "The red bag goes wherever Anika goes: outdoors, on outings and in an evacuation.",
        Note: "Her grandfather knows how to give the EpiPen too.");

    public static readonly Guid AnikaPlanId = Id(35, 6);

    public static readonly Guid AnikaPlanAgreementId = Id(36, 6);

    /// <summary>How long Anika's EpiPens are good for, from the day the plan is added.</summary>
    public const int AnikaMedicationDays = 25;

    public static Guid AnikaPlanReadingId(CalgaryStaff reader) => Id(37, reader.Number);

    /// <summary>See <see cref="UsualWeekId"/>.</summary>
    public static Guid ImmunizationId(CalgaryChild child) => Id(9, child.Number);

    /// <summary>See <see cref="UsualWeekId"/>.</summary>
    public static Guid PhotoConsentId(CalgaryChild child) => Id(10, child.Number);

    /// <summary>A demo staff member.</summary>
    /// <param name="Pin">Their classroom tablet PIN, public on purpose like the Ontario demo's.</param>
    /// <param name="StartedDaysAgo">Counts from the day the demo data is first made, as their credentials do.</param>
    public sealed record CalgaryStaff(
        int Number, string FullName, StaffKind Kind, StaffQualification Qualification, string? Pin, int StartedDaysAgo, bool StandsInForSupervisor = false)
    {
        public Guid Id => CalgaryDemoData.Id(11, Number);

        /// <summary>The number on their early childhood educator certificate.</summary>
        public string? Certificate => StaffQualifications.LevelOf(Qualification) is null ? null : $"DEMO-AB-{3000 + Number}";
    }

    public static readonly CalgaryStaff Priya = new(1, "Priya Nair", StaffKind.Supervisor, StaffQualification.EarlyChildhoodEducatorLevel3, "2580", 480);
    public static readonly CalgaryStaff Caleb = new(2, "Caleb Ross", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel3, "1357", 400, StandsInForSupervisor: true);
    public static readonly CalgaryStaff Tala = new(3, "Tala Cruz", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, "2468", 590);
    public static readonly CalgaryStaff Joy = new(4, "Joy Adeyemi", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, "7531", 320);
    public static readonly CalgaryStaff Hannah = new(5, "Hannah Weiss", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "3690", 1060);
    public static readonly CalgaryStaff Mehdi = new(6, "Mehdi Karimi", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "1470", 690);
    public static readonly CalgaryStaff Ben = new(7, "Ben Tran", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, "8642", 340);

    /// <summary>Started three weeks ago and isn't certified yet, so she isn't left alone with children.</summary>
    public static readonly CalgaryStaff Sophie = new(8, "Sophie Lam", StaffKind.Employee, StaffQualification.None, "9517", 21);

    /// <summary>The cook, who has no PIN and no shifts: staff of the kind "Other" don't sign in to rooms.</summary>
    public static readonly CalgaryStaff Elena = new(9, "Elena Popov", StaffKind.Other, StaffQualification.None, null, 380);

    /// <summary>
    /// The program supervisor at Level 3, someone at Level 3 who stands in for her, three at Level 2,
    /// two at Level 1, one not certified yet, and a cook.
    /// </summary>
    public static readonly IReadOnlyList<CalgaryStaff> Staff = [Priya, Caleb, Tala, Joy, Hannah, Mehdi, Ben, Sophie, Elena];

    /// <summary>A demo credential, with days counted as <see cref="CalgaryStaff"/>'s are.</summary>
    public sealed record CalgaryCredential(CalgaryStaff Staff, StaffCredentialKind Kind, int IssuedDaysAgo, int? ExpiresInDays = null)
    {
        public Guid Id => CalgaryDemoData.Id(12, (Staff.Number * 10) + (int)Kind);

        public string Reference => Kind == StaffCredentialKind.EceCertificate ? Staff.Certificate! : $"DEMO-{(Kind == StaffCredentialKind.FirstAid ? "FA" : "RC")}-{4000 + Staff.Number}";
    }

    /// <summary>
    /// Everyone's certificate, first aid and record check, as Alberta asks for them
    /// (<c>AlbertaStaffRules</c>). Two need following up: Hannah's first aid expires in 20 days, and her
    /// record check is three years old in 25. Mehdi's first aid expired 10 days ago, which asks nothing
    /// of the centre while one in two of its educators still have it. Sophie has her record check, and
    /// neither first aid nor a certificate. First aid lasts about three years.
    /// </summary>
    public static readonly IReadOnlyList<CalgaryCredential> Credentials =
    [
        new(Priya, StaffCredentialKind.EceCertificate, 2000), new(Priya, StaffCredentialKind.FirstAid, 300, 795), new(Priya, StaffCredentialKind.VulnerableSectorCheck, 500),
        new(Caleb, StaffCredentialKind.EceCertificate, 1500), new(Caleb, StaffCredentialKind.FirstAid, 200, 895), new(Caleb, StaffCredentialKind.VulnerableSectorCheck, 420),
        new(Tala, StaffCredentialKind.EceCertificate, 900), new(Tala, StaffCredentialKind.FirstAid, 400, 695), new(Tala, StaffCredentialKind.VulnerableSectorCheck, 600),
        new(Joy, StaffCredentialKind.EceCertificate, 700), new(Joy, StaffCredentialKind.FirstAid, 90, 1005), new(Joy, StaffCredentialKind.VulnerableSectorCheck, 330),
        new(Hannah, StaffCredentialKind.EceCertificate, 1200), new(Hannah, StaffCredentialKind.FirstAid, 1075, 20), new(Hannah, StaffCredentialKind.VulnerableSectorCheck, 1070),
        new(Mehdi, StaffCredentialKind.EceCertificate, 650), new(Mehdi, StaffCredentialKind.FirstAid, 1105, -10), new(Mehdi, StaffCredentialKind.VulnerableSectorCheck, 700),
        new(Ben, StaffCredentialKind.EceCertificate, 800), new(Ben, StaffCredentialKind.FirstAid, 250, 845), new(Ben, StaffCredentialKind.VulnerableSectorCheck, 350),
        new(Sophie, StaffCredentialKind.VulnerableSectorCheck, 40),
        new(Elena, StaffCredentialKind.VulnerableSectorCheck, 390),
    ];

    /// <summary>A demo training on the centre's policies (gaps in the plan, task 1), with days counted as <see cref="CalgaryStaff"/>'s are.</summary>
    public sealed record CalgaryTraining(int Number, int DaysAgo, string How, IReadOnlyList<string> PolicyKeys, IReadOnlyList<CalgaryStaff> People)
    {
        public Guid Id => CalgaryDemoData.Id(29, Number);

        public Guid PersonId(CalgaryStaff member) => CalgaryDemoData.Id(30, (Number * 100) + member.Number);
    }

    /// <summary>
    /// Who was trained on the four policies the licensing handbook names, as <c>TrainingRules</c> calls them:
    /// everyone at a staff meeting, and Sophie on two of them on her first day. She still has two to do.
    /// </summary>
    public static readonly IReadOnlyList<CalgaryTraining> Trainings =
    [
        new(1, 90, "Staff meeting, each policy read and discussed", ["child-guidance", "emergencies", "staff-screening", "staff-under-18"],
            [Priya, Caleb, Tala, Joy, Hannah, Mehdi, Ben, Elena]),
        new(2, 21, "First day, with Priya", ["child-guidance", "emergencies"], [Sophie]),
    ];

    /// <summary>What an educator is paid an hour from their first day, or since a raise in the middle of last month.</summary>
    public sealed record CalgaryWage(CalgaryStaff Staff, decimal HourlyRate, bool IsSalaried = false, bool IsRaise = false)
    {
        public Guid Id => CalgaryDemoData.Id(19, (Staff.Number * 10) + (IsRaise ? 1 : 0));

        /// <param name="madeOn">The day the demo data was first made.</param>
        public DateOnly StartsOn(DateOnly madeOn) => IsRaise ? LastMonth(madeOn).AddDays(15) : madeOn.AddDays(-Staff.StartedDaysAgo);
    }

    /// <summary>
    /// The certified educators' wages, for the monthly claim. Priya is on a salary, Mehdi had a raise in
    /// the middle of last month, and Joy's isn't recorded, so the claim has one to ask for.
    /// </summary>
    public static readonly IReadOnlyList<CalgaryWage> Wages =
    [
        new(Priya, 33.50m, IsSalaried: true), new(Caleb, 27.25m), new(Tala, 23.75m), new(Hannah, 20.50m), new(Mehdi, 19.75m), new(Mehdi, 20.50m, IsRaise: true),
        new(Ben, 22.75m),
    ];

    /// <summary>The paid staff meeting Tala stayed for last month, after the centre closed: added to the claim by hand.</summary>
    public static readonly Guid TalaMeetingId = Id(20, 1);

    /// <summary>See <see cref="TalaMeetingId"/>.</summary>
    public const int TalaMeetingMinutes = 90;

    /// <summary>The first day of the month before a day's.</summary>
    public static DateOnly LastMonth(DateOnly day) => new DateOnly(day.Year, day.Month, 1).AddMonths(-1);

    /// <summary>One stretch of a staff member's usual weekday: the room (none for the supervisor), the local times and the unpaid break.</summary>
    public sealed record CalgaryShift(CalgaryStaff Staff, DemoData.DemoRoom? Room, TimeOnly StartsAt, TimeOnly EndsAt, TimeOnly? BreakAt = null)
    {
        public const int BreakLength = 30;

        public int BreakMinutes => BreakAt is null ? 0 : BreakLength;
    }

    /// <summary>
    /// The staff's usual weekday. From 7:00, when the centre opens, Caleb stands in for Priya until she
    /// comes at 9:30, and she stays until it closes at 6:00, so there is a supervisor on duty all day.
    /// Someone with first aid always is too. Ben comes before school and again after it.
    /// </summary>
    public static readonly IReadOnlyList<CalgaryShift> Shifts =
    [
        new(Priya, null, new(9, 30), new(18, 0), new(13, 0)),
        new(Caleb, Foxes, new(7, 0), new(15, 30), new(12, 30)),
        new(Tala, Cubs, new(8, 0), new(16, 30), new(12, 15)),
        new(Joy, Bears, new(8, 0), new(16, 30), new(13, 0)),
        new(Hannah, Foxes, new(9, 0), new(17, 30), new(13, 15)),
        new(Mehdi, Owls, new(8, 30), new(17, 0), new(12, 45)),
        new(Ben, HomeworkClub, new(7, 0), new(9, 0)),
        new(Ben, HomeworkClub, new(14, 45), new(18, 0)),
        new(Sophie, Cubs, new(8, 30), new(16, 30), new(13, 0)),
    ];

    /// <summary>
    /// The shifts planned for a weekday, for everyone who has started by then. On the Thursday of the
    /// week after the demo data is made Priya leaves at 3:00, so from 3:30, when Caleb goes home too, no
    /// supervisor is on duty. That is the gap the schedule's "Who must be on duty" finds; it looks at
    /// whole hours, so it says from 3:00.
    /// </summary>
    /// <param name="madeOn">The day the demo data was first made.</param>
    public static IEnumerable<(Guid Id, CalgaryShift Shift)> PlannedOn(DateOnly day, DateOnly madeOn)
    {
        if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            yield break;
        }
        var priyaLeavesEarly = day == Monday(madeOn).AddDays(10);
        for (var index = 0; index < Shifts.Count; index++)
        {
            var shift = Shifts[index];
            if (day >= madeOn.AddDays(-shift.Staff.StartedDaysAgo))
            {
                yield return (DayId(4, day, index, 0), priyaLeavesEarly && shift.Staff == Priya ? shift with { EndsAt = new(15, 0) } : shift);
            }
        }
    }

    /// <summary>The Monday of a day's week.</summary>
    public static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>Joy's request for the Friday of the week after the demo data is made, waiting for the director.</summary>
    public static readonly Guid JoyTimeOffId = Id(13, 1);

    /// <summary>Whether the centre is open: on weekdays, except the holidays that keep their date from year to year.</summary>
    public static bool IsOpen(DateOnly day) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && (day.Month, day.Day) is not ((1, 1) or (7, 1) or (11, 11) or (12, 25));

    /// <summary>The first open day on or after a day.</summary>
    public static DateOnly OpenFrom(DateOnly day)
    {
        while (!IsOpen(day))
        {
            day = day.AddDays(1);
        }
        return day;
    }

    /// <summary>The last open day before a day.</summary>
    public static DateOnly OpenBefore(DateOnly day)
    {
        do
        {
            day = day.AddDays(-1);
        }
        while (!IsOpen(day));
        return day;
    }

    /// <summary>Something that happened at the door or in a room, at a local time.</summary>
    /// <param name="LeftFor">For a child who left as their parent allowed (<see cref="Permissions"/>); the others go home with their parent.</param>
    public sealed record DemoEvent(
        Guid Id, AttendanceKind Kind, CalgaryChild? Child, CalgaryStaff? Staff, DemoData.DemoRoom? Room, TimeOnly At, string? Note = null, LeavingFor? LeftFor = null);

    /// <summary>A punch on the time clock, at a local time.</summary>
    public sealed record DemoPunch(Guid Id, CalgaryStaff Staff, TimePunchKind Kind, TimeOnly At);

    private static readonly string[] AbsenceReasons = ["Has a cold", "Day at home with family", "Dentist appointment", "Fever overnight"];

    /// <summary>
    /// A day's attendance, the same each time it is asked for. Children come and go within ten minutes
    /// of their usual times, always while an educator is in their room, and each is away about one day in
    /// twenty. Two things are meant to be found in it each month: on the second Tuesday nobody checks
    /// Kofi out, so he still counts in Foxes when everyone has gone home, and on the second Thursday
    /// Hannah comes in late (<see cref="HannahsStart"/>), so Foxes has seven children with one educator,
    /// where Alberta allows six.
    /// </summary>
    /// <param name="madeOn">The day the demo data was first made. Jasper is away for the whole month before it, and Sophie started three weeks before.</param>
    public static IEnumerable<DemoEvent> AttendanceOn(DateOnly day, DateOnly madeOn)
    {
        if (!IsOpen(day))
        {
            yield break;
        }
        for (var index = 0; index < Shifts.Count; index++)
        {
            var shift = Shifts[index];
            if (shift.Room is null || day < madeOn.AddDays(-shift.Staff.StartedDaysAgo))
            {
                continue;
            }
            yield return new(DayId(2, day, 100 + index, 0), AttendanceKind.StaffSignedIn, null, shift.Staff, shift.Room, shift.StartsAt.AddMinutes(MinutesLate(shift, day)));
            yield return new(DayId(2, day, 100 + index, 1), AttendanceKind.StaffSignedOut, null, shift.Staff, null, shift.EndsAt);
        }
        var awayMonth = new DateOnly(madeOn.Year, madeOn.Month, 1).AddMonths(-1);
        foreach (var child in Children.Where(c => c.ComesOn(day.DayOfWeek)))
        {
            if (child == Jasper && (day.Year, day.Month) == (awayMonth.Year, awayMonth.Month))
            {
                yield return new(DayId(2, day, child.Number, 0), AttendanceKind.ChildAbsent, child, null, null, new(9, 0), "Away with family this month");
                continue;
            }
            if ((day.DayNumber + (child.Number * 7)) % 19 == 0 && !HasSomethingToFind(child, day))
            {
                yield return new(DayId(2, day, child.Number, 0), AttendanceKind.ChildAbsent, child, null, null, new(9, 0), AbsenceReasons[day.DayNumber % AbsenceReasons.Length]);
                continue;
            }
            if (child.BeforeSchool)
            {
                yield return new(DayId(2, day, child.Number, 1), AttendanceKind.ChildCheckedIn, child, null, child.Room, BeforeSchoolFrom.AddMinutes(Minutes(day, child.Number + 1)));
                yield return new(DayId(2, day, child.Number, 2), AttendanceKind.ChildCheckedOut, child, null, null, BeforeSchoolUntil.AddMinutes(-Minutes(day, child.Number + 2)), LeftFor: LeavingFor.School);
            }
            yield return new(DayId(2, day, child.Number, 3), AttendanceKind.ChildCheckedIn, child, null, child.Room, child.Arrives.AddMinutes(Minutes(day, child.Number)));
            if (!(child == Kofi && IsKofisDay(day)))
            {
                yield return new(DayId(2, day, child.Number, 4), AttendanceKind.ChildCheckedOut, child, null, null, child.Leaves.AddMinutes(-Minutes(day, child.Number + 3)),
                    LeftFor: child == Dylan ? LeavingFor.Home : null);
            }
        }
    }

    /// <summary>
    /// A day's punches, a few minutes around each shift, with the break in the middle. On the third
    /// Wednesday of each month Mehdi forgets to clock out, so Timesheets has something to correct.
    /// </summary>
    /// <param name="madeOn">See <see cref="AttendanceOn"/>.</param>
    public static IEnumerable<DemoPunch> PunchesOn(DateOnly day, DateOnly madeOn)
    {
        if (!IsOpen(day))
        {
            yield break;
        }
        for (var index = 0; index < Shifts.Count; index++)
        {
            var shift = Shifts[index];
            var staff = shift.Staff;
            if (day < madeOn.AddDays(-staff.StartedDaysAgo))
            {
                continue;
            }
            yield return new(DayId(3, day, index, 0), staff, TimePunchKind.ClockIn, shift.StartsAt.AddMinutes(MinutesLate(shift, day) - (Minutes(day, index) / 3)));
            if (shift.BreakAt is { } breakAt)
            {
                yield return new(DayId(3, day, index, 1), staff, TimePunchKind.BreakStart, breakAt);
                yield return new(DayId(3, day, index, 2), staff, TimePunchKind.BreakEnd, breakAt.AddMinutes(CalgaryShift.BreakLength));
            }
            if (!(staff == Mehdi && IsNth(day, DayOfWeek.Wednesday, 3)))
            {
                yield return new(DayId(3, day, index, 3), staff, TimePunchKind.ClockOut, shift.EndsAt.AddMinutes(Minutes(day, index + 5) / 3));
            }
        }
    }

    /// <summary>Something in a child's daily report, at a local time. A nap is recorded when the child wakes.</summary>
    public sealed record DemoReportEntry(
        Guid Id, CalgaryChild Child, ReportEntryKind Kind, TimeOnly At, string? Lunch = null, AmountEaten? Eaten = null, TimeOnly? AsleepFrom = null, Mood? Mood = null);

    private static readonly string[] Lunches = ["Beef barley soup and a bun", "Butter chicken with rice", "Pasta with lentil sauce", "Turkey meatballs and mashed potatoes", "Fish cakes and peas"];

    /// <summary>
    /// Poppy's lunch, nap and mood on each day she comes, the same each time it is asked for: the demo
    /// parent has a report to read for every day, and Foxes' records for the month have one child's reports.
    /// </summary>
    /// <param name="madeOn">See <see cref="AttendanceOn"/>.</param>
    public static IEnumerable<DemoReportEntry> ReportOn(DateOnly day, DateOnly madeOn)
    {
        if (!CameOn(Poppy, day, madeOn))
        {
            yield break;
        }
        yield return new(DayId(6, day, Poppy.Number, 0), Poppy, ReportEntryKind.Meal, new(11, 50),
            Lunch: Lunches[(int)day.DayOfWeek - 1], Eaten: Minutes(day, 40) < 3 ? AmountEaten.Half : AmountEaten.Most);
        yield return new(DayId(6, day, Poppy.Number, 1), Poppy, ReportEntryKind.Nap, new TimeOnly(14, 5).AddMinutes(Minutes(day, 41)),
            AsleepFrom: new TimeOnly(12, 40).AddMinutes(Minutes(day, 42)));
        yield return new(DayId(6, day, Poppy.Number, 2), Poppy, ReportEntryKind.Mood, new(15, 40), Mood: Minutes(day, 43) < 2 ? Mood.Tired : Mood.Happy);
    }

    /// <summary>The id of what says a child's report for a day was sent to the family, so they can read it.</summary>
    public static Guid ReportSentId(DateOnly day, CalgaryChild child) => DayId(7, day, child.Number, 0);

    /// <summary>Whether a child was at the centre on a day.</summary>
    private static bool CameOn(CalgaryChild child, DateOnly day, DateOnly madeOn) =>
        AttendanceOn(day, madeOn).Any(e => e.Child == child && e.Kind == AttendanceKind.ChildCheckedIn);

    /// <summary>When Hannah comes on the second Thursday of a month, 45 minutes after her shift starts.</summary>
    public static readonly TimeOnly HannahsStart = new(9, 45);

    private static int MinutesLate(CalgaryShift shift, DateOnly day) =>
        shift.Staff == Hannah && IsHannahsDay(day) ? (int)(HannahsStart - shift.StartsAt).TotalMinutes : 0;

    private static bool IsHannahsDay(DateOnly day) => IsNth(day, DayOfWeek.Thursday, 2);

    private static bool IsKofisDay(DateOnly day) => IsNth(day, DayOfWeek.Tuesday, 2);

    // Nobody whose day has something to find is away on it.
    private static bool HasSomethingToFind(CalgaryChild child, DateOnly day) =>
        (child == Kofi && IsKofisDay(day)) || (child.Room == Foxes && IsHannahsDay(day));

    // Zero to nine minutes that look like chance and are the same each time.
    private static int Minutes(DateOnly day, int whose) => (int)(((uint)day.DayNumber * 31) + ((uint)whose * 17)) % 10;

    /// <summary>Whether a day is its month's first, second, third… of that weekday.</summary>
    private static bool IsNth(DateOnly day, DayOfWeek weekday, int nth) => day.DayOfWeek == weekday && (day.Day - 1) / 7 == nth - 1;

    /// <summary>An observation, on the last day every child in it came that is at least this many days before the demo data is made.</summary>
    public sealed record DemoObservation(Guid Id, int DaysAgo, string Text, LearningFoundation Goals, bool SharedWithFamily, IReadOnlyList<CalgaryChild> Children)
    {
        public DateOnly ObservedOn(DateOnly madeOn)
        {
            var day = madeOn.AddDays(-DaysAgo);
            while (!Children.All(c => CameOn(c, day, madeOn)))
            {
                day = day.AddDays(-1);
            }
            return day;
        }
    }

    /// <summary>
    /// Observations, tagged with the goals of Flight, Alberta's framework. Poppy has two shared with her
    /// family and one that isn't, so the demo parent sees two.
    /// </summary>
    public static readonly IReadOnlyList<DemoObservation> Observations =
    [
        new(Id(14, 1), 1, "Filled and emptied the same bucket at the sand table over and over, laughing each time it tipped.",
            LearningFoundation.PlayAndPlayfulness, true, [Poppy]),
        new(Id(14, 2), 3, "Pointed at the birds on the fence and said \"more bird\" until we all looked.",
            LearningFoundation.CommunicationAndLiteracies | LearningFoundation.PlayAndPlayfulness, true, [Poppy, Theo]),
        new(Id(14, 3), 6, "Took longer than usual to settle for her nap. Rubbing her back helped.",
            LearningFoundation.WellBeing, false, [Poppy]),
        new(Id(14, 4), 4, "Noticed there weren't enough trucks at the sand table and worked out turns with Oscar without being asked.",
            LearningFoundation.DiversityAndSocialResponsibility, true, [Mei, Oscar]),
        new(Id(14, 5), 2, "Built a ramp for the cars and made it steeper each time to see which one went farthest.",
            LearningFoundation.PlayAndPlayfulness, true, [Nina]),
        new(Id(14, 6), 5, "Got into his own boots and jacket, then showed Nina how the zipper goes.",
            LearningFoundation.WellBeing | LearningFoundation.DiversityAndSocialResponsibility, true, [Rowan, Nina]),
    ];

    /// <summary>The plans of Foxes and Bears for the week after the demo data is made. The weekday is 0 for Monday.</summary>
    public static readonly IReadOnlyList<(Guid Id, DemoData.DemoRoom Room, int Weekday, string Title, string? Description, LearningFoundation Goals)> PlannedActivities =
    [
        (Id(15, 1), Foxes, 0, "Ice in the water table", "Scoops, funnels and warm water to melt it.", LearningFoundation.PlayAndPlayfulness | LearningFoundation.WellBeing),
        (Id(15, 2), Foxes, 1, "Songs from home", "Families sent us a song each.", LearningFoundation.DiversityAndSocialResponsibility | LearningFoundation.CommunicationAndLiteracies),
        (Id(15, 3), Foxes, 2, "Big box tunnels", null, LearningFoundation.PlayAndPlayfulness),
        (Id(15, 4), Foxes, 3, "Story stones", "Each child picks a stone and says what happens next.", LearningFoundation.CommunicationAndLiteracies),
        (Id(15, 5), Bears, 0, "Shadow drawings", "Trace each other's shadow by the window, then again after lunch.", LearningFoundation.PlayAndPlayfulness),
        (Id(15, 6), Bears, 2, "Baking buns with Elena", "Everyone kneads their own.", LearningFoundation.DiversityAndSocialResponsibility | LearningFoundation.WellBeing),
    ];

    /// <summary>
    /// The waitlist: a baby and a three-year-old for daycare, the second with a sibling here, and a
    /// six-year-old for out-of-school care. The parents' addresses are at example.com, which takes no mail.
    /// </summary>
    public static readonly IReadOnlyList<(Guid Id, string FirstName, string LastName, int AgeInMonths, int StartsInMonths, int AskedDaysAgo, CareProgram Program, string Parent, string Email, WaitlistPriority Priority, string? Notes)> Waitlist =
    [
        (Id(16, 1), "Ezra", "Whitfield", 9, 4, 12, CareProgram.DayCare, "Lena Whitfield", "lena.whitfield@example.com", WaitlistPriority.None, "Parental leave ends in the spring."),
        (Id(16, 2), "Kenji", "Tanaka", 37, 2, 5, CareProgram.DayCare, "Yuki Tanaka", "yuki.tanaka@example.com", WaitlistPriority.Sibling, "Mei's younger brother."),
        (Id(16, 3), "Olive", "Carmichael", 74, 1, 20, CareProgram.OutOfSchoolCare, "Grant Carmichael", "grant.carmichael@example.com", WaitlistPriority.None, "Grade 1, before and after school."),
    ];

    public const string WaitlistPolicy =
        "Brothers and sisters of children already at Prairie Sky Calgary are offered a place first. "
        + "Everyone else is offered a place in the order they asked, as one opens in their child's age group. "
        + "There is no fee to join or stay on the waitlist.";

    /// <summary>One thing done about a demo incident: how long after the centre became aware, or on the next open day at a local time.</summary>
    public sealed record IncidentDone(ReportableIncidentStepKind Kind, int AfterMinutes, TimeOnly? NextOpenDayAt = null, string? Reference = null, string? Note = null);

    /// <summary>
    /// A demo incident to report, on the last open day this many days before the demo data is made. The
    /// centre was there when it happened, so it became aware at once.
    /// </summary>
    public sealed record CalgaryIncident(
        int Number, ReportableIncidentKind Kind, int DaysAgo, TimeOnly At, string WhatHappened, string ActionTaken, IReadOnlyList<IncidentDone> Done)
    {
        public Guid Id => CalgaryDemoData.Id(17, Number);

        public Guid StepId(ReportableIncidentStepKind kind) => CalgaryDemoData.Id(18, (Number * 100) + (int)kind);
    }

    /// <summary>
    /// Two incidents. An injury ten weeks ago has everything done. An intruder on the last open day was
    /// reported within the hour; its written report is due two working days after it, and what licensing says about
    /// a safety plan isn't recorded yet. The numbers are made up.
    /// </summary>
    public static readonly IReadOnlyList<CalgaryIncident> Incidents =
    [
        new(1, ReportableIncidentKind.Injury, 72, new(10, 35),
            "Rowan Fletcher slipped on the step by the yard door and cut his chin. It needed four stitches at the urgent care clinic.",
            "First aid from Joy Adeyemi; his mother was called and took him to the clinic. The step was blocked off.",
            [
                new(ReportableIncidentStepKind.ParentsTold, 10),
                new(ReportableIncidentStepKind.Reported, 35, Reference: "DEMO-INC-2041"),
                new(ReportableIncidentStepKind.SafetyPlanAskedFor, 180, Note: "The officer visited the next day."),
                new(ReportableIncidentStepKind.WrittenReport, 0, new(9, 40), "DEMO-INC-2041"),
                new(ReportableIncidentStepKind.SafetyPlanApproved, 0, new(15, 10), Note: "A non-slip strip on the step, and one educator at the door."),
            ]),
        new(2, ReportableIncidentKind.Intruder, 0, new(16, 5),
            "Someone we don't know came in behind a parent and walked as far as the coat hooks. They left when Priya Nair asked who they were there for.",
            "The front door was locked, everyone was counted, and parents at pickup were told. Nobody was hurt.",
            [
                new(ReportableIncidentStepKind.ParentsTold, 25),
                new(ReportableIncidentStepKind.Reported, 40, Reference: "DEMO-INC-2077"),
            ]),
    ];

    /// <summary>
    /// A fire drill in each of the six months before this one, on the first open day from the 10th, and none
    /// yet this month: Alberta's are monthly.
    /// </summary>
    public static Guid DrillId(DateOnly held) => DayId(5, held, 0, 0);

    public const int DrillMonths = 6;
}
