using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Demo;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Push;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Announcements;

/// <summary>A centre whose announcements the signed-in person writes, with its rooms and the local time there now.</summary>
public sealed record AnnouncementCentre(Guid Id, string Name, string TimeZoneId, IReadOnlyList<AnnouncementRoom> Rooms, DateTime NowLocal);

public sealed record AnnouncementRoom(Guid Id, string Name);

/// <summary>What a director writes: to the whole centre (no room) or one room, now (no date and time) or at a local date and time.</summary>
public sealed record AnnouncementInput(Guid CentreId, Guid? RoomId, string? Title, string? Text, DateOnly? Date = null, TimeOnly? Time = null);

/// <summary>One announcement as the office lists it.</summary>
/// <param name="SendAtLocal">When it goes or went, local time at the centre.</param>
/// <param name="SentAtLocal">When it went, local time at the centre, or null.</param>
/// <param name="Children">How many children's families it reached, once sent.</param>
public sealed record AnnouncementRow(
    Guid Id, string Title, string Text, string? RoomName, DateTime SendAtLocal, string CreatedByName,
    DateTimeOffset? SentAtUtc, DateTimeOffset? CancelledAtUtc, string? CancelledByName, int Children, int? Emails, DateTime? SentAtLocal = null);

/// <summary>One announcement as a family sees it: the centre's local time when it went.</summary>
public sealed record FamilyAnnouncement(Guid Id, string Title, string Text, string From, string CentreName, string? RoomName, DateTimeOffset SentAt);

/// <summary>What sending gave: how many announcements went, how many emails, and any that didn't go out.</summary>
public sealed record AnnouncementSendResult(int Sent, int Emails, IReadOnlyList<string> Problems);

