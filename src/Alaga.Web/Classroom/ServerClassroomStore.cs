using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Menus;
using Alaga.Web.Photos;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Classroom;

/// <summary>
/// The classroom store on the web (Milestone 1.2, task 5): the unlocked tablet's centre, read and
/// written on the server through the signed-in tenant scope. Every call checks that the tablet
/// session is still valid, so a tablet revoked or a PIN removed stops working at the next tap,
/// not only at the next page load. Entries go through <see cref="AttendanceService"/>, which keeps
/// the first copy of an entry sent twice and audits it under the staff member and the tablet.
/// </summary>
public sealed class ServerClassroomStore(
    IDbContextFactory<AlagaDbContext> dbFactory,
    CurrentUser currentUser,
    AttendanceService attendance,
    TabletService tablets,
    ClassroomChanges? changes = null,
    PhotoLinks? photos = null,
    ReportService? reports = null,
    ClassroomPhotoService? classroomPhotos = null,
    Messages.MessageService? messages = null,
    Incidents.IncidentService? incidents = null,
    Medications.MedicationService? medications = null,
    Observations.ObservationService? observations = null) : IClassroomStore
{
    private static string LockedMessage => Words.Of("This tablet was locked or is no longer registered.");

    public async Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default)
    {
        var centreId = await RequireSessionAsync(cancellationToken);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new ClassroomLockedException(LockedMessage);
        var today = attendance.TodayAt(centre);

        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.CentreId == centreId)
            .OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.AgeGroup, r.LicensedCapacity, r.RestPeriodStartsAt, r.RestPeriodMinutes, r.SleepCheckMinutes })
            .ToListAsync(cancellationToken);
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new
            {
                c.Id, c.FirstName, c.LastName, c.PreferredName, c.RoomId, c.DateOfBirth, c.ProfilePhotoId,
                Alerts = c.HealthAlerts.Select(a => new { a.Name, a.IsSevere, a.Kind }).ToList(),
            })
            .ToListAsync(cancellationToken);
        // The pickup list, for check-out (task 7): who may, who isn't on the list, and who may not.
        var pickup = (await db.ChildContacts.AsNoTracking()
            .Where(l => l.Child.CentreId == centreId)
            .Select(l => new
            {
                l.ChildId, l.ContactId, l.Relationship, l.IsGuardian, l.Pickup, l.PickupNote,
                l.Contact.FullName, l.Contact.Phone, l.Contact.ProfilePhotoId,
            })
            .ToListAsync(cancellationToken))
            .ToLookup(l => l.ChildId);
        // Other staff, such as a cook, don't sign in to a room (a known gap for R6).
        var staff = await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == centreId && s.Kind != StaffKind.Other && (s.EndDate == null || s.EndDate >= today))
            .OrderBy(s => s.FullName)
            .Select(s => new { s.Id, s.FullName, s.Kind, s.Qualification, s.StartDate, s.TurnsEighteenOn })
            .ToListAsync(cancellationToken);
        // Alberta: who may be alone with the children yet. The tablet gets the answer, not the reason.
        var credentials = centre.Province == Provinces.Alberta
            ? await Staff.StaffCredentialService.AllAsync(db, staff.Select(s => s.Id).ToList(), cancellationToken)
            : [];
        bool MayBeAlone(Guid id, Staff.StaffFacts facts) =>
            facts.Province != Provinces.Alberta || Staff.AlbertaStaffRules.MayBeAlone(facts, credentials.GetValueOrDefault(id) ?? [], today);
        var pack = await db.RulePacks.AsNoTracking()
            .Include(p => p.RatioRules)
            .Where(p => p.Province == centre.Province && p.EffectiveFrom <= today && (p.EffectiveTo == null || p.EffectiveTo >= today))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"No rule pack covers {centre.Province} on {today:yyyy-MM-dd}.");

        var withConsent = await PhotoConsents.GivenAsync(db, children.Select(c => c.Id).ToList(), cancellationToken);
        var day = await attendance.DayAsync(centreId, today, cancellationToken);
        var reportEntries = reports is null ? [] : await reports.EntriesAsync(centreId, today, cancellationToken);
        var menu = await MenuService.DayAsync(db, centreId, today, cancellationToken);
        var (dayFrom, dayUntil) = AttendanceService.DayInUtc(today, CentreTime.Zone(centre.TimeZoneId));
        var dayPhotos = (await ClassroomPhotoService.PhotosInAsync(db, centreId, dayFrom, dayUntil, cancellationToken))
            .Select(p => new ClassroomPhoto(
                p.Id, p.TakenAtUtc, p.Caption, p.Tags.Select(t => t.ChildId).ToList(), PhotoFor(p.OrganisationId, p.Id),
                p.Likes.Select(l => new ClassroomPhotoReaction(l.ChildId, l.Name, null, l.LikedAtUtc))
                    .Concat(p.Comments.Select(c => new ClassroomPhotoReaction(c.ChildId, c.Name, c.Text, c.CommentedAtUtc)))
                    .OrderBy(r => r.AtUtc)
                    .ToList()))
            .ToList();
        var (dayMedications, dayDoses) = await Medications.MedicationService.DayAsync(db, centreId, today, dayFrom, dayUntil, cancellationToken);
        return new ClassroomDay(
            centre.Id, centre.Name, today, centre.TimeZoneId,
            new ProgramDay(centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours),
            rooms.Select(r => new ClassroomRoom(
                r.Id, r.Name, r.AgeGroup, r.LicensedCapacity,
                r is { RestPeriodStartsAt: { } starts, RestPeriodMinutes: { } minutes } ? new RestPeriod(starts, minutes) : null,
                r.SleepCheckMinutes)).ToList(),
            children
                .Select(c => new ClassroomChild(
                    c.Id,
                    $"{(string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName)} {c.LastName}",
                    c.RoomId, c.DateOfBirth,
                    ChildrenService.BadgesFor(c.Alerts.Select(a => (a.Name, a.IsSevere, a.Kind))),
                    PhotoFor(centre.OrganisationId, c.ProfilePhotoId),
                    pickup[c.Id]
                        .OrderBy(l => l.Pickup)
                        .ThenByDescending(l => l.IsGuardian)
                        .ThenBy(l => l.FullName, StringComparer.CurrentCultureIgnoreCase)
                        .Select(l => new PickupPerson(
                            l.ContactId, l.FullName, l.Relationship, StatusOf(l.Pickup), l.PickupNote, l.Phone,
                            PhotoFor(centre.OrganisationId, l.ProfilePhotoId)))
                        .ToList(),
                    NoPhotos: !withConsent.Contains(c.Id)))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            staff.Select(s => new ClassroomStaff(
                s.Id, s.FullName, AdultKindOf(s.Kind), StaffQualifications.IsQualified(s.Qualification),
                IsAdult: s.TurnsEighteenOn is null || s.TurnsEighteenOn <= today,
                MayBeAlone: MayBeAlone(s.Id, new(centre.Province, s.Kind, s.Qualification, s.StartDate, TurnsEighteenOn: s.TurnsEighteenOn)))).ToList(),
            GuardRuleBook.ToGuardRules(pack, pack.RatioRules),
            TabletClaims.StaffMemberIdOf(currentUser.User),
            day.Events,
            reportEntries,
            menu,
            dayPhotos,
            await Messages.MessageService.UnreadAsync(db, centreId, cancellationToken),
            await Incidents.IncidentService.IncidentsInAsync(db, centreId, dayFrom, dayUntil, cancellationToken),
            dayMedications,
            dayDoses,
            EmergencyRecordRules.AppliesIn(centre.Province)
                ? (await Safety.EmergencyRecordService.RecordsAsync(db, centreId, today, cancellationToken)).Select(r => r.Record).ToList()
                : null);
    }

    public async Task<ClassroomSaveResult> SaveAsync(ClassroomEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var centreId = await RequireSessionAsync(cancellationToken);
        var result = await attendance.RecordAsync(
            new AttendanceInput(
                entry.Id, centreId, entry.Kind, entry.OccurredAtUtc,
                entry.ChildId, entry.StaffMemberId, entry.RoomId, entry.Note, PickedUpByContactId: entry.PickedUpBy),
            cancellationToken);
        return result.Outcome == AttendanceOutcome.Refused
            ? ClassroomSaveResult.Refuse(result.Reason ?? Words.Of("The server refused it."))
            : ClassroomSaveResult.Ok;
    }

    /// <summary>A daily report entry (Milestone 1.3, task 2), through <see cref="ReportService"/>, which keeps the first copy of an entry sent twice.</summary>
    public async Task<ClassroomSaveResult> SaveReportAsync(ReportEntryRecord entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var centreId = await RequireSessionAsync(cancellationToken);
        if (reports is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("Daily reports aren't available here."));
        }
        var result = await reports.RecordAsync(
            new ReportEntryInput(
                entry.Id, centreId, entry.ChildId, entry.Kind, entry.OccurredAtUtc, entry.ReplacesEntryId,
                entry.Meal, entry.Eaten, entry.Text, entry.AmountMl, entry.StartedAtUtc, entry.EndedAtUtc,
                entry.Bathroom, entry.Mood, entry.TemperatureC, entry.Supply, entry.Position),
            cancellationToken);
        return result.Outcome == AttendanceOutcome.Refused
            ? ClassroomSaveResult.Refuse(result.Reason ?? Words.Of("The server refused it."))
            : ClassroomSaveResult.Ok;
    }

    /// <summary>A photo and the children in it (Milestone 1.4, task 2), through <see cref="ClassroomPhotoService"/>.</summary>
    public async Task<ClassroomSaveResult> SavePhotoAsync(ClassroomPhotoUpload photo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var centreId = await RequireSessionAsync(cancellationToken);
        if (classroomPhotos is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("Photos aren't available here."));
        }
        var result = await classroomPhotos.SaveAsync(centreId, photo, cancellationToken);
        return result.Outcome == AttendanceOutcome.Refused
            ? ClassroomSaveResult.Refuse(result.Reason ?? Words.Of("The server refused it."))
            : ClassroomSaveResult.Ok;
    }

    public async Task<ClassroomSaveResult> RemovePhotoAsync(Guid photoId, CancellationToken cancellationToken = default)
    {
        var centreId = await RequireSessionAsync(cancellationToken);
        if (classroomPhotos is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("Photos aren't available here."));
        }
        var result = await classroomPhotos.RemoveAsync(centreId, photoId, cancellationToken);
        return result.Outcome == AttendanceOutcome.Refused
            ? ClassroomSaveResult.Refuse(result.Reason ?? Words.Of("The server refused it."))
            : ClassroomSaveResult.Ok;
    }

    /// <summary>A child's conversation with their family (Milestone 1.5, task 1), through <see cref="Messages.MessageService"/>.</summary>
    public async Task<IReadOnlyList<ConversationMessage>> LoadMessagesAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await RequireSessionAsync(cancellationToken);
        return messages is null ? [] : await messages.ForCentreAsync(childId, cancellationToken) ?? [];
    }

    public async Task<ClassroomSaveResult> SendMessageAsync(Guid childId, string text, CancellationToken cancellationToken = default)
    {
        await RequireSessionAsync(cancellationToken);
        if (messages is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("Messages aren't available here."));
        }
        return await messages.SendFromCentreAsync(childId, text, cancellationToken) is { } problem
            ? ClassroomSaveResult.Refuse(problem)
            : ClassroomSaveResult.Ok;
    }

    /// <summary>An incident report (Milestone 1.6, task 1), through <see cref="Incidents.IncidentService"/>.</summary>
    public async Task<ClassroomSaveResult> SaveIncidentAsync(IncidentRecord incident, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incident);
        var centreId = await RequireSessionAsync(cancellationToken);
        if (incidents is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("Incident reports aren't available here."));
        }
        return await incidents.RecordAsync(centreId, incident, cancellationToken) is { } problem
            ? ClassroomSaveResult.Refuse(problem)
            : ClassroomSaveResult.Ok;
    }

    /// <summary>A dose of medication (Milestone 1.6, task 5), through <see cref="Medications.MedicationService"/>.</summary>
    public async Task<ClassroomSaveResult> SaveDoseAsync(MedicationDoseRecord dose, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dose);
        var centreId = await RequireSessionAsync(cancellationToken);
        if (medications is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("Medication isn't available here."));
        }
        return await medications.RecordDoseAsync(centreId, dose, cancellationToken) is { } problem
            ? ClassroomSaveResult.Refuse(problem)
            : ClassroomSaveResult.Ok;
    }

    /// <summary>An observation (Milestone 3.1, task 2), through <see cref="Observations.ObservationService"/>.</summary>
    public async Task<ClassroomSaveResult> SaveObservationAsync(ClassroomObservation observation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var centreId = await RequireSessionAsync(cancellationToken);
        if (observations is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("Observations aren't available here."));
        }
        return await observations.RecordAsync(centreId, observation, classroomPhotos, cancellationToken) is { } problem
            ? ClassroomSaveResult.Refuse(problem)
            : ClassroomSaveResult.Ok;
    }

    public IDisposable WatchChanges(Func<Task> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        return changes is not null && TabletClaims.CentreIdOf(currentUser.User) is { } centreId
            ? changes.Watch(centreId, onChanged)
            : NoWatcher.Instance;
    }

    private sealed class NoWatcher : IDisposable
    {
        public static readonly NoWatcher Instance = new();

        public void Dispose()
        {
        }
    }

    /// <summary>A photo link made for this tablet, which works for 15 minutes; the screen reloads well before then.</summary>
    private string? PhotoFor(Guid organisationId, Guid? photoId) =>
        photos?.For(currentUser.User, organisationId, photoId);

    public static PickupStatus StatusOf(PickupPermission permission) => permission switch
    {
        PickupPermission.MayPickUp => PickupStatus.MayPickUp,
        PickupPermission.MayNotPickUp => PickupStatus.MayNotPickUp,
        _ => PickupStatus.NotOnPickupList,
    };

    /// <summary>
    /// What a staff member is for counting (ratio-spec R3). The staff record has one kind for a
    /// student who isn't an employee and a volunteer; both never count and are never left alone
    /// with children, so the guard treats them as a volunteer.
    /// </summary>
    public static AdultKind AdultKindOf(StaffKind kind) => kind switch
    {
        StaffKind.Employee => AdultKind.Employee,
        StaffKind.Supervisor => AdultKind.Supervisor,
        StaffKind.StudentEmployee => AdultKind.EmployeeStudent,
        StaffKind.DutyParent => AdultKind.DutyParent,
        StaffKind.ResourceConsultant => AdultKind.ResourceConsultant,
        StaffKind.StudentOrVolunteer => AdultKind.Volunteer,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind of staff doesn't sign in to a room."),
    };

    /// <summary>The centre of the tablet unlocked now, or <see cref="ClassroomLockedException"/>.</summary>
    private async Task<Guid> RequireSessionAsync(CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        if (TabletClaims.CentreIdOf(user) is not { } centreId || !await tablets.IsSessionValidAsync(user, cancellationToken))
        {
            throw new ClassroomLockedException(LockedMessage);
        }
        return centreId;
    }
}
