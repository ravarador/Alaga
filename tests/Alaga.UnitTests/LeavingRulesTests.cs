using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Auditing;
using Alaga.Web.Children;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 18: a child leaves for school, or on their own, with nobody from the pickup list,
/// only while a parent's permission for it stands.
/// </summary>
public class LeavingRulesTests
{
    private static readonly TimeOnly Opens = new(7, 0);
    private static readonly TimeOnly Closes = new(18, 0);

    // A Tuesday in Calgary, which is UTC-6 all year.
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");
    private static DateTimeOffset At(int hour, int minute = 0) => new(2027, 1, 12, hour + 6, minute, 0, TimeSpan.Zero);

    private static LeavingRow Row(LeavingFor leavesFor, DateTimeOffset recordedAt, TimeOnly? leavesAt, string? how = null) =>
        new(Guid.NewGuid(), Guid.Empty, leavesFor, leavesAt is not null, leavesAt, how, "Beth Murray, by email", recordedAt, "Dana Director");

    [Fact]
    public void APermissionToRecord_NeedsATimeWithinTheOpeningHours_AndWhoSaidSo()
    {
        Assert.Equal(["Enter the time the parent allowed.", "Enter who in the family said so, and how."], LeavingRules.Check(null, null, " ", Opens, Closes));
        Assert.Equal(["The time must be within the centre's opening hours, 7:00 AM to 6:00 PM."], LeavingRules.Check(new(6, 45), "On the bus", "Beth Murray", Opens, Closes));
        Assert.Equal(["The time must be within the centre's opening hours, 7:00 AM to 6:00 PM."], LeavingRules.Check(new(18, 1), null, "Beth Murray", Opens, Closes));
        Assert.Equal(
            ["What staff should know can be at most 200 characters.", "Who said so can be at most 200 characters."],
            LeavingRules.Check(new(8, 20), new string('x', 201), new string('y', 201), Opens, Closes));

        Assert.Empty(LeavingRules.Check(new(8, 20), null, "Beth Murray", Opens, Closes));
        Assert.Empty(LeavingRules.Check(Closes, "", "Beth Murray", Opens, Closes));
        // A centre with no hours on file, or open all day, takes any time.
        Assert.Empty(LeavingRules.Check(new(5, 0), null, "Beth Murray", null, null));
    }

    [Fact]
    public void ThePageAsksAboutIt_FromTheChildsSecondBirthday()
    {
        var today = new DateOnly(2027, 1, 12);
        Assert.False(LeavingRules.IsOffered(new(2025, 1, 13), today));
        Assert.True(LeavingRules.IsOffered(new(2025, 1, 12), today));
        Assert.True(LeavingRules.IsOffered(new(2018, 3, 2), today));
    }

    [Fact]
    public void TheLastOneRecorded_Stands_ForEachWayOfLeaving_UntilOneSaysItHasEnded()
    {
        var first = Row(LeavingFor.School, At(9).AddDays(-30), new(8, 20));
        var later = Row(LeavingFor.School, At(9).AddDays(-10), new(8, 40));
        var home = Row(LeavingFor.Home, At(9).AddDays(-20), new(17, 0));
        var homeEnded = Row(LeavingFor.Home, At(9).AddDays(-5), null);

        Assert.Empty(LeavingRules.Standing([]));
        Assert.Equal([later, home], LeavingRules.Standing([home, first, later]));
        Assert.Equal([later], LeavingRules.Standing([first, homeEnded, later, home]));
        // What stood on an earlier day is still known.
        Assert.Same(first, LeavingRules.Standing([later, first], LeavingFor.School, At(9).AddDays(-11)));
        Assert.Same(home, LeavingRules.Standing([homeEnded, home], LeavingFor.Home, At(9).AddDays(-6)));
        Assert.Null(LeavingRules.Standing([first], LeavingFor.School, At(9).AddDays(-31)));
    }

    [Fact]
    public void LeavingForSchool_NeedsAPermission_AndItsTimeSaysAboutWhen()
    {
        const string Refused = "No parent has allowed Aiden Murray to leave for school. A director records it on the child's page.";
        var allowed = Row(LeavingFor.School, At(9).AddDays(-30), new(8, 20));
        var ended = Row(LeavingFor.School, At(9), null);
        string? Refuse(DateTimeOffset leftAt, params LeavingRow[] rows) => LeavingRules.Refuse(rows, LeavingFor.School, "Aiden Murray", leftAt, Calgary);

        Assert.Equal(Refused, Refuse(At(8, 20)));
        Assert.Equal(Refused, Refuse(At(8, 20), Row(LeavingFor.Home, At(7).AddDays(-30), new(8, 0))));
        Assert.Null(Refuse(At(8, 20), allowed));
        Assert.Null(Refuse(At(7, 50), allowed));
        // A tablet that was offline sends it late: the permission stood when the child left.
        Assert.Null(Refuse(At(8, 20), allowed, ended));
        Assert.Equal(Refused, Refuse(At(9, 5), allowed, ended));
        // A tablet's clock a little behind: it is recorded as from just before the permission was.
        Assert.Null(Refuse(At(8, 19), Row(LeavingFor.School, At(8, 20), new(8, 20))));
    }

