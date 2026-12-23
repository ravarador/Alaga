using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 2: what a family says about a day, what of it stands, who may pick a child up on a
/// parent's word, and when staff are asked to find out why a child isn't here, or still is.
/// </summary>
public class AttendanceNoticeRulesTests
{
    // A Tuesday, 8:00 in Calgary, which is UTC-6 all year.
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static readonly TimeOnly Now = new(8, 0);
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");
    private static readonly Guid Maya = Guid.NewGuid();

    private static DateTimeOffset At(int hour, int minute = 0, int day = 12) => new(2027, 1, day, hour + 6, minute, 0, TimeSpan.Zero);

    private static AttendanceNoticeRecord Said(AttendanceNoticeKind kind, DateOnly? day = null) => new(Guid.NewGuid(), Maya, kind, day ?? Today, day ?? Today)
    {
        ToldBy = "Ana Santos", Heard = HeardBy.FamilyPage, RecordedAtUtc = At(7, 5), RecordedBy = "Ana Santos",
    };

    private static AttendanceNoticeRecord Away(DateOnly? first = null, DateOnly? last = null, AwayReason reason = AwayReason.Sick) =>
        Said(AttendanceNoticeKind.Away, first) with { LastDay = last ?? first ?? Today, Reason = reason };

    private static AttendanceNoticeRecord Late(int hour, int minute = 0) => Said(AttendanceNoticeKind.Late) with { At = new(hour, minute) };

    private static AttendanceNoticeRecord Pickup(string? name = "Bob Reyes", TimeOnly? at = null, string by = "Ana Santos") =>
        Said(AttendanceNoticeKind.Pickup) with { Person = name is null ? null : new NamedPerson(name, "Uncle", "403-555-0142"), At = at, ToldBy = by };

    private static AttendanceNoticeRecord NoAnswer(TimeOnly at) => Said(AttendanceNoticeKind.NoAnswer) with { At = at, ToldBy = null, Heard = null, RecordedBy = "Priya Nair" };

    private static string? Check(AttendanceNoticeRecord notice, DateOnly? earliest = null) =>
        AttendanceNoticeRules.Check(notice, Today, Now, earliest ?? Today, new(7, 0), new(18, 0));

    [Fact]
    public void EachKind_NeedsWhatItSays_AndNothingElse()
    {
        Assert.Null(Check(Away()));
        Assert.Null(Check(Away(Today.AddDays(3), Today.AddDays(10), AwayReason.Vacation)));
        Assert.Null(Check(Late(10)));
        Assert.Null(Check(Pickup()));
        Assert.Null(Check(Pickup(name: null, at: new(14, 0))));
        Assert.Null(Check(NoAnswer(new(7, 50))));

        Assert.Equal("Choose why the child is away.", Check(Away() with { Reason = null }));
        Assert.Equal("Enter about when the child arrives.", Check(Late(10) with { At = null }));
        Assert.Equal("Enter who picks the child up, or about when.", Check(Pickup(name: null)));
        Assert.Equal("Enter when you tried to reach the family.", Check(NoAnswer(new(7, 50)) with { At = null }));
        Assert.Equal("Enter who in the family said so.", Check(Away() with { ToldBy = null }));
        Assert.Equal("Choose how they told the centre.", Check(Away() with { Heard = null }));
        Assert.Equal("This has no id, so it can't be saved.", Check(Away() with { Id = Guid.Empty }));

        Assert.Equal("Enter the person's full name.", Check(Pickup("")));
        Assert.Equal("Enter who they are to the child, such as an aunt or a neighbour.", Check(Pickup() with { Person = new("Bob Reyes", "") }));
        Assert.Equal("The person's name can be at most 200 characters.", Check(Pickup(new string('x', 201))));
        Assert.Equal("Who they are to the child can be at most 100 characters.", Check(Pickup() with { Person = new("Bob Reyes", new string('x', 101)) }));
        Assert.Equal("The phone number can be at most 50 characters.", Check(Pickup() with { Person = new("Bob Reyes", "Uncle", new string('4', 51)) }));
        Assert.Equal("Who said so can be at most 200 characters.", Check(Away() with { ToldBy = new string('x', 201) }));
        Assert.Equal("The note can be at most 300 characters.", Check(Away() with { Note = new string('x', 301) }));
        Assert.Equal("The note can be at most 300 characters.", Check(NoAnswer(new(7, 50)) with { Note = new string('x', 301) }));
    }