/// <summary>
/// Announcements from a centre to its families (Milestone 1.5, task 2). The people who set up a
/// centre (<see cref="SetupAccess.CanSendReports"/>, the same as for daily reports) write one to the
/// whole centre or to one room, and send it now or at a local date and time in the centre's time
/// zone; <see cref="AnnouncementSending"/> sends the scheduled ones. A scheduled one can be
/// cancelled until it goes. Guardians see the ones that reached their children for
/// <see cref="ShownFor"/>.
/// </summary>
public sealed class AnnouncementService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    CurrentUser currentUser,
    TimeProvider time,
    FamilyService family,
    IEmailSender email,
    AnnouncementWake? wake = null,
    FamilyPushQueue? toFamilies = null)
{
    public const string NotAllowed = "You can't send announcements at this centre.";

    /// <summary>How long families see an announcement on their pages.</summary>
    public static readonly TimeSpan ShownFor = TimeSpan.FromDays(30);

    /// <summary>The furthest ahead an announcement can be scheduled.</summary>
    public static readonly TimeSpan LatestAhead = TimeSpan.FromDays(366);

    public async Task<IReadOnlyList<AnnouncementCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken))
            .Where(c => SetupAccess.CanSendReports(currentUser.User, c.Id))
            .ToList();
        var ids = centres.Select(c => c.Id).ToList();
        var rooms = (await db.Rooms.AsNoTracking().Where(r => ids.Contains(r.CentreId)).ToListAsync(cancellationToken))
            .ToLookup(r => r.CentreId);
        var now = time.GetUtcNow();
        return centres
            .Select(c => new AnnouncementCentre(
                c.Id, c.Name, c.TimeZoneId,
                rooms[c.Id].OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => new AnnouncementRoom(r.Id, r.Name)).ToList(),
                TimeZoneInfo.ConvertTime(now, CentreTime.Zone(c.TimeZoneId)).DateTime))
            .ToList();
    }

    /// <summary>The centre's announcements: the ones still to go first, soonest first, then the rest, newest first.</summary>
    public async Task<IReadOnlyList<AnnouncementRow>> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanSendReports(currentUser.User, centreId))
        {
            throw new SetupRefusedException(Words.Of(NotAllowed));
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);
        var rows = await db.Announcements.AsNoTracking()
            .Where(a => a.CentreId == centreId)
            .Select(a => new
            {
                a.Id, a.Title, a.Text, a.RoomId, a.SendAtLocal, a.CreatedByName, a.SentAtUtc, a.CancelledAtUtc, a.CancelledByName,
                Children = a.Recipients.Count, a.EmailCount, a.TimeZoneId,
            })
            .ToListAsync(cancellationToken);
        return rows
            .OrderBy(a => a.SentAtUtc is null && a.CancelledAtUtc is null ? 0 : 1)
            .ThenBy(a => a.SentAtUtc is null && a.CancelledAtUtc is null ? a.SendAtLocal.Ticks : -a.SendAtLocal.Ticks)
            .Select(a => new AnnouncementRow(
                a.Id, a.Title, a.Text, a.RoomId is { } room ? rooms.GetValueOrDefault(room) : null, a.SendAtLocal, a.CreatedByName,
                a.SentAtUtc, a.CancelledAtUtc, a.CancelledByName, a.Children, a.EmailCount,
                a.SentAtUtc is { } sent ? TimeZoneInfo.ConvertTime(sent, CentreTime.Zone(a.TimeZoneId)).DateTime : null))
            .ToList();
    }

    /// <summary>
    /// Writes an announcement and sends it now, or keeps it for its time. Returns why it can't, or
    /// null; <paramref name="sent"/> says what went when it went now.
    /// </summary>
    /// <param name="linkBase">The app's address, for the link in the email.</param>
    public async Task<(string? Problem, AnnouncementSendResult? Sent)> CreateAsync(
        AnnouncementInput input, string? linkBase, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!SetupAccess.CanSendReports(currentUser.User, input.CentreId))
        {
            return (Words.Of(NotAllowed), null);
        }
        var title = input.Title?.Trim();
        var text = input.Text?.Trim();
        if (string.IsNullOrEmpty(title))
        {
            return (Words.Of("Give the announcement a title."), null);
        }
        if (title.Length > Announcement.MaxTitleLength)
        {
            return (Words.Of("The title is too long. Keep it under {0} characters.", Announcement.MaxTitleLength), null);
        }
        if (string.IsNullOrEmpty(text))
        {
            return (Words.Of("Write the announcement."), null);
        }
        if (text.Length > Announcement.MaxTextLength)
        {
            return (Words.Of("The announcement is too long. Keep it under {0} characters.", Announcement.MaxTextLength), null);
        }
        if (input.Date is null != input.Time is null)
        {
            return (Words.Of("Choose both the day and the time to send it, or send it now."), null);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == input.CentreId, cancellationToken);
        if (centre is null)
        {
            return (Words.Of(NotAllowed), null);
        }
        if (input.RoomId is { } roomId && !await db.Rooms.AnyAsync(r => r.Id == roomId && r.CentreId == centre.Id, cancellationToken))
        {
            return (Words.Of("That room isn't at this centre."), null);
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var nowLocal = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        DateTime sendAt;
        if (input.Date is { } date && input.Time is { } at)
        {
            // Whole minutes: the time box sends seconds only when asked to.
            var minute = new TimeOnly(at.Hour, at.Minute);
            var (utc, problem) = DemoClock.UtcFor(date, minute, zone);
            if (utc is null)
            {
                return (problem, null);
            }
            if (utc <= now)
            {
                return (Words.Of("{0} has passed. Choose a later time, or send it now.", Describe(date.ToDateTime(minute))), null);
            }
            if (utc - now > LatestAhead)
            {
                return (Words.Of("That's more than a year away. Choose a time within the next year."), null);
            }
            sendAt = date.ToDateTime(minute);
        }
        else
        {
            sendAt = new DateTime(nowLocal.Year, nowLocal.Month, nowLocal.Day, nowLocal.Hour, nowLocal.Minute, 0, DateTimeKind.Unspecified);
        }

        var user = currentUser.User;
        var announcement = new Announcement
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centre.Id, RoomId = input.RoomId,
            Title = title, Text = text, SendAtLocal = sendAt, TimeZoneId = centre.TimeZoneId, CreatedAtUtc = now,
            CreatedByUserId = AlagaClaims.UserIdOf(user),
            CreatedByName = Shorten(AlagaClaims.DisplayNameOf(user) is { Length: > 0 } name ? name : centre.Name),
        };
        db.Announcements.Add(announcement);
        await db.SaveChangesAsync(cancellationToken);

        if (input.Date is not null)
        {
            wake?.Nudge();
            return (null, null);
        }
        return (null, await AnnouncementSending.SendAsync(db, email, [announcement.Id], linkBase, now, toFamilies, cancellationToken));
    }

    /// <summary>Cancels an announcement that hasn't gone yet. Returns why it can't, or null.</summary>
    public async Task<string?> CancelAsync(Guid announcementId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var announcement = await db.Announcements.SingleOrDefaultAsync(a => a.Id == announcementId, cancellationToken);
        if (announcement is null || !SetupAccess.CanSendReports(currentUser.User, announcement.CentreId))
        {
            return Words.Of(NotAllowed);
        }
        if (announcement.SentAtUtc is not null)
        {
            return Words.Of("It has gone to families already, so it can't be cancelled.");
        }
        if (announcement.CancelledAtUtc is not null)
        {
            return null;
        }
        announcement.CancelledAtUtc = time.GetUtcNow();
        announcement.CancelledByName = Shorten(AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } name ? name : "Someone");
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // It went (or was cancelled) a moment ago.
            return Words.Of("It has gone to families already, so it can't be cancelled.");
        }
        return null;
    }

    /// <summary>
    /// The announcements that reached the signed-in guardian's children in the last
    /// <see cref="ShownFor"/>, newest first: one child's, or all their children's once each.
    /// </summary>
    public async Task<IReadOnlyList<FamilyAnnouncement>> ForFamilyAsync(Guid? childId = null, CancellationToken cancellationToken = default)
    {
        var links = await family.MyLinksAsync(childId, cancellationToken);
        if (links.Count == 0)
        {
            return [];
        }
        var childIds = links.Select(l => l.ChildId).ToList();
        var since = time.GetUtcNow() - ShownFor;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Announcements.AsNoTracking()
            .Where(a => a.SentAtUtc != null && a.SentAtUtc >= since && a.Recipients.Any(r => childIds.Contains(r.ChildId)))
            .OrderByDescending(a => a.SentAtUtc)
            .Select(a => new { a.Id, a.Title, a.Text, a.CreatedByName, a.CentreId, a.RoomId, a.TimeZoneId, SentAtUtc = a.SentAtUtc!.Value })
            .ToListAsync(cancellationToken);
        var centreIds = rows.Select(r => r.CentreId).Distinct().ToList();
        var centres = await db.Centres.AsNoTracking().Where(c => centreIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var roomIds = rows.Select(r => r.RoomId).OfType<Guid>().Distinct().ToList();
        var rooms = await db.Rooms.AsNoTracking().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);
        return rows
            .Select(r => new FamilyAnnouncement(
                r.Id, r.Title, r.Text, r.CreatedByName, centres.GetValueOrDefault(r.CentreId) ?? "", r.RoomId is { } room ? rooms.GetValueOrDefault(room) : null,
                TimeZoneInfo.ConvertTime(r.SentAtUtc, CentreTime.Zone(r.TimeZoneId))))
            .ToList();
    }

    /// <summary>"Friday, December 4 at 8:00 AM".</summary>
    public static string Describe(DateTime local) =>
        Dates.Format(local, "dddd, MMMM d 'at' h:mm tt");

    private static string Shorten(string text) => text.Length <= Announcement.MaxNameLength ? text : text[..Announcement.MaxNameLength];
}
