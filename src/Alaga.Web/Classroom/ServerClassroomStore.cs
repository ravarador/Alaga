using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.CentreCalendars;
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
    Observations.ObservationService? observations = null,
    AttendanceNoticeService? notices = null,
    IndividualPlans.IndividualPlanService? plans = null) : IClassroomStore
{
    /// <summary>What a tablet shows when its session has ended: it was locked, or the person can't unlock it any more.</summary>
    internal static string LockedMessage => Words.Of("This tablet was locked or is no longer registered.");

    public async Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default)
    {
        var centreId = await RequireSessionAsync(cancellationToken);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new ClassroomLockedException(LockedMessage);
        var today = attendance.TodayAt(centre);

        var rooms = await CentreDay.RoomsAsync(db, centreId, cancellationToken);
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new
            {
                c.Id, c.FirstName, c.LastName, c.PreferredName, c.RoomId, c.DateOfBirth, c.StartDate, c.ProfilePhotoId,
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
        var mayLeave = await LeavingPermissionService.StandingAtAsync(db, centreId, cancellationToken);
        // What families said about today, and when each child usually comes (gaps in the plan, task 2).
        var said = await AttendanceNoticeService.StandingAsync(db, centreId, today, today, cancellationToken);
        var calendar = await CalendarService.OfAsync(db, centreId, today, today.AddDays(CalendarService.TabletDaysAhead), cancellationToken);
        var expected = CentreToday.Expected(
            children.Select(c => (c.Id, c.StartDate, c.RoomId)), await ChildScheduleService.AllAsync(db, children.Select(c => c.Id).ToList(), cancellationToken), today,
            calendar);
        var staff = await CentreDay.StaffAsync(db, centre, today, cancellationToken);
        var rules = await CentreDay.RulesAsync(db, centre.Province, today, cancellationToken);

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
            rooms,
            children
                .Select(c => new ClassroomChild(
                    c.Id,
                    CentreDay.ChildName(c.FirstName, c.PreferredName, c.LastName),
                    c.RoomId, c.DateOfBirth,
                    ChildrenService.BadgesFor(c.Alerts.Select(a => (a.Name, a.IsSevere, a.Kind))),
                    PhotoFor(centre.OrganisationId, c.ProfilePhotoId),
                    NamedPickups.With(
                        pickup[c.Id]
                            .OrderBy(l => l.Pickup)
                            .ThenByDescending(l => l.IsGuardian)
                            .ThenBy(l => l.FullName, StringComparer.CurrentCultureIgnoreCase)
                            .Select(l => new PickupPerson(
                                l.ContactId, l.FullName, l.Relationship, StatusOf(l.Pickup), l.PickupNote, l.Phone,
                                PhotoFor(centre.OrganisationId, l.ProfilePhotoId)))
                            .ToList(),
                        DayNotices.On(said[c.Id], today)),
                    NoPhotos: !withConsent.Contains(c.Id),
                    Leaving: mayLeave[c.Id].Select(l => new MayLeave(l.LeavesFor, l.LeavesAt!.Value, l.How, l.GivenBy)).ToList(),
                    Usual: CentreToday.VisitsOf(expected, c.Id)))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            staff,
            rules,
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
                : null,
            said.SelectMany(s => s).ToList(),
            await Outings.OutingService.ForTabletAsync(db, centreId, today, cancellationToken),
            await IndividualPlans.IndividualPlanService.ForTabletAsync(db, centreId, cancellationToken),
            calendar.Entries);
    }

    public async Task<ClassroomSaveResult> SaveAsync(ClassroomEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var centreId = await RequireSessionAsync(cancellationToken);
        var result = await attendance.RecordAsync(
            new AttendanceInput(
                entry.Id, centreId, entry.Kind, entry.OccurredAtUtc,
                entry.ChildId, entry.StaffMemberId, entry.RoomId, entry.Note, PickedUpBy: entry.PickedUpBy, LeftFor: entry.LeftFor),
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

    /// <summary>What staff found out about a child who isn't here, or still is (gaps in the plan, task 2), through <see cref="AttendanceNoticeService"/>.</summary>
    public async Task<ClassroomSaveResult> SaveNoticeAsync(AttendanceNoticeRecord notice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var centreId = await RequireSessionAsync(cancellationToken);
        if (notices is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("This can't be written down here."));
        }
        return await notices.RecordAsync(centreId, notice, cancellationToken) is { } problem
            ? ClassroomSaveResult.Refuse(problem)
            : ClassroomSaveResult.Ok;
    }

    /// <summary>That the person who unlocked the tablet read a child's plan (gaps in the plan, task 6), through <see cref="IndividualPlans.IndividualPlanService"/>.</summary>
    public async Task<ClassroomSaveResult> ReadPlanAsync(Guid planId, Guid staffMemberId, CancellationToken cancellationToken = default)
    {
        var centreId = await RequireSessionAsync(cancellationToken);
        if (plans is null)
        {
            return ClassroomSaveResult.Refuse(Words.Of("This can't be written down here."));
        }
        return await plans.ReadOnTabletAsync(centreId, planId, staffMemberId, cancellationToken) is { } problem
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
