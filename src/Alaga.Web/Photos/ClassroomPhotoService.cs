using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Photos;

/// <summary>
/// Photos taken in a room and the children in them (Milestone 1.4, task 2). The same people take
/// photos as record daily reports (<see cref="ReportService"/>): staff who see children at the
/// centre, and the centre's classroom tablets once a staff member unlocks them. A child can be
/// tagged only on a day they were checked in, as for a report entry. The image is turned upright,
/// shrunk and saved again without its camera data (<see cref="PhotoProcessor"/>) before it is
/// kept. Rows go through the tenant-scoped context, so they stay in the organisation and land in
/// the audit log. Whether a family may see a photo is decided when they look (task 3).
/// </summary>
public sealed class ClassroomPhotoService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, IPhotoStore store,
    ClassroomChanges? changes = null)
{
    /// <summary>The most children one photo can be tagged with: a large group, not the whole centre by mistake.</summary>
    public const int MaxChildren = 30;

    public async Task<AttendanceResult> SaveAsync(Guid centreId, ClassroomPhotoUpload upload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        if (!MayUse(centreId))
        {
            return AttendanceResult.Refuse(Words.Of("You can't add photos at this centre."));
        }
        var now = time.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Photos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == upload.Id, cancellationToken) is { } stored)
        {
            return stored.CentreId == centreId
                ? new AttendanceResult(AttendanceOutcome.AlreadyStored)
                : AttendanceResult.Refuse(Words.Of("Another photo was already stored with this id."));
        }

        var childIds = upload.ChildIds.Distinct().ToList();
        var caption = string.IsNullOrWhiteSpace(upload.Caption) ? null : upload.Caption.Trim();
        if (await CheckAsync(db, centreId, upload, childIds, caption, now, cancellationToken) is { } problem)
        {
            return AttendanceResult.Refuse(problem);
        }

        byte[] jpeg;
        try
        {
            jpeg = PhotoProcessor.Process(upload.Image, PhotoProcessor.ClassroomMaxSide);
        }
        catch (PhotoRefusedException refused)
        {
            return AttendanceResult.Refuse(refused.Message);
        }

        var centre = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == centreId, cancellationToken);
        var photo = new Photo
        {
            Id = upload.Id,
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            RoomId = upload.RoomId,
            Caption = caption,
            TakenAtUtc = upload.TakenAtUtc.ToUniversalTime(),
            ReceivedAtUtc = now,
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
            TabletId = TabletClaims.TabletIdOf(currentUser.User),
            RecordedByStaffMemberId = TabletClaims.StaffMemberIdOf(currentUser.User),
        };
        photo.Tags.AddRange(childIds.Select(id => new PhotoTag
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, PhotoId = photo.Id, ChildId = id,
        }));
        db.Photos.Add(photo);

        // The file first, then the rows: a row never names a missing file. If the rows fail, the file goes.
        await store.SaveAsync(centre.OrganisationId, photo.Id, jpeg, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 })
        {
            // 2627: the same photo arrived twice at once, and the other send stored it first. Its
            // file has the same id, so it stays.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            return await again.Photos.AsNoTracking().AnyAsync(p => p.Id == upload.Id && p.CentreId == centreId, cancellationToken)
                ? new AttendanceResult(AttendanceOutcome.AlreadyStored)
                : AttendanceResult.Refuse(Words.Of("Another photo was already stored with this id."));
        }
        catch
        {
            await store.DeleteAsync(centre.OrganisationId, photo.Id, CancellationToken.None);
            throw;
        }
        changes?.Publish(centreId);
        return new AttendanceResult(AttendanceOutcome.Stored);
    }

    /// <summary>Takes a photo out: its rows and its file. Removing one already gone is safe.</summary>
    public async Task<AttendanceResult> RemoveAsync(Guid centreId, Guid photoId, CancellationToken cancellationToken = default)
    {
        if (!MayUse(centreId))
        {
            return AttendanceResult.Refuse(Words.Of("You can't remove photos at this centre."));
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var photo = await db.Photos.Include(p => p.Tags).Include(p => p.Likes).Include(p => p.Comments).AsSplitQuery()
            .SingleOrDefaultAsync(p => p.Id == photoId && p.CentreId == centreId, cancellationToken);
        if (photo is null)
        {
            return new AttendanceResult(AttendanceOutcome.AlreadyStored);
        }
        // Each tag, like and comment is removed on its own, so the audit log names every child the
        // photo was of and keeps what families said about it.
        db.PhotoTags.RemoveRange(photo.Tags);
        db.PhotoLikes.RemoveRange(photo.Likes);
        db.PhotoComments.RemoveRange(photo.Comments);
        db.Photos.Remove(photo);
        await db.SaveChangesAsync(cancellationToken);
        await store.DeleteAsync(photo.OrganisationId, photo.Id, CancellationToken.None);
        changes?.Publish(centreId);
        return new AttendanceResult(AttendanceOutcome.Stored);
    }

    /// <summary>
    /// A centre's photos taken between two instants, in the order they were taken, with the
    /// children in each and every family's likes and comments, which the centre's staff see.
    /// </summary>
    internal static async Task<List<Photo>> PhotosInAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken) =>
        await db.Photos.AsNoTracking()
            .Where(p => p.CentreId == centreId && p.TakenAtUtc >= from && p.TakenAtUtc < until)
            .Include(p => p.Tags)
            .Include(p => p.Likes)
            .Include(p => p.Comments)
            .AsSplitQuery()
            .OrderBy(p => p.TakenAtUtc).ThenBy(p => p.ReceivedAtUtc)
            .ToListAsync(cancellationToken);

    /// <summary>Staff who see children at the centre, or a classroom tablet of that centre unlocked with a staff PIN.</summary>
    private bool MayUse(Guid centreId) =>
        ChildrenAccess.CanSee(currentUser.User, centreId) || TabletClaims.CentreIdOf(currentUser.User) == centreId;

    /// <summary>What is wrong with a photo, in words, or null when it can be stored.</summary>
    private static async Task<string?> CheckAsync(
        AlagaDbContext db, Guid centreId, ClassroomPhotoUpload upload, List<Guid> childIds, string? caption, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (upload.TakenAtUtc > now + AttendanceService.MaxClockAhead)
        {
            return Words.Of("The photo's time is later than now. Check the device's clock.");
        }
        if (childIds.Count == 0)
        {
            return Words.Of("Choose the children in the photo.");
        }
        if (childIds.Count > MaxChildren)
        {
            return Words.Of("A photo can show at most {0} children.", MaxChildren);
        }
        if (caption is { Length: > Photo.MaxCaptionLength })
        {
            return Words.Of("The caption is too long. Keep it under {0} characters.", Photo.MaxCaptionLength);
        }

        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return Words.Of("Centre not found.");
        }
        if (upload.RoomId is { } roomId && !await db.Rooms.AnyAsync(r => r.Id == roomId && r.CentreId == centreId, cancellationToken))
        {
            return Words.Of("That room isn't at this centre.");
        }
        var children = await db.Children.AsNoTracking()
            .Where(c => childIds.Contains(c.Id) && c.CentreId == centreId)
            .Select(c => new { c.Id, Name = string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName })
            .ToListAsync(cancellationToken);
        if (children.Count != childIds.Count)
        {
            return Words.Of("A child in the photo isn't at this centre.");
        }

        // A photo is of a day at the centre: only children checked in that day can be in it.
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(upload.TakenAtUtc, zone).DateTime);
        var (from, until) = AttendanceService.DayInUtc(day, zone);
        var checkedIn = await ReportService.CheckedInAsync(db, centreId, from, until, childId: null, cancellationToken);
        var absent = children.Where(c => !checkedIn.Contains(c.Id)).Select(c => c.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return absent.Count == 0
            ? null
            : absent.Count == 1
                ? Words.Of("{0} isn't checked in today, so can't be in a photo.", absent[0])
                : Words.Of("{0} aren't checked in today, so can't be in a photo.", string.Join(", ", absent));
    }
}
