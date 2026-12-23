using Alaga.Ratios;
using Alaga.Web.Family;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// A child's day as their family sees it while it happens (decision 2026-12-22): where the child
/// is, a line for each thing logged, the newest first, and a version that tells an open page
/// whether what it shows is still so.
/// </summary>
public class FamilyTodayTests
{
    // A Tuesday in Calgary, which is UTC-6 all year.
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");
    private static readonly Guid Centre = Guid.NewGuid();
    private static readonly Guid Maya = Guid.NewGuid();

    private static DateTimeOffset At(int hour, int minute = 0) => new(2027, 1, 12, hour + 6, minute, 0, TimeSpan.Zero);

    private static AttendanceRecord Attended(AttendanceKind kind, DateTimeOffset at) => new(Guid.NewGuid(), kind, at, at, Maya);

    private static ReportEntryRecord Note(string text, DateTimeOffset at, Guid? replaces = null) =>
        new(Guid.NewGuid(), Maya, ReportEntryKind.Note, at, at, replaces, Text: text);

    private static ReportEntryRecord Nap(DateTimeOffset asleep, DateTimeOffset? woke, DateTimeOffset at, Guid? replaces = null) =>
        new(Guid.NewGuid(), Maya, ReportEntryKind.Nap, at, at, replaces, StartedAtUtc: asleep, EndedAtUtc: woke);

    private static FamilyPhoto Photo(DateTimeOffset at, string? caption, string url = "app/photos/one") =>
        new(Guid.NewGuid(), TimeZoneInfo.ConvertTime(at, Calgary), caption, url);

    private static FamilyToday Day(
        IEnumerable<AttendanceRecord>? attendance = null, IEnumerable<ReportEntryRecord>? entries = null,
        IEnumerable<FamilyDose>? doses = null, IEnumerable<FamilyPhoto>? photos = null, DateOnly? date = null, Guid? centre = null,
        IEnumerable<AttendanceNoticeRecord>? notices = null, IEnumerable<CalendarEntry>? calendar = null) =>
        FamilyToday.Of(Maya, centre ?? Centre, date ?? Today, Calgary, attendance ?? [], entries ?? [], doses ?? [], photos ?? [], notices, calendar);

    private static AttendanceNoticeRecord Said(AttendanceNoticeKind kind, DateTimeOffset at, TimeOnly? about = null) => new(Guid.NewGuid(), Maya, kind, Today, Today, about)
    {
        ToldBy = "Ana Santos", Heard = HeardBy.FamilyPage, RecordedAtUtc = at, RecordedBy = "Ana Santos",
    };

    private static string[] Lines(FamilyToday day) => day.Moments.Select(m => m.Text(Calgary)).ToArray();

    [Fact]
    public void TheDay_IsOneLineForEachThing_TheNewestFirst()
    {
        var day = Day(
            [Attended(AttendanceKind.ChildCheckedIn, At(8, 5)), Attended(AttendanceKind.ChildCheckedOut, At(16, 45))],
            [
                Nap(At(12, 35), At(13, 50), At(13, 50)),
                new(Guid.NewGuid(), Maya, ReportEntryKind.Meal, At(11, 40), At(11, 40), Meal: MealKind.Lunch, Eaten: AmountEaten.Most, Text: "pasta"),
                Note("Sang along at circle time.", At(9, 30)),
            ],
            [new FamilyDose(Guid.NewGuid(), At(12, 5), "Amoxicillin", "5 mL")],
            [Photo(At(10, 20), "Painting"), Photo(At(15, 10), null)]);

        Assert.Equal(
            [
                "Checked out.", "Photo", "Napped 12:35 PM to 1:50 PM (1 h 15 min).", "Medication given: Amoxicillin, 5 mL.",
                "Lunch: pasta. Ate most.", "Painting", "Sang along at circle time.", "Checked in.",
            ],
            Lines(day));
        Assert.Equal("Left the centre at 4:45 PM", day.StatusText);
        Assert.Equal(day.Moments.Count, day.Moments.Select(m => m.Key).Distinct().Count());
    }

