using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Auditing;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Email;
using Alaga.Web.Localization;
using Alaga.Web.Setup;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 7: a centre's calendar. What a day has to say, what it does to the children's
/// times, how it reads, the holidays a director can add at once, and what each family hears of a change.
/// </summary>
public class CentreCalendarTests
{
    // A Monday.
    private static readonly DateOnly Today = new(2027, 1, 4);
    private static readonly DateOnly Friday = new(2027, 1, 15);
    private static readonly TimeOnly Seven = new(7, 0);
    private static readonly TimeOnly Six = new(18, 0);
    private static readonly CalendarRoom Foxes = new(Guid.NewGuid(), "Foxes");
    private static readonly CalendarRoom Owls = new(Guid.NewGuid(), "Owls");
    private static readonly CalendarRoom[] Rooms = [Foxes, Owls];

    private static CalendarEntry Entry(CalendarKind kind, string title, DateOnly? first = null, DateOnly? last = null, TimeOnly? starts = null, TimeOnly? ends = null,
        string? note = null, CalendarRoom[]? rooms = null, bool isUnplanned = false) =>
        new(Guid.NewGuid(), kind, first ?? Friday, last ?? first ?? Friday, title, starts, ends, note, rooms?.Select(r => r.Id).ToList(), isUnplanned);

    private static readonly CalendarEntry Training = Entry(CalendarKind.Closed, "Staff training");

    // What a director types in.

    private static string? Check(CalendarInput input) => CalendarRules.Check(CalendarRules.Tidy(input), Today, Seven, Six);

    [Fact]
    public void ADay_SaysWhenAndWhy()
    {
        var training = new CalendarInput(CalendarKind.Closed, Friday, null, " Staff training ");
        Assert.Null(Check(training));
        Assert.Equal("Choose the day.", Check(training with { FirstDay = null }));
        Assert.Equal("Say why, such as the name of the holiday.", Check(training with { Title = "  " }));
        Assert.Equal("Say what the event is.", Check(training with { Kind = CalendarKind.Event, Title = null }));
        Assert.Equal("The last day can't be before the first.", Check(training with { LastDay = Friday.AddDays(-1) }));
        Assert.Null(Check(training with { LastDay = Friday.AddDays(CalendarRules.MaxDays - 1) }));
        Assert.Equal("That can be 100 days at most. For a longer one, add the rest separately.", Check(training with { LastDay = Friday.AddDays(CalendarRules.MaxDays) }));
        Assert.Equal("Say it in 100 characters at most. The rest can go under Good to know.", Check(training with { Title = new string('x', CalendarRules.MaxTitleLength + 1) }));
        Assert.Equal("The note can be at most 500 characters.", Check(training with { Note = new string('x', CalendarRules.MaxNoteLength + 1) }));
        // A storm last month still counts for the claim, and next year's holidays can be planned.
        Assert.Null(Check(training with { FirstDay = Today.AddDays(-CalendarRules.MaxDaysBack) }));
        Assert.Equal("That day is more than a year ago.", Check(training with { FirstDay = Today.AddDays(-CalendarRules.MaxDaysBack - 1) }));
        Assert.Null(Check(training with { FirstDay = new(2029, 1, 4) }));
        Assert.Equal("Choose a day within two years from now.", Check(training with { FirstDay = new(2029, 1, 5) }));
    }

    [Fact]
    public void AnEarlyClosing_IsWithinTheHoursTheCentreIsOpen()
    {
        var early = new CalendarInput(CalendarKind.ClosesEarly, Friday, null, "Christmas Eve", EndsAt: new(13, 30));
        Assert.Null(Check(early));
        Assert.Equal("Enter when the centre closes that day.", Check(early with { EndsAt = null }));
        Assert.Equal("The centre is open from 7:00 AM to 6:00 PM: enter a time in between.", Check(early with { EndsAt = Six }));
        Assert.Equal("The centre is open from 7:00 AM to 6:00 PM: enter a time in between.", Check(early with { EndsAt = Seven }));
        // A centre that never closes, or whose hours aren't set, can close at any time.
        Assert.Null(CalendarRules.Check(CalendarRules.Tidy(early with { EndsAt = new(22, 0) }), Today));
    }