    [Fact]
    public void LeavingOnTheirOwn_WaitsForTheTimeTheParentSet_AtTheCentre()
    {
        var allowed = Row(LeavingFor.Home, At(9).AddDays(-30), new(17, 30));
        string? Refuse(DateTimeOffset leftAt, params LeavingRow[] rows) => LeavingRules.Refuse(rows, LeavingFor.Home, "Dylan Price", leftAt, Calgary);

        Assert.Equal("No parent has allowed Dylan Price to leave on their own. A director records it on the child's page.", Refuse(At(17, 30)));
        Assert.Equal("Dylan Price may leave on their own only from 5:30 PM.", Refuse(At(17, 29), allowed));
        Assert.Null(Refuse(At(17, 30), allowed));
        // The parent has allowed an earlier time since, or allowed one before.
        Assert.Null(Refuse(At(16, 45), allowed, Row(LeavingFor.Home, At(16, 50), new(16, 30))));
        Assert.Null(Refuse(At(17, 30), allowed, Row(LeavingFor.Home, At(17, 40), new(17, 45))));
        Assert.Equal("Dylan Price may leave on their own only from 5:45 PM.", Refuse(At(17, 10), allowed, Row(LeavingFor.Home, At(17, 40), new(17, 45))));
    }

    [Fact]
    public void OnTheTablet_OnlyLeavingOnTheirOwn_WaitsForTheTime()
    {
        var school = new MayLeave(LeavingFor.School, new(8, 20), null, "Beth Murray");
        var home = new MayLeave(LeavingFor.Home, new(17, 30), null, "Carys Price");
        Assert.True(school.Allows(new(7, 30)));
        Assert.False(home.Allows(new(17, 29)));
        Assert.True(home.Allows(new(17, 30)));

        var child = new ClassroomChild(Guid.NewGuid(), "Aiden Murray", null, new(2020, 1, 1), [], Leaving: [school]);
        Assert.Same(school, child.MayLeaveFor(LeavingFor.School));
        Assert.Null(child.MayLeaveFor(LeavingFor.Home));
        Assert.Null((child with { Leaving = null }).MayLeaveFor(LeavingFor.School));
    }

    [Fact]
    public void WhatWasRecorded_ReadsInWords()
    {
        Assert.Equal("Leaves for school at about 8:20 AM", LeavingRules.Describe(Row(LeavingFor.School, At(9), new(8, 20), "On the bus")));
        Assert.Equal("May leave on their own from 5:30 PM", LeavingRules.Describe(Row(LeavingFor.Home, At(9), new(17, 30))));
        Assert.Equal("No longer leaves for school", LeavingRules.Describe(Row(LeavingFor.School, At(9), null)));
        Assert.Equal("May no longer leave on their own", LeavingRules.Describe(Row(LeavingFor.Home, At(9), null)));
        Assert.Equal(
            ["Left for school at 8:21 AM", "Left on their own at 5:32 PM", "Gone home at 4:45 PM"],
            [LeavingWords.LeftAt(LeavingFor.School, "8:21 AM"), LeavingWords.LeftAt(LeavingFor.Home, "5:32 PM"), LeavingWords.LeftAt(null, "4:45 PM")]);
    }

    [Fact]
    public void TheAuditLog_SaysWhatTheParentAllowed_AndWhenItEnded()
    {
        var (summary, details) = AuditWords.Describe("LeavingPermission", AuditAction.Added,
            """{"LeavesFor":{"new":"School"},"IsGiven":{"new":true},"LeavesAt":{"new":"08:20:00.0000000"},"How":{"new":"On the yellow bus"},"GivenBy":{"new":"Beth Murray, by email"}}""",
            "Aiden Murray");
        Assert.Equal("Leaving without a pickup person allowed: Aiden Murray", summary);
        Assert.Equal(["Leaves for school at about 8:20 AM", "What staff should know: On the yellow bus", "Said by: Beth Murray, by email"], details);

        (summary, details) = AuditWords.Describe("LeavingPermission", AuditAction.Added,
            """{"LeavesFor":{"new":"Home"},"IsGiven":{"new":false},"LeavesAt":{"new":null},"How":{"new":null},"GivenBy":{"new":"Carys Price, by phone"}}""", null);
        Assert.Equal("Leaving without a pickup person ended: a child", summary);
        Assert.Equal(["May no longer leave on their own", "Said by: Carys Price, by phone"], details);

        const string Left = """{"Kind":{"new":"ChildCheckedOut"},"LeftFor":{"new":"School"},"OccurredAtUtc":{"new":"2027-01-12T14:21:00+00:00"}}""";
        Assert.Equal("Attendance: Aiden Murray left for school", AuditWords.Describe("AttendanceEvent", AuditAction.Added, Left, "Aiden Murray").Summary);
        Assert.Equal("Attendance: Dylan Price left on their own",
            AuditWords.Describe("AttendanceEvent", AuditAction.Added, Left.Replace("School", "Home"), "Dylan Price").Summary);
    }
}