    [Fact]
    public void LinesWithTheSameTime_StartWithTheCheckInAndEndWithTheCheckOut()
    {
        // A group's afternoon typed in at once, on the minute the children leave.
        var day = Day(
            [Attended(AttendanceKind.ChildCheckedOut, At(17)), Attended(AttendanceKind.ChildCheckedIn, At(17))],
            [Note("First.", At(17)), Note("Second.", At(17))],
            photos: [Photo(At(17), "Waving")]);

        // Two entries with the same time keep the order of the day's report.
        var report = DailyReport.ForFamily(day.Moments.Select(m => m.Entry).OfType<ReportEntryRecord>()).Select(e => e.Text!).ToList();
        Assert.Equal(["Checked out.", "Waving", report[1], report[0], "Checked in."], Lines(day));
    }

    [Fact]
    public void WhereTheChildIs_FollowsWhatWasRecordedLast()
    {
        Assert.Equal((FamilyTodayStatus.NotIn, "Not checked in today"), State(Day()));

        var cameAt8 = Attended(AttendanceKind.ChildCheckedIn, At(8, 5));
        Assert.Equal((FamilyTodayStatus.AtTheCentre, "At the centre since 8:05 AM"), State(Day([cameAt8])));

        // Moving to another room, or a second tablet checking the child in too, isn't news to the family.
        var stillHere = Day([cameAt8, Attended(AttendanceKind.ChildCheckedIn, At(8, 6)), Attended(AttendanceKind.ChildMoved, At(15, 30))]);
        Assert.Equal((FamilyTodayStatus.AtTheCentre, "At the centre since 8:05 AM"), State(stillHere));
        Assert.Equal(["Checked in."], Lines(stillHere));

        // To the dentist and back.
        var back = Day([cameAt8, Attended(AttendanceKind.ChildCheckedOut, At(10)), Attended(AttendanceKind.ChildCheckedIn, At(11, 30))]);
        Assert.Equal((FamilyTodayStatus.AtTheCentre, "At the centre since 11:30 AM"), State(back));
        Assert.Equal(["Checked in.", "Checked out.", "Checked in."], Lines(back));

        // Left for school, or on their own, as a parent allowed (Alberta plan, task 18).
        var school = Attended(AttendanceKind.ChildCheckedOut, At(8, 21)) with { LeftFor = LeavingFor.School };
        Assert.Equal((FamilyTodayStatus.Left, "Left for school at 8:21 AM"), State(Day([cameAt8, school])));
        var home = Attended(AttendanceKind.ChildCheckedOut, At(17, 32)) with { LeftFor = LeavingFor.Home };
        var both = Day([cameAt8, school, Attended(AttendanceKind.ChildCheckedIn, At(15, 20)), home]);
        Assert.Equal((FamilyTodayStatus.Left, "Left on their own at 5:32 PM"), State(both));
        Assert.Equal(["Left on their own.", "Checked in.", "Left for school.", "Checked in."], Lines(both));
        Assert.Equal((FamilyTodayStatus.AtTheCentre, "At the centre since 3:20 PM"), State(Day([cameAt8, school, Attended(AttendanceKind.ChildCheckedIn, At(15, 20))])));

        var absent = Attended(AttendanceKind.ChildAbsent, At(9));
        Assert.Equal((FamilyTodayStatus.Absent, "Marked absent today"), State(Day([absent])));
        Assert.Empty(Day([absent]).Moments);
        // Marked absent, then came late after all.
        Assert.Equal((FamilyTodayStatus.AtTheCentre, "At the centre since 9:40 AM"), State(Day([absent, Attended(AttendanceKind.ChildCheckedIn, At(9, 40))])));

        static (FamilyTodayStatus, string) State(FamilyToday day) => (day.Status, day.StatusText);
    }

