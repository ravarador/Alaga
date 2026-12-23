using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Attendance;

/// <summary>One of a parent's children, as the parent's page at the door shows them.</summary>
/// <param name="GoesBy">What the child is called, without the last name.</param>
/// <param name="RoomId">The child's own room, where a parent's check-in puts them.</param>
/// <param name="Presence">Where the child is, or null when they haven't come today.</param>
/// <param name="IsAway">Whether the family said that the child isn't coming today.</param>
/// <param name="IsExpected">Whether today is one of the child's days (<see cref="CentreToday.Expected"/>).</param>
/// <param name="ContactId">The parent, as the child's file has them.</param>
/// <param name="MayPickUp">Whether the parent is on the child's pickup list.</param>
public sealed record DoorChild(
    Guid Id, string Name, string GoesBy, Guid? RoomId, string CentreName, TimeZoneInfo Zone,
    ChildPresence? Presence, bool IsAway, bool IsExpected, Guid ContactId, bool MayPickUp)
{
    /// <summary>A child who came or left this recently isn't ticked: most likely the parent has just done it.</summary>
    public static readonly TimeSpan JustNow = TimeSpan.FromMinutes(15);

    public bool IsHere => Presence?.Status == ChildStatus.Present;

    /// <summary>Why staff have to do it, or null when the parent can.</summary>
    public string? AskStaff => IsHere switch
    {
        true when !MayPickUp => Words.Of("You aren't on {0}'s pickup list. Only staff can do the check-out.", GoesBy),
        false when RoomId is null => Words.Of("{0} doesn't have a room yet. Only staff can do the check-in.", GoesBy),
        _ => null,
    };

    /// <summary>
    /// Whether the child is ticked when the page opens, for a parent of several. On the way out, everyone who
    /// is here. On the way in, those who come today and haven't been: not one at home with a cold, nor one
    /// who went home at noon.
    /// </summary>
    public bool IsTicked(DateTimeOffset now) => IsHere ? now - Presence!.SinceUtc >= JustNow : Presence is null && IsExpected && !IsAway;

    /// <summary>Where the child is, in words: "Here since 8:05 AM".</summary>
    public string Status
    {
        get
        {
            var at = Presence is { } seen ? Dates.Format(TimeZoneInfo.ConvertTime(seen.SinceUtc, Zone), "h:mm tt") : "";
            return Presence?.Status switch
            {
                ChildStatus.Present => Words.Of("Here since {0}", at),
                ChildStatus.CheckedOut => LeavingWords.LeftAt(Presence.LeftFor, at),
                ChildStatus.Absent => Words.Of("Absent today"),
                _ => IsAway ? Words.Of("Away today") : Words.Of("Not here yet"),
            };
        }
    }
}

/// <summary>A parent in front of a centre's tablet, and their children who go there.</summary>
public sealed record DoorVisit(Guid TabletId, Guid CentreId, string CentreName, DateTimeOffset NowUtc, IReadOnlyList<DoorChild> Children);