    [Fact]
    public void ADay_IsTodayOrLater_ButTheOfficeWritesDownWhatHappened()
    {
        Assert.Equal("That day has passed. Choose today or a later day.", Check(Away(Today.AddDays(-1))));
        Assert.Equal("The last day can't be before the first.", Check(Away(Today.AddDays(2), Today.AddDays(1))));
        Assert.Null(Check(Away(Today, Today.AddDays(91))));
        Assert.Equal("One absence can be 92 days at most. For a longer one, add the rest as a second absence.", Check(Away(Today, Today.AddDays(92))));
        Assert.Null(Check(Away(Today.AddDays(366))));
        Assert.Equal("Choose a day within a year from now.", Check(Away(Today.AddDays(367))));

        // The office, up to a month back: an absence or a call, never who is to pick up.
        var monthAgo = new DateOnly(2026, 12, 12);
        Assert.Null(Check(Away(monthAgo), monthAgo));
        Assert.Null(Check(NoAnswer(new(9, 20)) with { FirstDay = monthAgo, LastDay = monthAgo }, monthAgo));
        Assert.Equal("That day is too long ago. Choose December 12 or a later day.", Check(Away(monthAgo.AddDays(-1)), monthAgo));
        Assert.Equal("That day has passed. Choose today or a later day.", Check(Pickup() with { FirstDay = Today.AddDays(-1), LastDay = Today.AddDays(-1) }, monthAgo));
    }

    [Fact]
    public void ATime_IsStillToCome_WithinTheOpeningHours_AndACallIsNot()
    {
        Assert.Equal("That time has passed. Enter a later one.", Check(Late(8)));
        Assert.Equal("The centre is open from 7:00 AM to 6:00 PM.", Check(Late(18)));
        Assert.Equal("The centre is open from 7:00 AM to 6:00 PM.", Check(Late(6, 59) with { FirstDay = Today.AddDays(1), LastDay = Today.AddDays(1) }));
        Assert.Null(Check(Late(7, 30) with { FirstDay = Today.AddDays(1), LastDay = Today.AddDays(1) }));
        // A family can be later than the closing time, and says so.
        Assert.Null(Check(Pickup(name: null, at: new(18, 10))));
        Assert.Equal("That time has passed. Enter a later one.", Check(Pickup(at: new(7, 30))));
        // Open all day, or no hours on file: any time.
        Assert.Null(AttendanceNoticeRules.Check(Late(23), Today, Now, Today));

        Assert.Null(Check(NoAnswer(Now)));
        Assert.Equal("That time is later than now.", Check(NoAnswer(new(8, 1))));
        Assert.Equal("That time is later than now.", Check(NoAnswer(new(7, 0)) with { FirstDay = Today.AddDays(1), LastDay = Today.AddDays(1) }));
    }