    [Fact]
    public void WhatWasSaid_ShowsWithWhoSaidIt_ForAsLongAsItCounts()
    {
        // Gaps in the plan, task 2.
        static (string, string)[] Words(FamilyToday day) => [.. day.SaidLines.Select(l => (l.What ?? "", l.Who))];

        var away = Said(AttendanceNoticeKind.Away, At(7, 5)) with { LastDay = Today.AddDays(2), Reason = AwayReason.Sick, Note = "Fever since last night" };
        var day = Day(notices: [away]);
        Assert.Equal("Away until January 14", day.StatusText);
        Assert.Equal([("Sick. Fever since last night.", "Ana Santos on their page, 7:05 AM")], Words(day));
        // The staff's own note isn't the family's to read, and staff marking the child absent says so too.
        var byPhone = away with { Heard = HeardBy.Phone, RecordedBy = "Priya Nair", Note = "Sounded worried" };
        var marked = Day([Attended(AttendanceKind.ChildAbsent, At(9))], notices: [byPhone]);
        Assert.Equal("Marked absent today", marked.StatusText);
        Assert.Equal([("Away until January 14. Sick.", "Ana Santos by phone, 7:05 AM, written down by Priya Nair")], Words(marked));

        // Nobody told the centre, and it called.
        var called = Said(AttendanceNoticeKind.NoAnswer, At(9, 21), new(9, 20)) with { ToldBy = null, Heard = null, RecordedBy = "Priya Nair", Note = "Left a voicemail" };
        Assert.Equal("Not checked in today", Day(notices: [called]).StatusText);
        Assert.Equal([("The centre tried to reach you at 9:20 AM, and nobody answered.", "")], Words(Day(notices: [called])));

        // Once she is there, only who picks her up still counts; once she has gone home, nothing does.
        var late = Said(AttendanceNoticeKind.Late, At(8, 40), new(10, 0));
        var pickup = Said(AttendanceNoticeKind.Pickup, At(8, 41), new(15, 0)) with { Person = new("Bob Reyes", "Uncle", "403-555-0142") };
        var came = Attended(AttendanceKind.ChildCheckedIn, At(9, 50));
        Assert.Equal(["Coming at about 10:00 AM.", "Bob Reyes (Uncle) picks up today, at about 3:00 PM. 403-555-0142."], Words(Day(notices: [late, pickup])).Select(w => w.Item1));
        Assert.Equal(["Bob Reyes (Uncle) picks up today, at about 3:00 PM. 403-555-0142."], Words(Day([came], notices: [called, late, pickup])).Select(w => w.Item1));
        Assert.Empty(Words(Day([came, Attended(AttendanceKind.ChildCheckedOut, At(15, 5))], notices: [late, pickup])));
        // To school and back, she is still to be picked up.
        var school = Attended(AttendanceKind.ChildCheckedOut, At(10, 5)) with { LeftFor = LeavingFor.School };
        Assert.Equal(["Bob Reyes (Uncle) picks up today, at about 3:00 PM. 403-555-0142."], Words(Day([came, school], notices: [late, pickup])).Select(w => w.Item1));

        // An open page changes when it is said, and when it is taken back.
        Assert.NotEqual(Day().Version, Day(notices: [away]).Version);
        Assert.NotEqual(Day(notices: [away]).Version, Day(notices: [away, late]).Version);
        var takenBack = away with { TakenBackAtUtc = At(7, 30), TakenBackBy = "Ana Santos", TakenBackFrom = Today };
        Assert.Equal(Day().Version, Day(notices: [takenBack]).Version);
    }

    [Fact]
    public void AClosedDay_SaysWhy_AndAnEarlyClosingIsBesideWhereTheChildIs()
    {
        // Gaps in the plan, task 7.
        var training = new CalendarEntry(Guid.NewGuid(), CalendarKind.Closed, Today, Today, "Staff training");
        var potluck = new CalendarEntry(Guid.NewGuid(), CalendarKind.Event, Today, Today, "Potluck", new(17, 0));
        var closed = Day(calendar: [training, potluck]);
        Assert.Equal((FamilyTodayStatus.NotIn, "Closed today: Staff training"), (closed.Status, closed.StatusText));
        Assert.Equal(["Today: Potluck, 5:00 PM"], closed.CalendarLines);
        // That the family said they were away on it says nothing more.
        var away = Said(AttendanceNoticeKind.Away, At(7));
        Assert.Equal("Closed today: Staff training", Day(calendar: [training], notices: [away]).StatusText);

        // Someone came after all, before the calendar was changed.
        var came = Attended(AttendanceKind.ChildCheckedIn, At(8, 5));
        var here = Day([came], calendar: [training]);
        Assert.Equal(("At the centre since 8:05 AM", "Closed today: Staff training"), (here.StatusText, Assert.Single(here.CalendarLines)));

        var storm = new CalendarEntry(Guid.NewGuid(), CalendarKind.ClosesEarly, Today, Today, "Storm", EndsAt: new(14, 0), IsUnplanned: true);
        var early = Day([came], calendar: [storm]);
        Assert.Equal(("At the centre since 8:05 AM", "Closes at 2:00 PM today: Storm"), (early.StatusText, Assert.Single(early.CalendarLines)));
        Assert.Equal("Not checked in today", Day(calendar: [storm]).StatusText);

        // An open page changes with it.
        string[] versions = [Day([came]).Version, early.Version, Day([came], calendar: [storm with { EndsAt = new(13, 0) }]).Version, here.Version];
        Assert.Equal(versions.Length, versions.Distinct().Count());
    }

