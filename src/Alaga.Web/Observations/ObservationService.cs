using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Classroom;
using Alaga.Shared.Observations;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Observations;

/// <summary>A child who can be in an observation with the one whose page it is: the children in the same room.</summary>
public sealed record ObservationChildChoice(Guid Id, string Name);

/// <summary>A recent photo of the child, to add to an observation.</summary>
public sealed record ObservationPhotoChoice(Guid Id, string? Url, DateTimeOffset TakenAt, string? Caption);

/// <summary>An observation as staff see it on a child's page.</summary>
public sealed record ObservationRow(
    Guid Id, DateOnly ObservedOn, string Text, LearningFoundation Foundations, IReadOnlyList<string> OtherChildren,
    string? PhotoUrl, bool SharedWithFamily, string RecordedByName, DateTimeOffset RecordedAtUtc);

/// <summary>What the child's page needs to log an observation and list them.</summary>
public sealed record ChildObservations(
    Guid ChildId, string ChildName, string Province, DateOnly Today, IReadOnlyList<ObservationChildChoice> Classmates,
    IReadOnlyList<ObservationPhotoChoice> Photos, IReadOnlyList<ObservationRow> Observations);

/// <summary>A shared observation as the child's family sees it, with the foundations written out, and its photo when they may see it.</summary>
public sealed record FamilyObservation(Guid Id, DateOnly ObservedOn, string Text, IReadOnlyList<string> Foundations, string? PhotoUrl);

/// <summary>A child's portfolio on their family's pages: the observations staff shared, newest first, and the province of the child's centre.</summary>
public sealed record FamilyPortfolio(Guid ChildId, string ChildName, string FirstName, string Province, IReadOnlyList<FamilyObservation> Observations);

/// <summary>An observation to log.</summary>
public sealed record ObservationInput(
    IReadOnlyList<Guid> ChildIds, DateOnly? ObservedOn, string? Text, LearningFoundation Foundations, Guid? PhotoId, bool SharedWithFamily);