/// <summary>
/// Parents checking their own children in and out (gaps in the plan, task 3), where a director turned it on
/// (<see cref="Centre.ParentsCheckIn"/>). A tablet at the centre shows a code that keeps changing
/// (<see cref="DoorCodes"/>). The parent scans it with their own phone, where they are signed in, so the
/// record says who it was, and the code says that they stood at the door. A guardian sees and records only
/// their own children, by the rule of the rest of their pages (<see cref="FamilyService"/>), and takes a
/// child home only when they are on the pickup list. What they record counts at once and is on the
/// classroom tablets at once.
/// </summary>
public sealed class DoorService(
    IDbContextFactory<AlagaDbContext> dbFactory, FamilyService family, AttendanceService attendance, TimeProvider time)
{
    /// <summary>The parent's page. A tablet's code opens it with the code after it.</summary>
    public const string Path = "/door";

    public const string CodeIsOver = "That code doesn't work any more, or it isn't from your centre. Scan the one that is on the tablet now.";

    /// <summary>Whether a centre lets parents check their children in and out.</summary>
    public async Task<bool> IsOnAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Centres.AnyAsync(c => c.Id == centreId && c.ParentsCheckIn, cancellationToken);
    }

    /// <summary>Whether the signed-in person has a child at a centre that lets parents check them in and out.</summary>
    public async Task<bool> IsOnForMeAsync(CancellationToken cancellationToken = default) => (await LinksAsync(cancellationToken)).Count > 0;

    /// <summary>The signed-in parent's children at the centres that use it, as they are now.</summary>
    public async Task<IReadOnlyList<DoorChild>> MyChildrenAsync(CancellationToken cancellationToken = default)
    {
        var links = await LinksAsync(cancellationToken);
        if (links.Count == 0)
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await ChildrenAsync(db, links, time.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// The visit a code opens: the tablet that showed it lately, and the parent's children at its centre. Null
    /// when it is no code, when it is too old, and when it is from a centre the parent has no child at.
    /// </summary>
    /// <param name="within">How long ago the tablet may have shown it.</param>
    public async Task<DoorVisit?> OpenAsync(string? code, TimeSpan within, CancellationToken cancellationToken = default)
    {
        if (DoorCodes.Read(code) is not { } read)
        {
            return null;
        }
        var links = await LinksAsync(cancellationToken);
        var centreIds = links.Select(l => l.Child.CentreId).Distinct().ToList();
        if (centreIds.Count == 0)
        {
            return null;
        }
        var now = time.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tablets = await db.ClassroomTablets.AsNoTracking()
            .Where(t => centreIds.Contains(t.CentreId) && t.RevokedAtUtc == null)
            .Select(t => new { t.Id, t.CentreId, t.SecretHash })
            .ToListAsync(cancellationToken);
        if (tablets.Find(t => DoorCodes.Showed(t.SecretHash, read, now, within)) is not { } tablet)
        {
            return null;
        }
        var here = links.Where(l => l.Child.CentreId == tablet.CentreId).ToList();
        return new DoorVisit(tablet.Id, tablet.CentreId, here[0].Child.Centre.Name, now, await ChildrenAsync(db, here, now, cancellationToken));
    }

    /// <summary>
    /// Checks the chosen children in, or out. Null when it is done; otherwise why not. A child who is in or
    /// out already, because staff were quicker or the page was sent twice, is left as they are.
    /// </summary>
    /// <param name="chosen">Each chosen child, with the id the page made for the event.</param>
    public async Task<string?> RecordAsync(string? code, bool checkIn, IReadOnlyDictionary<Guid, Guid> chosen, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        if (await OpenAsync(code, DoorCodes.WorksFor, cancellationToken) is not { } visit)
        {
            return Words.Of(CodeIsOver);
        }
        if (chosen.Count == 0)
        {
            return checkIn ? Words.Of("Tick who is coming in.") : Words.Of("Tick who is leaving.");
        }
        var children = visit.Children.Where(c => chosen.ContainsKey(c.Id)).ToList();
        if (children.Count != chosen.Count)
        {
            return Words.Of(AttendanceNoticeService.CantTell);
        }
        var toRecord = children.Where(c => c.IsHere != checkIn).ToList();
        if (toRecord.Select(c => c.AskStaff).FirstOrDefault(why => why is not null) is { } askStaff)
        {
            return askStaff;
        }
        foreach (var child in toRecord)
        {
            var result = await attendance.RecordAtDoorAsync(
                new AttendanceInput(
                    chosen[child.Id], visit.CentreId, checkIn ? AttendanceKind.ChildCheckedIn : AttendanceKind.ChildCheckedOut, visit.NowUtc,
                    ChildId: child.Id, RoomId: checkIn ? child.RoomId : null, PickedUpBy: checkIn ? null : child.ContactId),
                new ParentAtDoor(visit.TabletId, child.ContactId), cancellationToken);
            if (result.Outcome == AttendanceOutcome.Refused)
            {
                return result.Reason;
            }
        }
        return null;
    }

    private async Task<List<ChildContact>> LinksAsync(CancellationToken cancellationToken) =>
        (await family.MyLinksAsync(childId: null, cancellationToken)).Where(l => l.Child.Centre.ParentsCheckIn).ToList();

    private static async Task<IReadOnlyList<DoorChild>> ChildrenAsync(
        AlagaDbContext db, IReadOnlyList<ChildContact> links, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var weeks = await ChildScheduleService.AllAsync(db, links.Select(l => l.ChildId).ToList(), cancellationToken);
        var children = new List<DoorChild>();
        foreach (var link in links)
        {
            var child = link.Child;
            var zone = CentreTime.Zone(child.Centre.TimeZoneId);
            var today = CentreTime.DayAt(now, child.Centre.TimeZoneId);
            var (from, until) = AttendanceService.DayInUtc(today, zone);
            var events = await AttendanceService.EventsOfAsync(db, child.CentreId, child.Id, from, until, cancellationToken);
            var said = await AttendanceNoticeService.StandingAsync(db, child.CentreId, today, today, cancellationToken, child.Id);
            children.Add(new DoorChild(
                child.Id, child.DisplayName, AttendanceNoticeService.GoesBy(child), child.RoomId, child.Centre.Name, zone,
                AttendanceReplay.Replay(events).Children.GetValueOrDefault(child.Id),
                DayNotices.On(said[child.Id], today).IsAway,
                CentreToday.Expected(
                    [(child.Id, child.StartDate, child.RoomId)], weeks, today, await CalendarService.OfAsync(db, child.CentreId, today, today, cancellationToken)).ContainsKey(child.Id),
                link.ContactId, link.Pickup == PickupPermission.MayPickUp));
        }
        return children.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