    [Fact]
    public void AnEvent_CanHaveTimes()
    {
        var potluck = new CalendarInput(CalendarKind.Event, Friday, null, "Potluck", new(17, 0), new(18, 30));
        Assert.Null(Check(potluck));
        Assert.Null(Check(potluck with { StartsAt = null, EndsAt = null }));
        Assert.Null(Check(potluck with { EndsAt = null }));
        Assert.Equal("Enter when the event starts as well.", Check(potluck with { StartsAt = null }));
        Assert.Equal("The event has to end after it starts.", Check(potluck with { EndsAt = new(17, 0) }));
    }

    [Fact]
    public void WhatAKindDoesntHave_IsLeftOut()
    {
        // The form keeps what was typed when the kind changes.
        var typed = new CalendarInput(CalendarKind.Event, Friday, null, " Potluck ", new(17, 0), new(18, 30), "  ", IsUnplanned: true);
        Assert.Equal(new(CalendarKind.Event, Friday, Friday, "Potluck", new(17, 0), new(18, 30)), CalendarRules.Tidy(typed));
        Assert.Equal(new(CalendarKind.ClosesEarly, Friday, Friday, "Potluck", null, new(18, 30), IsUnplanned: true), CalendarRules.Tidy(typed with { Kind = CalendarKind.ClosesEarly }));
        Assert.Equal(new(CalendarKind.Closed, Friday, Friday, "Potluck", IsUnplanned: true), CalendarRules.Tidy(typed with { Kind = CalendarKind.Closed }));
        Assert.Equal(new(CalendarKind.NoSchool, Friday, Friday, "Potluck", Note: "Bring lunch"), CalendarRules.Tidy(typed with { Kind = CalendarKind.NoSchool, Note = " Bring lunch " }));
    }

    // What a day does.

    [Fact]
    public void AClosing_IsForTheWholeCentre_OrForItsRooms()
    {
        var foxesOnly = Entry(CalendarKind.Closed, "New floor", Friday, Friday.AddDays(3), rooms: [Foxes]);
        var calendar = new CentreCalendar([foxesOnly, Entry(CalendarKind.Event, "Potluck"), Entry(CalendarKind.Closed, "Family Day", new(2027, 2, 15))]);

        Assert.Equal("New floor", calendar.Closing(Friday, Foxes.Id)?.Title);
        Assert.True(calendar.IsClosed(Friday.AddDays(3), Foxes.Id));
        Assert.False(calendar.IsClosed(Friday.AddDays(4), Foxes.Id));
        Assert.False(calendar.IsClosed(Friday, Owls.Id));
        // Without a room it is the whole centre that is asked about, and a child without a room is in none that is closed.
        Assert.False(calendar.IsClosed(Friday));
        Assert.True(calendar.IsClosed(new(2027, 2, 15)));
        Assert.True(calendar.IsClosed(new(2027, 2, 15), Owls.Id));
        // On one day a closing comes first.
        Assert.Equal(["New floor", "Potluck"], calendar.On(Friday, Foxes.Id).Select(e => e.Title));
        Assert.Equal(["Potluck"], calendar.On(Friday).Select(e => e.Title));
        Assert.Empty(CentreCalendar.Empty.On(Friday));
    }

