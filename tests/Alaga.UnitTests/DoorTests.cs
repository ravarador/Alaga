using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Localization;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Http;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 3: the code a tablet shows parents at the door, and what a parent's page says
/// about each of their children.
/// </summary>
public class DoorTests
{
    private static readonly byte[] Tablet = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];
    private static readonly byte[] OtherTablet = [.. Enumerable.Range(2, 32).Select(i => (byte)i)];

    // 8:00 AM in Calgary, at the start of one of the half minutes.
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);

    // ---- The code ----

    [Fact]
    public void TheCode_ChangesEveryHalfMinute_AndIsTheTabletsOwn()
    {
        var code = DoorCodes.At(Tablet, Now);

        Assert.Equal(code, DoorCodes.At(Tablet, Now.AddSeconds(29.9)));
        Assert.NotEqual(code, DoorCodes.At(Tablet, Now.AddSeconds(30)));
        Assert.NotEqual(code, DoorCodes.At(Tablet, Now.AddSeconds(-1)));
        Assert.NotEqual(code, DoorCodes.At(OtherTablet, Now));

        // A day of them: each its own, in letters and digits nobody mistakes for another, and each reads back as itself.
        var day = Enumerable.Range(0, 2_880).Select(i => DoorCodes.At(Tablet, Now.AddSeconds(30 * i))).ToList();
        Assert.Equal(day.Count, day.Distinct().Count());
        Assert.All(day, c => Assert.Matches("^[0-9A-HJKMNP-TV-Z]{8}$", c));
        Assert.All(day, c => Assert.Equal(c, DoorCodes.Read(DoorCodes.Show(c))));
    }

    [Fact]
    public void TheCode_Works_ForAsLongAsItMay_AfterTheTabletShowedIt()
    {
        var code = DoorCodes.At(Tablet, Now);
        bool Opens(TimeSpan after, byte[]? tablet = null) => DoorCodes.Showed(tablet ?? Tablet, code, Now + after, DoorCodes.OpensFor);

        Assert.True(Opens(TimeSpan.Zero));
        Assert.True(Opens(TimeSpan.FromSeconds(29)));
        Assert.True(Opens(DoorCodes.OpensFor));
        // It was on the screen for half a minute, so the last who saw it have as long as the first.
        Assert.True(Opens(DoorCodes.OpensFor + TimeSpan.FromSeconds(29)));
        Assert.False(Opens(DoorCodes.OpensFor + TimeSpan.FromSeconds(30)));
        // Nor one the tablet hasn't shown yet, nor another tablet's.
        Assert.False(Opens(TimeSpan.FromSeconds(-1)));
        Assert.False(Opens(TimeSpan.Zero, OtherTablet));

        // The page it opened can be sent for longer.
        Assert.True(DoorCodes.Showed(Tablet, code, Now + DoorCodes.WorksFor, DoorCodes.WorksFor));
        Assert.False(DoorCodes.Showed(Tablet, code, Now + DoorCodes.WorksFor + DoorCodes.ChangesEvery, DoorCodes.WorksFor));
        Assert.True(DoorCodes.WorksFor > DoorCodes.OpensFor);
    }

    [Theory]
    [InlineData("K7QM4TZD", "K7QM4TZD")]
    [InlineData("K7QM-4TZD", "K7QM4TZD")]
    [InlineData(" k7qm 4tzd ", "K7QM4TZD")]
    [InlineData("k7qm\u20114tzd", null)] // A dash that isn't on a phone's keyboard.
    [InlineData("OIL0-1ABC", "01101ABC")]
    [InlineData("oil0-1abc", "01101ABC")]
    [InlineData("K7QM4TZU", null)] // U isn't used.
    [InlineData("K7QM4TZ", null)]
    [InlineData("K7QM4TZDD", null)]
    [InlineData("K7QM/../D", null)]
    [InlineData("", null)]
    [InlineData("--------", null)]
    [InlineData(null, null)]
    public void ACode_ReadsTheWayPeopleType(string? typed, string? code) => Assert.Equal(code, DoorCodes.Read(typed));

    [Fact]
    public void ALongText_IsNoCode() => Assert.Null(DoorCodes.Read(new string('-', 1_000) + "K7QM4TZD"));

    // ---- What the tablet draws ----

    [Fact]
    public void TheTablet_DrawsTheAddressOfItsOwnSite_AndNothingWhereStaffDoIt()
    {
        var site = new Uri("https://alaga.example/");
        var tablet = new TabletIdentity(Guid.NewGuid(), Guid.NewGuid(), "Prairie Sky Calgary", Guid.NewGuid(), "Front door", Tablet);

        var code = DoorDrawing.For(tablet, Now, site);

        Assert.NotNull(code);
        Assert.Equal(("alaga.example/door", DoorCodes.Show(DoorCodes.At(Tablet, Now))), (code.Address, code.Code));
        Assert.Matches("^M", code.Drawing);
        // Four squares of white on every side of a code that is 17 + 4 × its version wide.
        Assert.Equal(0, (code.Size - 8 - 17) % 4);
        Assert.NotEqual(code.Drawing, DoorDrawing.For(tablet, Now.AddSeconds(30), site)!.Drawing);

        Assert.Null(DoorDrawing.For(tablet with { DoorKey = null }, Now, site));
    }

    [Theory]
    [InlineData("https", "alaga.example", "", "https://alaga.example/")]
    [InlineData("https", "localhost:7443", "", "https://localhost:7443/")]
    [InlineData("https", "alaga.example", "/staging", "https://alaga.example/staging/")]
    public void TheSite_IsTheOneTheTabletAsked(string scheme, string host, string pathBase, string site)
    {
        var context = new DefaultHttpContext();
        (context.Request.Scheme, context.Request.Host, context.Request.PathBase, context.Request.Path) = (scheme, new HostString(host), pathBase, "/api/app/door");

        Assert.Equal(new Uri(site), DoorDrawing.SiteOf(context.Request));
    }

    // ---- A parent's child ----

    private static DoorChild Elsie(ChildPresence? presence = null) => new(
        Guid.NewGuid(), "Elsie Novak", "Elsie", Guid.NewGuid(), "Prairie Sky Calgary", CentreTime.Zone("America/Edmonton"),
        presence, IsAway: false, IsExpected: true, Guid.NewGuid(), MayPickUp: true);

    private static ChildPresence Here(int minutesAgo) => new(ChildStatus.Present, Guid.NewGuid(), Now.AddMinutes(-minutesAgo));

    private static ChildPresence Left(int minutesAgo, LeavingFor? to = null) => new(ChildStatus.CheckedOut, null, Now.AddMinutes(-minutesAgo), to);

    [Fact]
    public void AChild_IsTicked_WhenTheirParentMostLikelyCameForThem()
    {
        // On the way in: who comes today and hasn't been.
        Assert.True(Elsie().IsTicked(Now));
        Assert.False((Elsie() with { IsExpected = false }).IsTicked(Now));
        Assert.False((Elsie() with { IsAway = true }).IsTicked(Now));
        Assert.False(Elsie(new(ChildStatus.Absent, null, Now.AddHours(-1))).IsTicked(Now));
        Assert.False(Elsie(Left(120, LeavingFor.School)).IsTicked(Now));

        // On the way out: who is here, unless they have only just come.
        Assert.True(Elsie(Here(15)).IsTicked(Now));
        Assert.False(Elsie(Here(14)).IsTicked(Now));
    }

    [Fact]
    public void AChild_IsLeftToStaff_WithoutARoom_OrToSomeoneNotOnThePickupList()
    {
        Assert.Null(Elsie().AskStaff);
        Assert.Null(Elsie(Here(60)).AskStaff);
        Assert.Equal("Elsie doesn't have a room yet. Only staff can do the check-in.", (Elsie() with { RoomId = null }).AskStaff);
        Assert.Equal("You aren't on Elsie's pickup list. Only staff can do the check-out.", (Elsie(Here(60)) with { MayPickUp = false }).AskStaff);
        // Neither matters the other way round.
        Assert.Null((Elsie() with { MayPickUp = false }).AskStaff);
        Assert.Null((Elsie(Here(60)) with { RoomId = null }).AskStaff);
    }

    [Fact]
    public void AChildsStatus_IsInTheCentresTime()
    {
        Assert.Equal("Not here yet", Elsie().Status);
        Assert.Equal("Away today", (Elsie() with { IsAway = true }).Status);
        Assert.Equal("Absent today", Elsie(new(ChildStatus.Absent, null, Now)).Status);
        Assert.Equal("Here since 7:55 AM", Elsie(Here(5)).Status);
        Assert.Equal("Gone home at 7:30 AM", Elsie(Left(30)).Status);
        Assert.Equal("Left for school at 7:30 AM", Elsie(Left(30, LeavingFor.School)).Status);
        // A child who came although their family had said they wouldn't is here.
        Assert.Equal("Here since 7:55 AM", (Elsie(Here(5)) with { IsAway = true }).Status);

        Languages.In(Languages.French, () =>
        {
            Assert.Equal("Elsie : vous n'êtes pas sur sa liste des personnes autorisées. Seul le personnel peut enregistrer son départ.",
                (Elsie(Here(60)) with { MayPickUp = false }).AskStaff);
            return 0;
        });
    }

    [Fact]
    public void WhoCheckedAChildIn_ComesAfterTheirStatus_OnlyWhenAParentDid()
    {
        Assert.Equal("Here since 8:05 AM", DoorWords.By("Here since 8:05 AM", came: true, parent: null));
        Assert.Equal("Here since 8:05 AM, checked in by Petra Novak", DoorWords.By("Here since 8:05 AM", came: true, "Petra Novak"));
        Assert.Equal("Gone home at 5:00 PM, checked out by Petra Novak", DoorWords.By("Gone home at 5:00 PM", came: false, "Petra Novak"));
        Assert.Equal("Elsie Novak checked in to Foxes by Petra Novak", RatioWords.Event(AttendanceKind.ChildCheckedIn, "Elsie Novak", "Foxes", byParent: "Petra Novak"));
        Assert.Equal("Elsie Novak checked out by Petra Novak", RatioWords.Event(AttendanceKind.ChildCheckedOut, "Elsie Novak", null, byParent: "Petra Novak"));
        Assert.Equal("Elsie Novak moved to Owls", RatioWords.Event(AttendanceKind.ChildMoved, "Elsie Novak", "Owls"));
    }
}