    [Fact]
    public void Tidying_TrimsTheText_AndDropsWhatTheKindDoesntHave()
    {
        var messy = new AttendanceNoticeRecord(
            Guid.NewGuid(), Maya, AttendanceNoticeKind.Away, Today, Today.AddDays(2), new(9, 0), AwayReason.Sick, new(" Bob ", "Uncle"), "  Fever ", " Ana Santos ", HeardBy.Phone);
        Assert.Equal(messy with { At = null, Person = null, Note = "Fever", ToldBy = "Ana Santos" }, AttendanceNoticeRules.Tidy(messy));
        Assert.Equal(
            messy with { Kind = AttendanceNoticeKind.Late, LastDay = Today, Reason = null, Person = null, Note = "Fever", ToldBy = "Ana Santos" },
            AttendanceNoticeRules.Tidy(messy with { Kind = AttendanceNoticeKind.Late }));
        Assert.Equal(
            messy with { Kind = AttendanceNoticeKind.Pickup, LastDay = Today, Reason = null, Person = new("Bob", "Uncle"), Note = "Fever", ToldBy = "Ana Santos" },
            AttendanceNoticeRules.Tidy(messy with { Kind = AttendanceNoticeKind.Pickup }));
        Assert.Equal(
            messy with { Kind = AttendanceNoticeKind.NoAnswer, LastDay = Today, Reason = null, Person = null, Note = null, ToldBy = null, Heard = null },
            AttendanceNoticeRules.Tidy(messy with { Kind = AttendanceNoticeKind.NoAnswer, Note = " " }));
        // An empty form names nobody; half of one does, and is refused for what is missing.
        Assert.Null(AttendanceNoticeRules.Tidy(Pickup() with { Person = new("", " ", "") }).Person);
        Assert.Equal(new NamedPerson("", "Uncle"), AttendanceNoticeRules.Tidy(Pickup() with { Person = new(" ", "Uncle", " ") }).Person);
    }

    [Fact]
    public void TheLastWordOnTheArrival_Stands_AndEachParentsLastOneOnThePickup()
    {
        var sick = Away(Today, Today.AddDays(3)) with { RecordedAtUtc = At(7) };
        var late = Late(10) with { RecordedAtUtc = At(7, 30) };
        var bob = Pickup() with { RecordedAtUtc = At(7, 10) };
        var carla = Pickup("Carla Diaz") with { RecordedAtUtc = At(7, 40) };
        var early = Pickup(name: null, at: new(14, 0), by: "Marco Santos") with { RecordedAtUtc = At(7, 20) };
        var called = NoAnswer(new(7, 15));
        AttendanceNoticeRecord[] all = [carla, late, called, early, sick, bob];

        var on = DayNotices.On(all, Today);
        Assert.Equal((late, false, (TimeOnly?)new TimeOnly(10, 0), (TimeOnly?)new TimeOnly(14, 0)), (on.Arrival!, on.IsAway, on.ComesAt, on.PickedUpAt));
        // Ana named Carla after Bob, so Bob no longer may; what Marco said is his own word.
        Assert.Equal([early, carla], on.Pickups);
        Assert.Equal([late, early, carla, called], on.All);
        // The late day is one of the absence, which stands on the others.
        Assert.True(DayNotices.On(all, Today.AddDays(1)).IsAway);
        Assert.Equal(DayNotices.None.All, DayNotices.On(all, Today.AddDays(4)).All);

        // What stood at 7:35, before Ana named Carla.
        Assert.Equal([bob, early], DayNotices.On(all, Today, At(7, 35)).Pickups);
        Assert.True(DayNotices.On(all, Today, At(7, 5)).IsAway);
        Assert.Null(DayNotices.On(all, Today, At(6)).Arrival);

        // From today on: each day once, in the order of the days, without Bob.
        Assert.Equal([sick, early, late, carla, called], AttendanceNoticeRules.StandingFrom(all, Today).OrderBy(n => n == called));
        Assert.Equal([sick], AttendanceNoticeRules.StandingFrom(all, Today.AddDays(1)));
        Assert.Empty(AttendanceNoticeRules.StandingFrom(all, Today.AddDays(4)));
    }