    [Fact]
    public void ChildrensTimes_FollowTheCalendar()
    {
        DayVisit[] wholeDay = [new(new(8, 0), new(16, 30))];
        DayVisit[] aroundSchool = [new(Seven, new(8, 30)), new(new(15, 0), new(17, 30))];
        IReadOnlyList<DayVisit> With(DayVisit[] usual, params CalendarEntry[] entries) => new CentreCalendar(entries).Visits(Friday, Foxes.Id, usual);

        Assert.Equal(wholeDay, With(wholeDay));
        Assert.Empty(With(wholeDay, Training));
        Assert.Equal(wholeDay, With(wholeDay, Entry(CalendarKind.Closed, "New floor", rooms: [Owls])));
        Assert.Equal(wholeDay, With(wholeDay, Entry(CalendarKind.Event, "Potluck", starts: new(17, 0))));

        var early = Entry(CalendarKind.ClosesEarly, "Christmas Eve", ends: new(13, 0));
        Assert.Equal([new(new(8, 0), new(13, 0))], With(wholeDay, early));
        // The visit after school is off, and the one before it isn't.
        Assert.Equal([new(Seven, new(8, 30))], With(aroundSchool, early));
        Assert.Equal([new(Seven, new(8, 30)), new(new(15, 0), new(16, 0))], With(aroundSchool, Entry(CalendarKind.ClosesEarly, "Storm", ends: new(16, 0))));

        var noSchool = Entry(CalendarKind.NoSchool, "Professional development day");
        Assert.Equal([new(Seven, new(17, 30))], With(aroundSchool, noSchool));
        Assert.Equal([new(Seven, new(13, 0))], With(aroundSchool, noSchool, early));
        Assert.Equal(wholeDay, With(wholeDay, noSchool));
        Assert.Empty(With([], noSchool));
    }

    // How it reads.

    [Fact]
    public void ADay_ReadsTheSameEverywhere()
    {
        var early = Entry(CalendarKind.ClosesEarly, "Christmas Eve", new(2026, 12, 24), ends: new(13, 30));
        var closed = Entry(CalendarKind.Closed, "Winter break", new(2026, 12, 28), new(2027, 1, 1));
        var noSchool = Entry(CalendarKind.NoSchool, "Professional development day");
        var potluck = Entry(CalendarKind.Event, "Potluck", starts: new(17, 0), ends: new(18, 30));
        var december = new DateOnly(2026, 12, 1);

        Assert.Equal("Thursday, December 24", CalendarWords.When(early, december));
        Assert.Equal("Monday, December 28 to Friday, January 1, 2027", CalendarWords.When(closed, december));
        Assert.Equal(
            ["Closes at 1:30 PM: Christmas Eve", "Closed: Winter break", "No school: Professional development day", "Potluck, 5:00 PM to 6:30 PM", "Potluck, 5:00 PM", "Potluck"],
            new[] { early, closed, noSchool, potluck, potluck with { EndsAt = null }, potluck with { StartsAt = null, EndsAt = null } }.Select(CalendarWords.What));
        Assert.Equal(
            ["Closes at 1:30 PM today: Christmas Eve", "Closed today: Winter break", "No school today: Professional development day", "Today: Potluck, 5:00 PM to 6:30 PM"],
            new[] { early, closed, noSchool, potluck }.Select(CalendarWords.Today));
        Assert.Equal(
            [
                "Closes at 1:30 PM on Thursday, December 24: Christmas Eve",
                "Closed from Monday, December 28 to Friday, January 1, 2027: Winter break",
                "No school on Friday, January 15, 2027: Professional development day",
                "Friday, January 15, 2027: Potluck, 5:00 PM to 6:30 PM",
            ],
            new[] { early, closed, noSchool, potluck }.Select(e => CalendarWords.Line(e, december)));
        Assert.Equal("Closed on Friday, January 15: Staff training", CalendarWords.Line(Training, Today));
        Assert.Equal("Closed on Friday, January 15: Staff training (Only for: Foxes, Owls)", CalendarWords.WithRooms(
            CalendarWords.Line(Training, Today), Training with { RoomIds = [Owls.Id, Foxes.Id] }, Rooms.Select(r => (r.Id, r.Name))));
        Assert.Equal(["Closed", "Closes early", "No school", "Event"], Enum.GetValues<CalendarKind>().Select(CalendarWords.Kind));
    }