/// <summary>
/// Observations (Milestone 3.1, task 1). The centre's staff (educators, directors and above) log
/// what they saw one or more children do, tagged to the foundations or goals of the province's
/// learning framework (<see cref="ObservationRules.For"/>), with an optional photo of those
/// children; they choose whether the families see it.
/// </summary>
public sealed class ObservationService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, PhotoLinks photoLinks,
    Family.FamilyService? family = null)
{
    public const string NotFound = "That child wasn't found.";

    /// <summary>The day at the centre now, in its own time zone, and the centre's province.</summary>
    private async Task<(DateOnly Today, string Province)> TodayAtAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId).Select(c => new { c.TimeZoneId, c.Province }).SingleAsync(cancellationToken);
        return (DayAt(time.GetUtcNow(), CentreTime.Zone(centre.TimeZoneId)), centre.Province);
    }

    private static DateOnly DayAt(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    /// <summary>A child's observations and what is needed to log one, or null when the person can't see the child.</summary>
    public async Task<ChildObservations?> ForChildAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.AsNoTracking().SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return null;
        }
        var classmates = child.RoomId is { } roomId
            ? (await db.Children.AsNoTracking().Where(c => c.RoomId == roomId && c.Id != childId).ToListAsync(cancellationToken))
                .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .Select(c => new ObservationChildChoice(c.Id, c.DisplayName))
                .ToList()
            : [];
        var since = time.GetUtcNow().AddDays(-ObservationRules.PhotoDays);
        var photos = await db.PhotoTags.AsNoTracking()
            .Where(t => t.ChildId == childId && t.Photo.TakenAtUtc >= since)
            .OrderByDescending(t => t.Photo.TakenAtUtc)
            .Select(t => new { t.Photo.Id, t.Photo.TakenAtUtc, t.Photo.Caption })
            .ToListAsync(cancellationToken);
        var observations = await db.Observations.AsNoTracking()
            .Where(o => o.Children.Any(l => l.ChildId == childId))
            .Include(o => o.Children)
            .OrderByDescending(o => o.ObservedOn).ThenByDescending(o => o.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        var otherIds = observations.SelectMany(o => o.Children).Select(l => l.ChildId).Where(id => id != childId).Distinct().ToList();
        var names = await db.Children.AsNoTracking().Where(c => otherIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
        var user = currentUser.User;
        var (today, province) = await TodayAtAsync(db, child.CentreId, cancellationToken);
        return new ChildObservations(
            child.Id, child.DisplayName, province, today, classmates,
            photos.Select(p => new ObservationPhotoChoice(p.Id, photoLinks.For(user, child.OrganisationId, p.Id), p.TakenAtUtc, p.Caption)).ToList(),
            observations.Select(o => new ObservationRow(
                o.Id, o.ObservedOn, o.Text, o.Foundations,
                o.Children.Where(l => l.ChildId != childId).Select(l => names.GetValueOrDefault(l.ChildId) ?? Words.Of("Another child"))
                    .Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
                photoLinks.For(user, o.OrganisationId, o.PhotoId), o.SharedWithFamily, o.RecordedByName, o.RecordedAtUtc)).ToList());
    }

    /// <summary>Logs an observation. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(ObservationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var childIds = input.ChildIds.Distinct().ToList();
        if (childIds.Count == 0)
        {
            return [Words.Of("Choose the children you saw.")];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var children = await db.Children.AsNoTracking().Where(c => childIds.Contains(c.Id)).ToListAsync(cancellationToken);
        var centreIds = children.Select(c => c.CentreId).Distinct().ToList();
        if (children.Count != childIds.Count || centreIds.Count != 1 || !ChildrenAccess.CanSee(currentUser.User, centreIds[0]))
        {
            return [Words.Of(NotFound)];
        }
        var (today, province) = await TodayAtAsync(db, centreIds[0], cancellationToken);
        var problems = ObservationRules.Check(input.ObservedOn, input.Text, input.Foundations, today, province).ToList();
        if (input.PhotoId is { } photoId
            && !await db.PhotoTags.AnyAsync(t => t.PhotoId == photoId && childIds.Contains(t.ChildId) && t.Photo.CentreId == centreIds[0], cancellationToken))
        {
            problems.Add(Words.Of("Choose a photo of the children in the observation."));
        }
        if (problems.Count > 0)
        {
            return problems;
        }
        var name = await NameOfAsync(db, cancellationToken);
        var observation = new Observation
        {
            Id = Guid.NewGuid(),
            OrganisationId = children[0].OrganisationId,
            CentreId = centreIds[0],
            ObservedOn = input.ObservedOn!.Value,
            Text = input.Text!.Trim(),
            Foundations = input.Foundations,
            PhotoId = input.PhotoId,
            SharedWithFamily = input.SharedWithFamily,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
            RecordedByName = name,
        };
        observation.Children.AddRange(childIds.Select(id => new ObservationChild
        {
            Id = Guid.NewGuid(), OrganisationId = observation.OrganisationId, ObservationId = observation.Id, ChildId = id,
        }));
        db.Observations.Add(observation);
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>
    /// Logs an observation sent from a classroom tablet (Milestone 3.1, task 2), on the same rules
    /// as <see cref="AddAsync"/>: the children are at the tablet's centre, and the day is the
    /// centre's local day when it was seen. A new photo goes first through the photo rules
    /// (<see cref="ClassroomPhotoService"/>), so it is of children checked in that day. Sending the
    /// same observation again is safe. Null when saved; otherwise what is wrong, in words.
    /// </summary>
    public async Task<string?> RecordAsync(
        Guid centreId, ClassroomObservation record, ClassroomPhotoService? photos, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        var user = currentUser.User;
        if (!ChildrenAccess.CanSee(user, centreId) && TabletClaims.CentreIdOf(user) != centreId)
        {
            return Words.Of("You can't log observations at this centre.");
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Observations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == record.Id, cancellationToken) is { } stored)
        {
            return stored.CentreId == centreId ? null : Words.Of(AlreadyUsed);
        }
        var childIds = record.ChildIds.Distinct().ToList();
        if (childIds.Count == 0)
        {
            return Words.Of("Choose the children you saw.");
        }
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return Words.Of("Centre not found.");
        }
        if (await db.Children.CountAsync(c => childIds.Contains(c.Id) && c.CentreId == centreId, cancellationToken) != childIds.Count)
        {
            return Words.Of("A child in the observation isn't at this centre.");
        }
        var now = time.GetUtcNow();
        if (record.ObservedAtUtc > now + AttendanceService.MaxClockAhead)
        {
            return Words.Of("The observation's time is later than now. Check the device's clock.");
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var day = DayAt(record.ObservedAtUtc, zone);
        var problems = ObservationRules.Check(day, record.Text, record.Foundations, DayAt(now + AttendanceService.MaxClockAhead, zone), centre.Province);
        if (problems.Count > 0)
        {
            return string.Join(" ", problems);
        }

        Guid? photoId = null;
        if (record.Photo is { } photo)
        {
            if (photos is null)
            {
                return Words.Of("Photos aren't available here.");
            }
            // The photo is of the children in the observation, whatever the tablet tagged.
            var saved = await photos.SaveAsync(centreId, photo with { ChildIds = childIds, RoomId = record.RoomId ?? photo.RoomId }, cancellationToken);
            if (saved.Outcome == AttendanceOutcome.Refused)
            {
                return saved.Reason ?? Words.Of("The photo was refused.");
            }
            photoId = photo.Id;
        }

        var name = await NameOfAsync(db, cancellationToken);
        var observation = new Observation
        {
            Id = record.Id,
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            ObservedOn = day,
            Text = record.Text.Trim(),
            Foundations = record.Foundations,
            PhotoId = photoId,
            SharedWithFamily = record.SharedWithFamily,
            RecordedAtUtc = now,
            RecordedByUserId = AlagaClaims.UserIdOf(user),
            RecordedByName = name,
        };
        observation.Children.AddRange(childIds.Select(id => new ObservationChild
        {
            Id = Guid.NewGuid(), OrganisationId = observation.OrganisationId, ObservationId = observation.Id, ChildId = id,
        }));
        db.Observations.Add(observation);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 })
        {
            // 2627: the same observation arrived twice at once and the other send stored it first,
            // or another organisation used the id.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            return await again.Observations.AsNoTracking().AnyAsync(o => o.Id == record.Id && o.CentreId == centreId, cancellationToken)
                ? null
                : Words.Of(AlreadyUsed);
        }
        return null;
    }

    public const string AlreadyUsed = "Another observation was already stored with this id.";

    /// <summary>Who is logging: the staff member who unlocked the tablet, or the signed-in person.</summary>
    private async Task<string> NameOfAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        var name = TabletClaims.StaffMemberIdOf(user) is { } staffId
            ? await db.Staff.AsNoTracking().Where(s => s.Id == staffId).Select(s => s.FullName).SingleOrDefaultAsync(cancellationToken)
            : AlagaClaims.DisplayNameOf(user);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= Observation.MaxNameLength ? name : name[..Observation.MaxNameLength];
    }

    /// <summary>Shares an observation with the families of the children in it, or stops sharing it. False when not found.</summary>
    public async Task<bool> SetSharedAsync(Guid observationId, bool shared, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var observation = await db.Observations.SingleOrDefaultAsync(o => o.Id == observationId, cancellationToken);
        if (observation is null || !ChildrenAccess.CanSee(currentUser.User, observation.CentreId))
        {
            return false;
        }
        observation.SharedWithFamily = shared;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// A child's portfolio as their family sees it (Milestone 3.1, task 3): the observations staff
    /// shared, newest first, or null when the child isn't the signed-in parent's to see
    /// (<see cref="Family.FamilyService"/>). The other children in an observation aren't named. Its
    /// photo shows only when the family may see it (<see cref="PhotoSharing"/>): their child is in
    /// it and every child in it has photo consent, read now.
    /// </summary>
    public async Task<FamilyPortfolio?> ForFamilyAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var observations = await db.Observations.AsNoTracking()
            // Any centre's: a child's portfolio goes with them when they move (Milestone 4.3, task 3).
            .Where(o => o.SharedWithFamily && o.Children.Any(l => l.ChildId == childId))
            .OrderByDescending(o => o.ObservedOn).ThenByDescending(o => o.RecordedAtUtc)
            .Select(o => new { o.Id, o.OrganisationId, o.ObservedOn, o.Text, o.Foundations, o.PhotoId })
            .ToListAsync(cancellationToken);
        var photoIds = observations.Where(o => o.PhotoId is not null).Select(o => o.PhotoId!.Value).Distinct().ToList();
        var tags = (await db.PhotoTags.AsNoTracking().Where(t => photoIds.Contains(t.PhotoId)).Select(t => new { t.PhotoId, t.ChildId }).ToListAsync(cancellationToken))
            .ToLookup(t => t.PhotoId, t => t.ChildId);
        var withConsent = await PhotoConsents.GivenAsync(db, tags.SelectMany(t => t).Distinct().ToList(), cancellationToken);
        var province = await db.Centres.AsNoTracking().Where(c => c.Id == link.Child.CentreId).Select(c => c.Province).SingleAsync(cancellationToken);
        var user = currentUser.User;
        return new FamilyPortfolio(
            childId, link.Child.DisplayName, string.IsNullOrWhiteSpace(link.Child.PreferredName) ? link.Child.FirstName : link.Child.PreferredName, province,
            observations.Select(o => new FamilyObservation(
                o.Id, o.ObservedOn, o.Text, ObservationRules.In(o.Foundations).Select(ObservationRules.Describe).ToList(),
                o.PhotoId is { } photoId && PhotoSharing.IsSharedWithFamilyOf(childId, tags[photoId].ToList(), withConsent)
                    ? photoLinks.For(user, o.OrganisationId, photoId)
                    : null)).ToList());
    }

    /// <summary>The rooms whose evidence report the person can open, by centre and name (Milestone 3.1, task 4).</summary>
    public async Task<IReadOnlyList<EvidenceRoomChoice>> EvidenceRoomsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rooms = await db.Rooms.AsNoTracking()
            .Select(r => new { r.Id, r.Name, r.CentreId, CentreName = r.Centre.Name })
            .ToListAsync(cancellationToken);
        return rooms.Where(r => ChildrenAccess.CanSee(currentUser.User, r.CentreId))
            .OrderBy(r => r.CentreName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new EvidenceRoomChoice(r.Id, r.Name, r.CentreName))
            .ToList();
    }

    /// <summary>
    /// A room's evidence report for the month <paramref name="month"/> is in (this month at the
    /// centre when null), or null when the room isn't the person's to see. The room's children are
    /// those in it now who have started by the month's end.
    /// </summary>
    public async Task<RoomEvidenceReport?> EvidenceAsync(Guid roomId, DateOnly? month, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var room = await db.Rooms.AsNoTracking()
            .Where(r => r.Id == roomId)
            .Select(r => new { r.Id, r.Name, r.CentreId, CentreName = r.Centre.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (room is null || !ChildrenAccess.CanSee(currentUser.User, room.CentreId))
        {
            return null;
        }
        var (today, province) = await TodayAtAsync(db, room.CentreId, cancellationToken);
        var first = RoomEvidence.MonthOf(month ?? today);
        var next = first.AddMonths(1);
        var children = (await db.Children.AsNoTracking()
                .Where(c => c.RoomId == roomId && (c.StartDate == null || c.StartDate < next))
                .Select(c => new { c.Id, c.FirstName, c.LastName, c.PreferredName })
                .ToListAsync(cancellationToken))
            .Select(c => (c.Id, Name: $"{(string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName)} {c.LastName}"))
            .ToList();
        var childIds = children.Select(c => c.Id).ToList();
        var observations = await db.Observations.AsNoTracking()
            .Where(o => o.CentreId == room.CentreId && o.ObservedOn >= first && o.ObservedOn < next && o.Children.Any(l => childIds.Contains(l.ChildId)))
            .Select(o => new { o.ObservedOn, o.Foundations, ChildIds = o.Children.Select(l => l.ChildId).ToList() })
            .ToListAsync(cancellationToken);
        var (total, foundations, perChild) = RoomEvidence.Count(
            first, children, observations.Select(o => new EvidenceObservation(o.ObservedOn, o.Foundations, o.ChildIds)), province);
        return new RoomEvidenceReport(room.Id, room.Name, room.CentreName, province, first, today, total, foundations, perChild);
    }

    /// <summary>The path of a child's portfolio on their family's pages.</summary>
    public static string FamilyPortfolioPath(Guid childId) => $"/app/family/{childId}/portfolio";

    /// <summary>The day as the page shows it: "Monday, March 8".</summary>
    public static string Day(DateOnly day) => Alaga.Ratios.Localization.Dates.Format(day, "dddd, MMMM d");
}