    [Fact]
    public void WhatIsTakenBack_NoLongerStands_AndAChildBackEarly_WasAwayTheDaysBefore()
    {
        var mistake = Pickup() with { TakenBackAtUtc = At(9), TakenBackBy = "Ana Santos", TakenBackFrom = Today };
        Assert.True(mistake.IsTakenBack);
        Assert.Empty(DayNotices.On([mistake], Today).Pickups);
        // A tablet that had no connection sends at noon that Bob came at 8:30: his name stood then.
        Assert.Equal([mistake], DayNotices.On([mistake], Today, At(8, 30)).Pickups);
        Assert.Empty(DayNotices.On([mistake], Today, At(9, 1)).Pickups);

        var ended = Away(Today.AddDays(-2), Today.AddDays(5)) with { RecordedAtUtc = At(7, day: 10), TakenBackAtUtc = At(7, 30), TakenBackBy = "Ana Santos", TakenBackFrom = Today };
        Assert.False(ended.IsTakenBack);
        Assert.Equal([true, true, false, false], Enumerable.Range(-2, 4).Select(i => DayNotices.On([ended], Today.AddDays(i)).IsAway));
        Assert.Empty(AttendanceNoticeRules.StandingFrom([ended], Today));
        Assert.Equal([ended], AttendanceNoticeRules.StandingFrom([ended], Today.AddDays(-1)));
    }

    [Fact]
    public void AChildWhoCameAndLeft_IsWaitedForByWhatWasSaidSince()
    {
        var late = Late(10);
        var on = DayNotices.On([late, Pickup(), NoAnswer(new(7, 40)) with { RecordedAtUtc = At(7, 41) }], Today);
        // She came at 7:30 and left for school at 8:20: she still comes at about 10:00, as they said at 7:05.
        Assert.Equal((late, 1, 1), (on.Since(At(7, 30), new(7, 30)).Arrival!, on.Since(At(7, 30), new(7, 30)).Pickups.Count, on.Since(At(7, 30), new(7, 30)).NoAnswers.Count));
        Assert.Equal((late, 1, 0), (on.Since(At(8, 20), new(8, 20)).Arrival!, on.Since(At(8, 20), new(8, 20)).Pickups.Count, on.Since(At(8, 20), new(8, 20)).NoAnswers.Count));
        // She came at about 10:00 and went home at noon: that word is used up.
        Assert.Null(on.Since(At(12), new(12, 0)).Arrival);
        // "Away" said before she came is out of date once she has; said after, it stands.
        Assert.Null(DayNotices.On([Away()], Today).Since(At(7, 30), new(7, 30)).Arrival);
        Assert.NotNull(DayNotices.On([Away()], Today).Since(At(7), new(7, 0)).Arrival);
    }

    [Fact]
    public void ThePersonNamed_IsTheOneWhoMayNotPickUp_ByTheirNameOrTheirNumber()
    {
        var bob = new NamedPerson("José  Reyes-Cruz", "Uncle", "+1 (403) 555-0142");
        Assert.True(AttendanceNoticeRules.IsSamePerson(bob, "jose reyes cruz", null));
        Assert.True(AttendanceNoticeRules.IsSamePerson(bob, "Joe Cruz", "403.555.0142"));
        Assert.False(AttendanceNoticeRules.IsSamePerson(bob, "José Reyes", "403-555-0143"));
        // Nothing in common is not something in common.
        Assert.False(AttendanceNoticeRules.IsSamePerson(new("Bob Reyes", "Uncle"), "Colin Murray", null));
        Assert.False(AttendanceNoticeRules.IsSamePerson(new("Bob Reyes", "Uncle", "ext. 12"), "Colin Murray", "12"));
        Assert.False(AttendanceNoticeRules.IsSamePerson(new("?", "Uncle"), "!", null));
        // A name in letters without case or accents is still compared.
        Assert.True(AttendanceNoticeRules.IsSamePerson(new("王 芳", "Aunt"), "王芳", null));
    }