    [Fact]
    public void InFrench_ItReadsInFrench_AndSoDoesAHoliday() => Languages.In("fr", () =>
    {
        var boxingDay = Entry(CalendarKind.Closed, "Boxing Day (observed)", new(2026, 12, 28));
        Assert.Equal("Fermé le lundi 28 décembre 2026 : Lendemain de Noël (observé)", CalendarWords.Line(boxingDay, Today));
        Assert.Equal("Ferme à 13 h 30 le vendredi 15 janvier : Tempête", CalendarWords.Line(Entry(CalendarKind.ClosesEarly, "Tempête", ends: new(13, 30)), Today));
        Assert.Equal("du vendredi 15 janvier au lundi 18 janvier", CalendarWords.When(Training with { LastDay = Friday.AddDays(3) }, Today));
        Assert.Equal("Repas, de 17 h 00 à 18 h 30", CalendarWords.What(Entry(CalendarKind.Event, "Repas", starts: new(17, 0), ends: new(18, 30))));
        Assert.Equal("Aujourd'hui : Repas, 17 h 00", CalendarWords.Today(Entry(CalendarKind.Event, "Repas", starts: new(17, 0))));
        return 0;
    });

    // The holidays.

    [Fact]
    public void Ontario_HasNinePublicHolidays_AndTheOnesACentreMayChoose()
    {
        Assert.Equal(
            [
                ("2026-01-01", "New Year's Day", true), ("2026-02-16", "Family Day", true), ("2026-04-03", "Good Friday", true), ("2026-04-06", "Easter Monday", false),
                ("2026-05-18", "Victoria Day", true), ("2026-07-01", "Canada Day", true), ("2026-08-03", "Civic Holiday", false), ("2026-09-07", "Labour Day", true),
                ("2026-09-30", "National Day for Truth and Reconciliation", false), ("2026-10-12", "Thanksgiving Day", true), ("2026-11-11", "Remembrance Day", false),
                ("2026-12-25", "Christmas Day", true), ("2026-12-28", "Boxing Day (observed)", true),
            ], List(Provinces.Ontario, 2026));
        Assert.Equal(9, HolidayList.Of(Provinces.Ontario, 2026).Count(h => h.IsPublic));
    }

    [Fact]
    public void Alberta_HasNineGeneralHolidays_AndRemembranceDayIsOne()
    {
        var alberta = List(Provinces.Alberta, 2026);
        Assert.Equal(
            ["New Year's Day", "Family Day", "Good Friday", "Victoria Day", "Canada Day", "Labour Day", "Thanksgiving Day", "Remembrance Day", "Christmas Day"],
            alberta.Where(h => h.IsPublic).Select(h => h.Name));
        Assert.Equal(["Easter Monday", "Heritage Day", "National Day for Truth and Reconciliation", "Boxing Day (observed)"], alberta.Where(h => !h.IsPublic).Select(h => h.Name));
        // Alaga doesn't know another province's.
        Assert.Empty(HolidayList.Of("BC", 2026));
    }