    [Fact]
    public void ACorrection_TakesTheLinesPlace_AndARemovalTakesItOut()
    {
        var asleep = Nap(At(12, 35), null, At(12, 35));
        Assert.Equal(["Asleep since 12:35 PM."], Lines(Day(entries: [asleep])));

        var woke = Nap(At(12, 35), At(13, 50), At(13, 50), asleep.Id);
        var corrected = Day(entries: [asleep, woke]);
        Assert.Equal(["Napped 12:35 PM to 1:50 PM (1 h 15 min)."], Lines(corrected));
        Assert.NotEqual(Day(entries: [asleep]).Moments[0].Key, corrected.Moments[0].Key);

        var removed = new ReportEntryRecord(Guid.NewGuid(), Maya, ReportEntryKind.Removed, At(14), At(14), woke.Id);
        Assert.Empty(Day(entries: [asleep, woke, removed]).Moments);
    }

    [Fact]
    public void SleepChecks_AreTheCentresRecord_NotTheFamilys()
    {
        var check = new ReportEntryRecord(Guid.NewGuid(), Maya, ReportEntryKind.SleepCheck, At(13), At(13), Position: SleepPosition.Back);
        var asleep = Nap(At(12, 35), null, At(12, 35));

        var day = Day(entries: [asleep, check]);

        Assert.Equal(["Asleep since 12:35 PM."], Lines(day));
        // So one more check doesn't make an open page load again.
        Assert.Equal(Day(entries: [asleep]).Version, day.Version);
    }

    [Fact]
    public void TheVersion_ChangesWithWhatThePageShows_AndWithNothingElse()
    {
        var came = Attended(AttendanceKind.ChildCheckedIn, At(8, 5));
        var note = Note("Sang along.", At(9, 30));
        var photo = Photo(At(10, 20), "Painting");
        var day = Day([came], [note], photos: [photo]);

        // Loaded again: the same day, with a new link to the photo.
        Assert.Equal(day.Version, Day([came], [note], photos: [photo with { Url = "app/photos/another-link" }]).Version);

        string[] others =
        [
            Day([came], [note]).Version,
            Day([came], photos: [photo]).Version,
            Day([came], [note, Note("Sang loudly.", At(9, 45), note.Id)], photos: [photo]).Version,
            Day([came, Attended(AttendanceKind.ChildCheckedOut, At(16))], [note], photos: [photo]).Version,
            Day([came], [note], [new FamilyDose(Guid.NewGuid(), At(12), "Amoxicillin", "5 mL")], [photo]).Version,
            // Midnight, a move to another centre, and an absence each show something else, with no line for it.
            Day().Version,
            Day(date: Today.AddDays(1)).Version,
            Day(centre: Guid.NewGuid()).Version,
            Day([Attended(AttendanceKind.ChildAbsent, At(9))]).Version,
        ];
        Assert.Equal(others.Length + 1, others.Append(day.Version).Distinct().Count());
    }

    [Fact]
    public void InFrench_TheWholeDayIs()
    {
        var day = Day(
            [Attended(AttendanceKind.ChildCheckedIn, At(8, 5)), Attended(AttendanceKind.ChildCheckedOut, At(16, 45))],
            [Nap(At(12, 35), null, At(12, 35))],
            [new FamilyDose(Guid.NewGuid(), At(12, 5), "Amoxicilline", "5 mL")],
            [Photo(At(10, 20), null)]);

        Languages.In("fr", () =>
        {
            Assert.Equal(["Départ.", "Dort depuis 12 h 35.", "Médicament donné : Amoxicilline, 5 mL.", "Photo", "Arrivée."], Lines(day));
            Assert.Equal("A quitté le centre à 16 h 45", day.StatusText);
            Assert.Equal("Aucune arrivée notée aujourd'hui", Day().StatusText);
            Assert.Equal("Absence notée aujourd'hui", Day([Attended(AttendanceKind.ChildAbsent, At(9))]).StatusText);
            Assert.Equal("Au centre depuis 8 h 05", Day([Attended(AttendanceKind.ChildCheckedIn, At(8, 5))]).StatusText);
            return 0;
        });
    }
}