    [Fact]
    public void AChildIsWaitedFor_AtTheTimeTheirFamilySaid_OrTheirUsualOne()
    {
        DayVisit[] full = [new(new(8, 30), new(17, 0))];
        DayVisit[] twice = [new(new(7, 15), new(8, 30)), new(new(15, 30), new(17, 45))];
        TimeOnly? Due(DayNotices notices, IReadOnlyList<DayVisit> visits, int hour, int minute = 0, TimeOnly? leftAt = null) =>
            AttendanceNoticeRules.DueAt(notices, visits, new(hour, minute), leftAt);

        Assert.Equal(new TimeOnly(8, 30), Due(DayNotices.None, full, 8));
        Assert.Equal(new TimeOnly(8, 30), Due(DayNotices.None, full, 18));
        Assert.Equal(new TimeOnly(10, 0), Due(DayNotices.On([Late(10)], Today), full, 9));
        Assert.Null(Due(DayNotices.On([Away()], Today), full, 9));
        Assert.Null(Due(DayNotices.None, [], 9));

        // Before and after school: the visit under way, or the next one.
        Assert.Equal(new TimeOnly(7, 15), Due(DayNotices.None, twice, 8));
        Assert.Equal(new TimeOnly(15, 30), Due(DayNotices.None, twice, 9));
        Assert.Equal(new TimeOnly(15, 30), Due(DayNotices.None, twice, 8, 45, leftAt: new(8, 25)));
        Assert.Null(Due(DayNotices.None, twice, 18, leftAt: new(17, 40)));
        Assert.Null(Due(DayNotices.None, full, 13, leftAt: new(12, 0)));

        // Going home: the latest a parent said, or the end of the day's last visit.
        Assert.Equal(new TimeOnly(17, 0), AttendanceNoticeRules.LeavesAt(DayNotices.None, full));
        Assert.Equal(new TimeOnly(17, 45), AttendanceNoticeRules.LeavesAt(DayNotices.None, twice));
        Assert.Equal(new TimeOnly(14, 0), AttendanceNoticeRules.LeavesAt(DayNotices.On([Pickup(at: new(14, 0))], Today), full));
        Assert.Null(AttendanceNoticeRules.LeavesAt(DayNotices.On([Pickup()], Today), []));

        Assert.False(AttendanceNoticeRules.ShouldAsk(null, null, new(9, 0)));
        Assert.False(AttendanceNoticeRules.ShouldAsk(new(8, 30), null, new(8, 59)));
        Assert.True(AttendanceNoticeRules.ShouldAsk(new(8, 30), null, new(9, 0)));
        Assert.False(AttendanceNoticeRules.ShouldAsk(new(15, 30), null, new(9, 0)));
        // Tried at 9:05 with no answer: again half an hour later.
        Assert.False(AttendanceNoticeRules.ShouldAsk(new(8, 30), new(9, 5), new(9, 34)));
        Assert.True(AttendanceNoticeRules.ShouldAsk(new(8, 30), new(9, 5), new(9, 35)));
    }