    private static List<(string Day, string Name, bool IsPublic)> List(string province, int year) =>
        [.. HolidayList.Of(province, year).Select(h => (h.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), h.Name, h.IsPublic))];

    [Fact]
    public void AHolidayOnAWeekend_IsOnTheNextWeekdayThatIsntOneItself()
    {
        static IEnumerable<string> December(string province, int year) => List(province, year).Where(h => h.Day.Contains("-12-", StringComparison.Ordinal)).Select(h => $"{h.Day} {h.Name}");

        // Christmas on a Saturday, and Boxing Day on the Sunday after it.
        Assert.Equal(["2027-12-27 Christmas Day (observed)", "2027-12-28 Boxing Day (observed)"], December(Provinces.Ontario, 2027));
        // Christmas on a Sunday: Boxing Day keeps the Monday where it is a public holiday, and gives way where it isn't.
        Assert.Equal(["2033-12-26 Boxing Day", "2033-12-27 Christmas Day (observed)"], December(Provinces.Ontario, 2033));
        Assert.Equal(["2033-12-26 Christmas Day (observed)", "2033-12-27 Boxing Day (observed)"], December(Provinces.Alberta, 2033));
        // January 1, 2028 is a Saturday.
        Assert.Equal(("2028-01-03", "New Year's Day (observed)", true), List(Provinces.Alberta, 2028)[0]);
        Assert.All(Enumerable.Range(2026, 10), year => Assert.All(new[] { Provinces.Ontario, Provinces.Alberta }, province =>
        {
            var days = HolidayList.Of(province, year).Select(h => h.Day).ToList();
            Assert.Equal(13, days.Count);
            Assert.Equal(days.Count, days.Distinct().Count());
            Assert.All(days, day => Assert.False(day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday));
        }));
    }

    [Fact]
    public void TheListAhead_IsAYearFromToday()
    {
        var ahead = HolidayList.Ahead(Provinces.Alberta, new(2026, 12, 23));
        Assert.Equal((new DateOnly(2026, 12, 25), new DateOnly(2027, 11, 11)), (ahead[0].Day, ahead[^1].Day));
        Assert.Equal(13, ahead.Count);
        Assert.Equal(new DateOnly(2027, 12, 25).AddDays(2), HolidayList.Ahead(Provinces.Alberta, new(2026, 12, 28))[^1].Day);
    }

    // What families hear.

    private static Child ChildIn(CalendarRoom? room, DateOnly? starts = null) =>
        new() { Id = Guid.NewGuid(), FirstName = "Maya", LastName = "Santos", RoomId = room?.Id, StartDate = starts };

    private static string? Hears(CalendarEntry? now, CalendarEntry? told, CalendarRoom room) =>
        new CalendarNews(now, told, Today).For(ChildIn(room)) is { } note
            ? string.Join(" / ", new[] { CalendarEmails.Line(note, Rooms, Today), CalendarEmails.BeforeLine(note, Rooms, Today) }.OfType<string>())
            : null;

    [Fact]
    public void AFamily_HearsOfADay_WhenItIsNew_WhenItChanges_AndWhenItIsOff()
    {
        Assert.Equal("Closed on Friday, January 15: Staff training", Hears(Training, null, Foxes));
        Assert.Null(Hears(Training, Training, Foxes));
        Assert.Equal(
            "Changed: Closed on Friday, January 22: Staff training / Before: Closed on Friday, January 15: Staff training",
            Hears(Training with { FirstDay = Friday.AddDays(7), LastDay = Friday.AddDays(7) }, Training, Foxes));
        Assert.Equal("Changed: Closed on Friday, January 15: Staff training", Hears(Training with { Note = "Bring nothing" }, Training, Foxes));
        Assert.Equal("No longer planned: Closed on Friday, January 15: Staff training", Hears(null, Training, Foxes));
        // Nobody hears of what they never knew, or that something is off that is over by now.
        Assert.Null(Hears(null, null, Foxes));
        Assert.Null(Hears(null, Training with { FirstDay = Today.AddDays(-3), LastDay = Today.AddDays(-1) }, Foxes));
        // One that began before today and lasts longer than they were told.
        Assert.Equal(
            "Changed: Closed from Saturday, January 2 to Wednesday, January 6: No heating / Before: Closed from Saturday, January 2 to Sunday, January 3: No heating",
            Hears(Entry(CalendarKind.Closed, "No heating", new(2027, 1, 2), new(2027, 1, 6)), Entry(CalendarKind.Closed, "No heating", new(2027, 1, 2), new(2027, 1, 3)), Foxes));
        // That nobody saw it coming is for the office.
        Assert.Null(Hears(Training with { IsUnplanned = true }, Training, Foxes));
    }

    [Fact]
    public void WhoWasTold_HearsThatItIsAboutOtherRoomsNow()
    {
        var foxesOnly = Training with { RoomIds = [Foxes.Id] };
        var owlsOnly = Training with { RoomIds = [Owls.Id] };

        // Only the Foxes any more: their families know, and the others would keep their children at home for nothing.
        Assert.Null(Hears(foxesOnly, Training, Foxes));
        Assert.Equal("Changed: Closed on Friday, January 15: Staff training (Only for: Foxes)", Hears(foxesOnly, Training, Owls));
        // The whole centre now: the Foxes know, and for the others it is new.
        Assert.Null(Hears(Training, foxesOnly, Foxes));
        Assert.Equal("Closed on Friday, January 15: Staff training", Hears(Training, foxesOnly, Owls));
        // The other room instead.
        Assert.Equal("Changed: Closed on Friday, January 15: Staff training (Only for: Owls)", Hears(owlsOnly, foxesOnly, Foxes));
        Assert.Equal("Closed on Friday, January 15: Staff training (Only for: Owls)", Hears(owlsOnly, foxesOnly, Owls));
        // Off, for the only ones who knew.
        Assert.Equal("No longer planned: Closed on Friday, January 15: Staff training (Only for: Foxes)", Hears(null, foxesOnly, Foxes));
        Assert.Null(Hears(null, foxesOnly, Owls));
        // A child without a room is in the whole centre, and one who starts later hears nothing.
        Assert.NotNull(new CalendarNews(Training, null, Today).For(ChildIn(null)));
        Assert.Null(new CalendarNews(foxesOnly, null, Today).For(ChildIn(null)));
        Assert.NotNull(new CalendarNews(Training, null, Today).For(ChildIn(Foxes, Friday)));
        Assert.Null(new CalendarNews(Training, null, Today).For(ChildIn(Foxes, Friday.AddDays(1))));
    }

    [Fact]
    public void TheEmail_HasEverythingNew_InOne()
    {
        var picture = Entry(CalendarKind.Event, "Picture day", new(2027, 1, 20), starts: new(9, 0), note: "One of each child.", rooms: [Foxes]);
        var one = CalendarEmails.Email("ana@example.com", "Bow River", Rooms, [new(CalendarChange.Added, Training)], Today, null, "https://alaga.example/app/family/calendar");
        Assert.Equal(
            ("ana@example.com", "Bow River: Closed on Friday, January 15: Staff training", "https://alaga.example/app/family/calendar"), (one.To, one.Subject, one.Link));
        Assert.Equal(
            """
            This is new in the calendar of Bow River:

            Closed on Friday, January 15: Staff training

            See all closed days and events in Alaga:
            """.ReplaceLineEndings("\n"), one.Body);

        var several = CalendarEmails.Email(
            "ana@example.com", "Bow River", Rooms,
            [
                new(CalendarChange.Changed, Training, Training with { FirstDay = Friday.AddDays(-7), LastDay = Friday.AddDays(-7) }), new(CalendarChange.Added, picture),
                new(CalendarChange.Removed, picture with { Title = "Potluck", RoomIds = null }),
            ], Today, "Call us with any question.", null);
        Assert.Equal("Closed days and events at Bow River", several.Subject);
        Assert.Equal(
            """
            This is new in the calendar of Bow River:

            Changed: Closed on Friday, January 15: Staff training
            Before: Closed on Friday, January 8: Staff training

            Wednesday, January 20: Picture day, 9:00 AM (Only for: Foxes)
            One of each child.

            No longer planned: Wednesday, January 20: Potluck, 9:00 AM

            Call us with any question.

            All closed days and events are in Alaga, under My children.
            """.ReplaceLineEndings("\n"), several.Body);
    }

    [Fact]
    public void WhatFamiliesWereTold_IsKept_UntilTheyHearThatItIsOff()
    {
        var day = new CalendarDay
        {
            Id = Guid.NewGuid(), Kind = CalendarKind.Closed, FirstDay = Friday, LastDay = Friday, Title = "Formation à l'été", Note = "Bring « lunch »", CreatedByName = "Olive",
        };
        day.Rooms.Add(new CalendarDayRoom { Id = Guid.NewGuid(), RoomId = Foxes.Id });
        Assert.Null(day.ToldEntry());

        day.Tell(DateTimeOffset.UnixEpoch);
        Assert.Equal(DateTimeOffset.UnixEpoch, day.ToldAtUtc);
        var told = day.ToldEntry()!;
        Assert.True(told.ReadsLike(day.ToEntry()) && told.IsAboutTheSameRooms(day.ToEntry()));
        Assert.Contains("\"Closed\"", day.ToldAs, StringComparison.Ordinal);

        (day.Kind, day.EndsAt) = (CalendarKind.ClosesEarly, new(13, 0));
        Assert.Equal(CalendarKind.Closed, day.ToldEntry()!.Kind);
        Assert.False(day.ToldEntry()!.ReadsLike(day.ToEntry()));

        (day.RemovedAtUtc, day.RemovedByName) = (DateTimeOffset.UnixEpoch.AddDays(1), "Olive");
        day.Tell(DateTimeOffset.UnixEpoch.AddDays(2));
        Assert.Null(day.ToldEntry());
    }

    // On the tablet.

    [Fact]
    public void ATablet_ShowsTodaysLines_AndTheNextClosings_OfItsRoom()
    {
        ClassroomDay Day(params CalendarEntry[] entries) => new(
            Guid.NewGuid(), "Bow River", Today, "America/Edmonton", new ProgramDay(Seven, Six),
            [.. Rooms.Select(r => new ClassroomRoom(r.Id, r.Name, AgeGroup.DayCare19MonthsTo2Years, 12, null))], [], [], GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021),
            null, [], Calendar: entries);
        var day = Day(
            Training, Entry(CalendarKind.ClosesEarly, "Storm", Today, ends: new(14, 0)), Entry(CalendarKind.Event, "Potluck", Today, starts: new(17, 0), rooms: [Owls]),
            Entry(CalendarKind.Event, "Picture day"), Entry(CalendarKind.NoSchool, "Professional development day", Today.AddDays(1), rooms: [Owls]));

        Assert.Equal(["Closes at 2:00 PM today: Storm"], day.CalendarLines(Foxes.Id));
        Assert.Equal(["Closes at 2:00 PM today: Storm", "Today: Potluck, 5:00 PM"], day.CalendarLines(Owls.Id));
        Assert.Equal(["Closes at 2:00 PM today: Storm", "Today: Potluck, 5:00 PM (Only for: Owls)"], day.CalendarLines());
        Assert.Equal(["Closed on Friday, January 15: Staff training"], day.ComingClosings(Foxes.Id));
        Assert.Equal(["No school on Tuesday, January 5: Professional development day", "Closed on Friday, January 15: Staff training"], day.ComingClosings(Owls.Id));
        // A copy the tablet made before calendars.
        Assert.Empty((Day() with { Calendar = null }).CalendarLines());
        Assert.Empty((Day() with { Calendar = null }).ComingClosings(Foxes.Id));
    }

    // Beside the calendar.

    [Fact]
    public void WhatAProvinceAsks_IsSaidOnThePage()
    {
        Assert.Contains("parent handbook", ProvinceTexts.ClosedDays(Provinces.Ontario), StringComparison.Ordinal);
        Assert.Contains("no planned closure", ProvinceTexts.ClosedDays(Provinces.Alberta), StringComparison.Ordinal);
        Assert.Contains("serious occurrence", ProvinceTexts.UnplannedClosing(Provinces.Ontario), StringComparison.Ordinal);
        Assert.Contains("reportable incident", ProvinceTexts.UnplannedClosing(Provinces.Alberta), StringComparison.Ordinal);
        Assert.Null(ProvinceTexts.ClosedDays("BC"));
        Assert.Null(ProvinceTexts.UnplannedClosing("BC"));
    }

    [Fact]
    public void AParentSees_TheNextFewDaysWithinAMonth_BesideTheirChildren()
    {
        static FamilyCalendarLine Line(int daysAhead, string what) => new(Today.AddDays(daysAhead), Today.AddDays(daysAhead), "", what);
        FamilyCalendar[] calendars =
        [
            new(Guid.NewGuid(), "Bow River", Today, [Line(-1, "a"), Line(10, "d"), Line(31, "e"), Line(32, "too far")]),
            new(Guid.NewGuid(), "Elbow", Today, [Line(0, "b"), Line(3, "c"), Line(40, "too far")]),
        ];
        Assert.Equal(["a", "b", "c", "d"], CalendarService.Soon(calendars).Select(l => l.What));
        Assert.Equal(["d", "e"], CalendarService.Soon([calendars[0] with { Lines = [Line(10, "d"), Line(31, "e"), Line(32, "too far")] }]).Select(l => l.What));
        Assert.Empty(CalendarService.Soon([]));
    }

    [Fact]
    public void InTheAuditLog_ADay_SaysWhatItIs_AndWhatChanged()
    {
        const string line = "Closed on Friday, January 15, 2027: Staff training";
        var added = AuditWords.Describe("CalendarDay", AuditAction.Added,
            """{"Kind":{"new":"ClosesEarly"},"FirstDay":{"new":"2026-12-24"},"LastDay":{"new":"2026-12-24"},"EndsAt":{"new":"13:30:00"},"Title":{"new":"Storm"},"Note":{"new":"Roads are closed"},"IsUnplanned":{"new":true},"CentreId":{"new":"1"}}""", line);
        Assert.Equal("Put in the calendar: Closes at 1:30 PM on Thursday, December 24, 2026: Storm", added.Summary);
        Assert.Equal(["Good to know: Roads are closed", "Nobody saw it coming."], added.Details);

        var moved = AuditWords.Describe("CalendarDay", AuditAction.Modified,
            """{"FirstDay":{"old":"2027-01-08","new":"2027-01-15"},"LastDay":{"old":"2027-01-08","new":"2027-01-15"},"Kind":{"old":"Event","new":"Closed"},"StartsAt":{"old":"09:00:00","new":null},"Title":{"old":"Boxing Day","new":"Staff training"},"IsUnplanned":{"old":true,"new":false},"ChangedAtUtc":{"old":null,"new":"2027-01-04T15:00:00+00:00"},"ChangedByName":{"old":null,"new":"Olive"}}""", line);
        Assert.Equal("Changed in the calendar: " + line, moved.Summary);
        Assert.Equal(
            ["Kind: Event → Closed", "Day: Friday, January 8, 2027 → Friday, January 15, 2027", "Starts at: 9:00 AM → none", "Name: Boxing Day → Staff training", "It was planned."], moved.Details);
        var longer = AuditWords.Describe("CalendarDay", AuditAction.Modified,
            """{"LastDay":{"old":"2027-01-15","new":"2027-01-18"},"ChangedAtUtc":{"old":null,"new":"2027-01-04T15:00:00+00:00"}}""", line);
        Assert.Equal(["Last day: Friday, January 15, 2027 → Monday, January 18, 2027"], longer.Details);

        var told = AuditWords.Describe("CalendarDay", AuditAction.Modified, """{"ToldAtUtc":{"old":null,"new":"2027-01-04T15:00:00+00:00"},"ToldAs":{"old":null,"new":"{}"}}""", line);
        Assert.Equal(("Families know what the calendar says: " + line, 0), (told.Summary, told.Details.Count));
        var off = AuditWords.Describe("CalendarDay", AuditAction.Modified,
            """{"RemovedAtUtc":{"old":null,"new":"2027-01-04T15:00:00+00:00"},"RemovedByName":{"old":null,"new":"Olive"}}""", line);
        Assert.Equal(("Taken out of the calendar: " + line, "By: Olive"), (off.Summary, Assert.Single(off.Details)));

        var room = AuditWords.Describe("CalendarDayRoom", AuditAction.Added, """{"CalendarDayId":{"new":"1"},"RoomId":{"new":"2"}}""", "Foxes|" + line);
        Assert.Equal(("Room added to a day in the calendar: Foxes", "Day: " + line), (room.Summary, Assert.Single(room.Details)));
        Assert.Equal("Room taken off a day in the calendar: Foxes", AuditWords.Describe("CalendarDayRoom", AuditAction.Deleted, """{"RoomId":{"old":"2"}}""", "Foxes|" + line).Summary);
    }
}