    [Fact]
    public void TheWords_SayWhatWasSaid_WhoSaidIt_AndWhoWroteItDown()
    {
        string OnTheDay(AttendanceNoticeRecord notice) => NoticeWords.Today(notice, Today);
        Assert.Equal("Away today", OnTheDay(Away()));
        Assert.Equal("Away until January 15", OnTheDay(Away(Today, Today.AddDays(3))));
        Assert.Equal("Coming at about 10:00 AM", OnTheDay(Late(10)));
        Assert.Equal("Bob Reyes (Uncle) picks up today", OnTheDay(Pickup()));
        Assert.Equal("Bob Reyes (Uncle) picks up today, at about 2:00 PM", OnTheDay(Pickup(at: new(14, 0))));
        Assert.Equal("Picked up today at about 2:00 PM", OnTheDay(Pickup(name: null, at: new(14, 0))));
        Assert.Equal("Nobody answered at 7:50 AM", OnTheDay(NoAnswer(new(7, 50))));

        Assert.Equal("Away on Tuesday, January 12", NoticeWords.WithDay(Away()));
        Assert.Equal("Away from Tuesday, January 12 to Friday, January 15", NoticeWords.WithDay(Away(Today, Today.AddDays(3))));
        Assert.Equal("Coming at about 10:00 AM on Tuesday, January 12", NoticeWords.WithDay(Late(10)));
        Assert.Equal("Bob Reyes (Uncle) picks up on Tuesday, January 12", NoticeWords.WithDay(Pickup()));
        Assert.Equal("Bob Reyes (Uncle) picks up on Tuesday, January 12, at about 2:00 PM", NoticeWords.WithDay(Pickup(at: new(14, 0))));
        Assert.Equal("Picked up at about 2:00 PM on Tuesday, January 12", NoticeWords.WithDay(Pickup(name: null, at: new(14, 0))));
        Assert.Equal("Nobody answered at 7:50 AM on Tuesday, January 12", NoticeWords.WithDay(NoAnswer(new(7, 50))));

        Assert.Null(NoticeWords.More(Late(10)));
        Assert.Equal("Sick. Fever since last night.", NoticeWords.More(Away() with { Note = "Fever since last night." }));
        Assert.Equal("403-555-0142. Has a car seat.", NoticeWords.More(Pickup() with { Note = "Has a car seat" }));

        Assert.Equal("Ana Santos on their page, 7:05 AM", NoticeWords.Source(Away(), Today, Calgary));
        Assert.Equal("Ana Santos on their page, Jan 12, 7:05 AM", NoticeWords.Source(Away(), Today.AddDays(1), Calgary));
        var heard = Away() with { RecordedBy = "Priya Nair" };
        Assert.Equal("Ana Santos by phone, 7:05 AM, written down by Priya Nair", NoticeWords.Source(heard with { Heard = HeardBy.Phone }, Today, Calgary));
        Assert.Equal("Ana Santos in person, 7:05 AM, written down by Priya Nair", NoticeWords.Source(heard with { Heard = HeardBy.InPerson }, Today, Calgary));
        Assert.Equal("Ana Santos in a message, 7:05 AM, written down by Priya Nair", NoticeWords.Source(heard with { Heard = HeardBy.Message }, Today, Calgary));
        Assert.Equal("Written down by Priya Nair, 7:05 AM", NoticeWords.Source(NoAnswer(new(7, 50)), Today, Calgary));
    }

    [Fact]
    public void WhatWasTakenBack_SaysByWhom_AndFromWhichDay()
    {
        Assert.Null(NoticeWords.TakenBack(Away(), Today, Calgary));
        var mistake = Away(Today, Today.AddDays(3)) with { TakenBackAtUtc = At(7, 40), TakenBackBy = "Ana Santos", TakenBackFrom = Today };
        Assert.Equal("Taken back by Ana Santos, 7:40 AM.", NoticeWords.TakenBack(mistake, Today, Calgary));
        var early = mistake with { TakenBackAtUtc = At(8, 0, day: 14), TakenBackBy = "Priya Nair", TakenBackFrom = Today.AddDays(2) };
        Assert.Equal("Back on Thursday, January 14, noted by Priya Nair, Jan 14, 8:00 AM.", NoticeWords.TakenBack(early, Today.AddDays(3), Calgary));
    }

    [Fact]
    public void AFamily_ReadsWhatWasSaid_ButNotTheStaffsNotes()
    {
        var theirs = Away() with { Note = "Fever since last night" };
        Assert.Equal("Away today. Sick. Fever since last night.", NoticeWords.ForFamily(theirs, Today));
        Assert.Equal("Sick. Fever since last night.", NoticeWords.ForFamily(theirs, Today, withoutWhat: true));
        Assert.Equal("Away today. Sick.", NoticeWords.ForFamily(theirs with { Heard = HeardBy.Phone, RecordedBy = "Priya Nair" }, Today));
        Assert.Null(NoticeWords.ForFamily(Late(10) with { Heard = HeardBy.InPerson, Note = "Dentist" }));
        Assert.Equal("The centre tried to reach you at 7:50 AM, and nobody answered.", NoticeWords.ForFamily(NoAnswer(new(7, 50)) with { Note = "Left a voicemail" }, Today));
    }

    [Fact]
    public void TheDaysAway_AreThoseWhoseLastWordSaysSo()
    {
        var vacation = Away(Today.AddDays(1), Today.AddDays(10), AwayReason.Vacation);
        var backOnThe15th = Late(10) with { FirstDay = Today.AddDays(3), LastDay = Today.AddDays(3), RecordedAtUtc = At(9) };
        var days = AttendanceNoticeRules.AwayDays([vacation, backOnThe15th, Away(Today.AddDays(2))], Today, Today.AddDays(5));
        Assert.Equal([Today.AddDays(1), Today.AddDays(2), Today.AddDays(4), Today.AddDays(5)], days.Order());
        Assert.Empty(AttendanceNoticeRules.AwayDays([vacation with { TakenBackAtUtc = At(9), TakenBackFrom = vacation.FirstDay }], Today, Today.AddDays(5)));
        Assert.Empty(AttendanceNoticeRules.AwayDays([vacation], Today.AddDays(11), Today.AddDays(20)));
    }

    [Fact]
    public void TheFormStartsWithTheDayTheFamilyMostLikelyMeans()
    {
        // The 12th is a Tuesday. This child comes on Mondays and Thursdays.
        var week = new UsualWeekRow(Guid.NewGuid(), new(2026, 9, 1), [new(DayOfWeek.Monday, new(8, 0), new(16, 0)), new(DayOfWeek.Thursday, new(8, 0), new(16, 0))], At(0), "Olive");
        Assert.Equal(new DateOnly(2027, 1, 14), NextDay([week], Today));
        Assert.Equal(new DateOnly(2027, 1, 18), NextDay([week], new(2027, 1, 15)));
        // Without a usual week, today, or after a Friday the Monday.
        Assert.Equal(Today, NextDay([], Today));
        Assert.Equal(new DateOnly(2027, 1, 18), NextDay([], new(2027, 1, 16)));
        // Never without a day, even for a week with none in it.
        Assert.Equal(Today, NextDay([week with { Days = [] }], Today));
        // A day the centre is closed is passed over, and one their room alone is closed as well.
        var room = Guid.NewGuid();
        CalendarEntry Closed(DateOnly day, params Guid[] rooms) => new(Guid.NewGuid(), CalendarKind.Closed, day, day, "Staff training", RoomIds: rooms);
        Assert.Equal(new DateOnly(2027, 1, 18), UsualWeekRules.NextDay([week], Today, new([Closed(new(2027, 1, 14))]), room));
        Assert.Equal(new DateOnly(2027, 1, 13), UsualWeekRules.NextDay([], Today, new([Closed(Today, room)]), room));
        Assert.Equal(Today, UsualWeekRules.NextDay([], Today, new([Closed(Today, room)]), Guid.NewGuid()));

        static DateOnly NextDay(IReadOnlyCollection<UsualWeekRow> weeks, DateOnly from) => UsualWeekRules.NextDay(weeks, from, CentreCalendar.Empty, null);
    }

    [Fact]
    public void TheEmailToAParentWhoNamedSomeone_SaysWhoAndWhen_AndWhatToDoIfItWasntThem()
    {
        var email = AttendanceNoticeService.Email("ana@example.com", "Maya", "Bow River Early Learning", Pickup(), "https://alaga.example/app/family/1/tell");
        Assert.Equal(("ana@example.com", "Bob Reyes picks up Maya on Tuesday, January 12", "https://alaga.example/app/family/1/tell"), (email.To, email.Subject, email.Link));
        Assert.Equal(
            """
            You told Bow River Early Learning that Bob Reyes (Uncle) picks up Maya on Tuesday, January 12.

            Ask them to bring photo ID: the staff check it. They can pick up Maya on that day only.

            If you didn't do this, call the centre now, and change your password.

            To take it back, open Alaga:
            """.ReplaceLineEndings("\n"),
            email.Body);
        Assert.EndsWith("To take it back, open Alaga and choose Maya under My children.", AttendanceNoticeService.Email("ana@example.com", "Maya", "Bow River", Pickup(), null).Body, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => AttendanceNoticeService.Email("ana@example.com", "Maya", "Bow River", Away(), null));
    }

    [Fact]
    public void SomeoneWhoMayNotPickUp_IsFoundByNameOrPhone()
    {
        (string, string?)[] mayNot = [("Daniel Santos", "(403) 555-0199"), ("Rosa Lind", null)];
        Assert.Null(AttendanceNoticeService.Restricted(mayNot, new("Bob Reyes", "Uncle", "403-555-0142")));
        Assert.Equal("Daniel Santos", AttendanceNoticeService.Restricted(mayNot, new("Danny", "Uncle", "1 403 555 0199")));
        Assert.Equal("Rosa Lind", AttendanceNoticeService.Restricted(mayNot, new("rosa  LIND", "Aunt")));
    }

    [Fact]
    public void TheAuditLog_SaysWhatWasSaid_AndThatItWasTakenBack()
    {
        var name = "Maya Santos|" + NoticeWords.WithDay(Away(Today, Today.AddDays(3)));
        var said = AuditWords.Describe("AttendanceNotice", AuditAction.Added,
            """{"Kind":{"new":"Away"},"FirstDay":{"new":"2027-01-12"},"Reason":{"new":"Sick"},"Note":{"new":"Fever"},"ToldBy":{"new":"Ana Santos"},"Heard":{"new":"Phone"}}""", name);
        Assert.Equal("Word from the family: Maya Santos", said.Summary);
        Assert.Equal(["Away from Tuesday, January 12 to Friday, January 15", "Reason: Sick", "Note: Fever", "Said by: Ana Santos", "By phone"], said.Details);

        var called = AuditWords.Describe("AttendanceNotice", AuditAction.Added, """{"Kind":{"new":"NoAnswer"},"Note":{"new":"Left a voicemail"}}""",
            "Maya Santos|" + NoticeWords.WithDay(NoAnswer(new(9, 20))));
        Assert.Equal("The family didn't answer: Maya Santos", called.Summary);
        Assert.Equal(["Nobody answered at 9:20 AM on Tuesday, January 12", "Note: Left a voicemail"], called.Details);

        var back = AuditWords.Describe("AttendanceNotice", AuditAction.Modified, """{"TakenBackByName":{"old":null,"new":"Olive"},"TakenBackFrom":{"old":null,"new":"2027-01-14"}}""", name);
        Assert.Equal("Word from the family taken back: Maya Santos", back.Summary);
        Assert.Equal(["Away from Tuesday, January 12 to Friday, January 15", "Taken back by: Olive", "From: 2027-01-14"], back.Details);
    }

    [Fact]
    public void InFrench_TheWordsReadAsSentences()
    {
        Languages.In(Languages.French, () =>
        {
            Assert.Equal("Absence du mardi 12 janvier au vendredi 15 janvier", NoticeWords.WithDay(Away(Today, Today.AddDays(3))));
            Assert.Equal("Absence jusqu'au 15 janvier", NoticeWords.Today(Away(Today, Today.AddDays(3)), Today));
            Assert.Equal("Bob Reyes (Uncle) vient chercher l'enfant le mardi 12 janvier, vers 14 h 00", NoticeWords.WithDay(Pickup(at: new(14, 0))));
            Assert.Equal("Arrivée vers 10 h 00 le mardi 12 janvier", NoticeWords.WithDay(Late(10)));
            Assert.Equal("Maladie. Fever.", NoticeWords.More(Away() with { Note = "Fever" }));
            Assert.Equal("Ana Santos sur sa page, 7 h 05", NoticeWords.Source(Away(), Today, Calgary));
            Assert.Equal("Le centre a essayé de vous joindre à 7 h 50, et personne n'a répondu.", NoticeWords.ForFamily(NoAnswer(new(7, 50)), Today));
            Assert.Equal("Ce jour est trop loin dans le passé. Choisissez le 9 janvier ou un jour plus tard.", Check(Away(Today.AddDays(-20)), Today.AddDays(-3)));
            return 0;
        });
    }
}
