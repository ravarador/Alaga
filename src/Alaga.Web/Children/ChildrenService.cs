using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Children;

public sealed record RoomChoice(Guid Id, string Name);

/// <summary>One child on the children list.</summary>
/// <param name="NeedsPlan">Whether a severe alert calls for an individualized plan that isn't there (gaps in the plan, task 6).</param>
public sealed record ChildListRow(
    Guid Id, string DisplayName, string AgeText,
    IReadOnlyList<HealthBadge> Badges, IReadOnlyList<string> MayNotPickUp, string? PhotoUrl = null, bool NoPhotos = false,
    ImmunizationState? Immunization = null, bool NeedsPlan = false);

/// <summary>A room on the children list, or the children with no room yet (<see cref="RoomId"/> null).</summary>
public sealed record RoomChildren(Guid? RoomId, string Name, IReadOnlyList<ChildListRow> Children);

public sealed record CentreChildren(
    Guid CentreId, string CentreName, bool CanManage,
    IReadOnlyList<RoomChoice> RoomChoices, IReadOnlyList<RoomChildren> Rooms);

public sealed record ContactRow(
    Guid LinkId, Guid ContactId, string FullName, string? Phone, string? Email,
    string Relationship, bool IsGuardian, bool IsEmergencyContact,
    PickupPermission Pickup, string? PickupNote, string? PhotoUrl = null);

public sealed record AlertRow(Guid Id, HealthAlertKind Kind, string Name, bool IsSevere, string? Instructions);

/// <summary>
/// The signed enrollment forms the child started from (Milestone 2.5, task 5): the care days, the
/// family's answer about sunscreen and other skin products (the written authorization O. Reg.
/// 137/15, s. 40(4)(a) requires), and, for the centre's managers, the signed PDF.
/// </summary>
public sealed record ChildEnrollment(
    Guid FormId, string SignedByName, DateTimeOffset SignedAtUtc, CareDays Days, bool? SkinProductsAllowed, bool CanDownload);

/// <param name="TimeZoneId">The centre's time zone, which the page's times are shown in.</param>
/// <param name="Province">The centre's province, whose rules the page names.</param>
/// <param name="Today">The date at the centre now.</param>
public sealed record ChildDetails(
    Guid Id, Guid CentreId, string CentreName, string TimeZoneId, string Province, DateOnly Today, Guid? RoomId, string? RoomName,
    string FirstName, string LastName, string? PreferredName, DateOnly DateOfBirth, DateOnly? StartDate,
    string DisplayName, string AgeText, bool CanManage,
    IReadOnlyList<RoomChoice> RoomChoices, IReadOnlyList<ContactRow> Contacts, IReadOnlyList<AlertRow> Alerts,
    string? PhotoUrl = null, IReadOnlyList<PhotoConsentRow>? PhotoConsentHistory = null, ChildEnrollment? Enrollment = null,
    IReadOnlyList<ImmunizationRow>? ImmunizationHistory = null, ImmunizationState? Immunization = null)
{
    /// <summary>The centre's time zone.</summary>
    public TimeZoneInfo Zone => CentreTime.Zone(TimeZoneId);

    /// <summary>The immunization records and exemptions, latest first (Milestone 2.6, task 3).</summary>
    public IReadOnlyList<ImmunizationRow> Immunizations => ImmunizationHistory ?? [];

    /// <summary>The family's answers about photos, latest first (Milestone 1.4, task 1).</summary>
    public IReadOnlyList<PhotoConsentRow> PhotoConsents => PhotoConsentHistory ?? [];

    /// <summary>The answer that stands, or null when the family hasn't been asked.</summary>
    public PhotoConsentRow? PhotoConsent => PhotoConsents.Count == 0 ? null : PhotoConsents[0];

    /// <summary>True unless the family gave consent: the child's photos aren't shared.</summary>
    public bool NoPhotos => PhotoConsent is not { IsGiven: true };

    public IReadOnlyList<HealthBadge> Badges { get; } = ChildrenService.BadgesFor(Alerts.Select(a => (a.Name, a.IsSevere, a.Kind)));

    public IReadOnlyList<string> MayNotPickUp { get; } =
        Contacts.Where(c => c.Pickup == PickupPermission.MayNotPickUp).Select(c => c.FullName).ToList();
}

public sealed record ChildInput(
    Guid CentreId, Guid? RoomId, string? FirstName, string? LastName, string? PreferredName,
    DateOnly? DateOfBirth, DateOnly? StartDate);

public sealed record ContactInput(
    string? FullName, string? Phone, string? Email, string? Relationship,
    bool IsGuardian, bool IsEmergencyContact, PickupPermission Pickup, string? PickupNote);

public sealed record AlertInput(HealthAlertKind Kind, string? Name, bool IsSevere, string? Instructions);

/// <summary>
/// Reads and changes children, their contacts and their health alerts for the signed-in person
/// (Milestone 1.1, task 2). Every change is checked against <see cref="ChildrenAccess"/> here,
/// not only hidden on screen, and goes through the tenant-scoped context, so another
/// organisation's rows can't be read and each change lands in the audit log under their name.
/// </summary>
public sealed class ChildrenService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time,
    PhotoLinks photoLinks, IPhotoStore photoStore)
{
    /// <summary>The date now at a centre in this time zone: ages and due days are counted on it.</summary>
    public DateOnly TodayAt(string timeZoneId) => CentreTime.DayAt(time.GetUtcNow(), timeZoneId);

    /// <summary>The centres this person may see children at, each with its children by room.</summary>
    public async Task<IReadOnlyList<CentreChildren>> LoadListAsync(CancellationToken cancellationToken = default)
    {
        var user = currentUser.User;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking()
                .Include(c => c.Rooms)
                .OrderBy(c => c.Name)
                .ToListAsync(cancellationToken))
            .Where(c => ChildrenAccess.CanSee(user, c.Id))
            .ToList();
        var centreIds = centres.Select(c => c.Id).ToList();

        var children = await db.Children.AsNoTracking()
            .Where(c => centreIds.Contains(c.CentreId))
            .Include(c => c.HealthAlerts)
            .Include(c => c.Contacts.Where(l => l.Pickup == PickupPermission.MayNotPickUp)).ThenInclude(l => l.Contact)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        var withConsent = await PhotoConsents.GivenAsync(db, children.Select(c => c.Id).ToList(), cancellationToken);
        var immunizations = await ImmunizationRules.LatestAsync(db, children.Select(c => c.Id).ToList(), cancellationToken);
        var withPlan = (await db.IndividualPlans.AsNoTracking().Where(p => p.EndedAtUtc == null).Select(p => p.ChildId).ToListAsync(cancellationToken)).ToHashSet();
        var result = new List<CentreChildren>();
        foreach (var centre in centres)
        {
            var today = TodayAt(centre.TimeZoneId);
            var rooms = centre.Rooms
                .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(r => new RoomChoice(r.Id, r.Name))
                .ToList();
            var atCentre = children.Where(c => c.CentreId == centre.Id).ToList();

            var groups = rooms
                .Select(r => new RoomChildren(r.Id, r.Name, Rows(atCentre.Where(c => c.RoomId == r.Id), today, centre.Province, user, withConsent, immunizations, withPlan)))
                .ToList();
            var noRoom = atCentre.Where(c => c.RoomId is null).ToList();
            if (noRoom.Count > 0)
            {
                groups.Add(new RoomChildren(null, Words.Of("No room yet"), Rows(noRoom, today, centre.Province, user, withConsent, immunizations, withPlan)));
            }

            result.Add(new CentreChildren(centre.Id, centre.Name, ChildrenAccess.CanManage(user, centre.Id), rooms, groups));
        }
        return result;
    }

    /// <summary>One child, or null when there is none this person may see.</summary>
    public async Task<ChildDetails?> LoadChildAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        var user = currentUser.User;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.AsNoTracking()
            .Include(c => c.Centre).ThenInclude(c => c.Rooms)
            .Include(c => c.Room)
            .Include(c => c.HealthAlerts)
            .Include(c => c.Contacts).ThenInclude(l => l.Contact)
            .AsSplitQuery()
            .SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(user, child.CentreId))
        {
            return null;
        }

        var contacts = child.Contacts
            .OrderByDescending(l => l.IsGuardian)
            .ThenBy(l => l.Contact.FullName, StringComparer.CurrentCultureIgnoreCase)
            .Select(l => new ContactRow(
                l.Id, l.ContactId, l.Contact.FullName, l.Contact.Phone, l.Contact.Email,
                l.Relationship, l.IsGuardian, l.IsEmergencyContact, l.Pickup, l.PickupNote,
                photoLinks.For(user, l.OrganisationId, l.Contact.ProfilePhotoId)))
            .ToList();
        var alerts = child.HealthAlerts
            .OrderByDescending(a => a.IsSevere)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new AlertRow(a.Id, a.Kind, a.Name, a.IsSevere, a.Instructions))
            .ToList();
        var rooms = child.Centre.Rooms
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new RoomChoice(r.Id, r.Name))
            .ToList();
        var answers = await db.PhotoConsents.AsNoTracking()
            .Where(c => c.ChildId == childId)
            .OrderByDescending(c => c.RecordedAtUtc).ThenByDescending(c => c.Id)
            .ToListAsync(cancellationToken);
        var enrollment = await db.EnrollmentForms.AsNoTracking()
            .Where(f => f.PlaceOffer.ChildId == childId && f.SignedAtUtc != null)
            .Select(f => new { f.Id, f.SignedByName, f.SignedAtUtc, f.PlaceOffer.Days, f.SkinProductsAllowed })
            .FirstOrDefaultAsync(cancellationToken);
        var immunizations = await db.ImmunizationRecords.AsNoTracking()
            .Where(r => r.ChildId == childId)
            .OrderByDescending(r => r.RecordedAtUtc).ThenByDescending(r => r.Id)
            .Select(r => new ImmunizationRow(r.Status, r.ReceivedOn, r.NextDueOn, r.Note, r.RecordedAtUtc, r.RecordedByName))
            .ToListAsync(cancellationToken);
        var recorderIds = answers.Select(a => a.RecordedByUserId).OfType<Guid>().Distinct().ToList();
        var recorders = recorderIds.Count == 0
            ? []
            : await db.Users.AsNoTracking().Where(u => recorderIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);

        var today = TodayAt(child.Centre.TimeZoneId);
        return new ChildDetails(
            child.Id, child.CentreId, child.Centre.Name, child.Centre.TimeZoneId, child.Centre.Province, today, child.RoomId, child.Room?.Name,
            child.FirstName, child.LastName, child.PreferredName, child.DateOfBirth, child.StartDate,
            child.DisplayName, ChildRules.AgeText(child.DateOfBirth, today),
            ChildrenAccess.CanManage(user, child.CentreId), rooms, contacts, alerts,
            photoLinks.For(user, child.OrganisationId, child.ProfilePhotoId),
            answers.Select(a => new PhotoConsentRow(
                a.IsGiven, a.GivenBy, a.RecordedAtUtc, a.RecordedByUserId is { } by ? recorders.GetValueOrDefault(by) : null)).ToList(),
            enrollment is null
                ? null
                : new ChildEnrollment(
                    enrollment.Id, enrollment.SignedByName!, enrollment.SignedAtUtc!.Value, enrollment.Days, enrollment.SkinProductsAllowed,
                    Setup.SetupAccess.CanManageEnrollment(user, child.CentreId)),
            immunizations,
            ImmunizationRules.StateOf(immunizations.FirstOrDefault(), child.StartDate, today, child.Centre.Province));
    }

    /// <summary>
    /// Records a child's immunization record or exemption (Milestone 2.6, task 3), as a new row:
    /// earlier ones are kept. Only people who manage the child's centre may. Nothing when saved;
    /// otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> RecordImmunizationAsync(
        Guid childId, ImmunizationStatus status, DateOnly? receivedOn, DateOnly? nextDueOn, string? note, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await FindChildAsync(db, childId, cancellationToken);
        var centre = await db.Centres.Where(c => c.Id == child.CentreId).Select(c => new { c.TimeZoneId, c.Province }).SingleAsync(cancellationToken);
        var problems = ImmunizationRules.Check(status, receivedOn, nextDueOn, note, TodayAt(centre.TimeZoneId), centre.Province);
        if (problems.Count > 0)
        {
            return problems;
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        db.ImmunizationRecords.Add(new ImmunizationRecord
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            ChildId = child.Id,
            Status = status,
            ReceivedOn = receivedOn!.Value,
            NextDueOn = status == ImmunizationStatus.Record ? nextDueOn : null,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = name[..Math.Min(name.Length, ImmunizationRecord.MaxNameLength)],
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>
    /// Records the family's answer about sharing photos of the child (Milestone 1.4, task 1), as a
    /// new row: earlier answers are kept. Only people who manage the child's centre may.
    /// </summary>
    /// <param name="givenBy">Who in the family answered, and how: "Ana Santos, on the enrolment form".</param>
    public async Task RecordPhotoConsentAsync(Guid childId, bool isGiven, string? givenBy, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await FindChildAsync(db, childId, cancellationToken);
        db.PhotoConsents.Add(new PhotoConsent
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            ChildId = child.Id,
            IsGiven = isGiven,
            GivenBy = ChildRules.CleanName(givenBy, Words.Of("who in the family answered"), PhotoConsent.MaxGivenByLength),
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Sets the child's profile photo from an uploaded file (task 5). The upload is turned into a
    /// small JPEG with no camera metadata before it is kept; the photo it replaces is deleted.
    /// </summary>
    public async Task SetChildPhotoAsync(Guid childId, byte[] upload, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await FindChildAsync(db, childId, cancellationToken);
        var photoId = await SavePhotoAsync(child.OrganisationId, upload, cancellationToken);
        await ReplacePhotoAsync(db, child.OrganisationId, child.ProfilePhotoId, photoId, id => child.ProfilePhotoId = id, cancellationToken);
    }

    public async Task RemoveChildPhotoAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await FindChildAsync(db, childId, cancellationToken);
        await ReplacePhotoAsync(db, child.OrganisationId, child.ProfilePhotoId, null, id => child.ProfilePhotoId = id, cancellationToken);
    }

    /// <summary>
    /// Sets a contact's photo, through their link to a child the person may change, so staff can
    /// see who is collecting. A contact linked to several children has one photo.
    /// </summary>
    public async Task SetContactPhotoAsync(Guid linkId, byte[] upload, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var contact = (await FindLinkAsync(db, linkId, cancellationToken)).Contact;
        var photoId = await SavePhotoAsync(contact.OrganisationId, upload, cancellationToken);
        await ReplacePhotoAsync(db, contact.OrganisationId, contact.ProfilePhotoId, photoId, id => contact.ProfilePhotoId = id, cancellationToken);
    }

    public async Task RemoveContactPhotoAsync(Guid linkId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var contact = (await FindLinkAsync(db, linkId, cancellationToken)).Contact;
        await ReplacePhotoAsync(db, contact.OrganisationId, contact.ProfilePhotoId, null, id => contact.ProfilePhotoId = id, cancellationToken);
    }

    private async Task<Guid> SavePhotoAsync(Guid organisationId, byte[] upload, CancellationToken cancellationToken)
    {
        byte[] jpeg;
        try
        {
            jpeg = PhotoProcessor.Process(upload);
        }
        catch (PhotoRefusedException refused)
        {
            throw new ChildrenRefusedException(refused.Message);
        }
        var photoId = Guid.NewGuid();
        await photoStore.SaveAsync(organisationId, photoId, jpeg, cancellationToken);
        return photoId;
    }

    /// <summary>
    /// Points the row at the new photo and saves; only then is the old file deleted, so a failed
    /// save never leaves a row naming a missing file. If the save fails, the new file goes instead.
    /// </summary>
    private async Task ReplacePhotoAsync(
        AlagaDbContext db, Guid organisationId, Guid? oldPhotoId, Guid? newPhotoId, Action<Guid?> set,
        CancellationToken cancellationToken)
    {
        set(newPhotoId);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            if (newPhotoId is { } added)
            {
                await photoStore.DeleteAsync(organisationId, added, CancellationToken.None);
            }
            throw;
        }
        if (oldPhotoId is { } old)
        {
            await photoStore.DeleteAsync(organisationId, old, CancellationToken.None);
        }
    }

    public async Task<Guid> AddChildAsync(ChildInput input, CancellationToken cancellationToken = default)
    {
        RequireManager(input.CentreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == input.CentreId, cancellationToken)
            ?? throw new ChildrenRefusedException(Words.Of("That centre wasn't found."));

        var child = new Child
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            FirstName = "",
            LastName = "",
            CreatedAtUtc = time.GetUtcNow(),
        };
        await ApplyAsync(db, child, input, cancellationToken);
        db.Children.Add(child);
        await db.SaveChangesAsync(cancellationToken);
        return child.Id;
    }

    public async Task UpdateChildAsync(Guid childId, ChildInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await FindChildAsync(db, childId, cancellationToken);
        if (input.CentreId != child.CentreId)
        {
            // Moving a child between centres needs the right to change children at both.
            RequireManager(input.CentreId);
            if (!await db.Centres.AnyAsync(c => c.Id == input.CentreId, cancellationToken))
            {
                throw new ChildrenRefusedException(Words.Of("That centre wasn't found."));
            }
            child.CentreId = input.CentreId;
        }
        await ApplyAsync(db, child, input, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Adds a new contact and links them to the child.</summary>
    public async Task<Guid> AddContactAsync(Guid childId, ContactInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await FindChildAsync(db, childId, cancellationToken);
        var now = time.GetUtcNow();
        var contact = new Contact
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            FullName = "",
            CreatedAtUtc = now,
        };
        var link = new ChildContact
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            ChildId = child.Id,
            ContactId = contact.Id,
            Relationship = "",
            CreatedAtUtc = now,
        };
        Apply(contact, link, input);
        db.Contacts.Add(contact);
        db.ChildContacts.Add(link);
        await db.SaveChangesAsync(cancellationToken);
        // A guardian whose email has a parent's sign-in here sees the child on My children (QA BUG-003).
        await FamilyAccountLinker.LinkAsync(db, [contact.Email], cancellationToken);
        return link.Id;
    }

    /// <summary>Changes a contact's details and how they are linked to this child.</summary>
    public async Task UpdateContactAsync(Guid linkId, ContactInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var link = await FindLinkAsync(db, linkId, cancellationToken);
        Apply(link.Contact, link, input);
        await db.SaveChangesAsync(cancellationToken);
        // Saving a guardian again, or giving them the parent's email, links the parent's sign-in (QA BUG-003).
        await FamilyAccountLinker.LinkAsync(db, [link.Contact.Email], cancellationToken);
    }

    /// <summary>
    /// Takes a contact off this child. A contact linked to no other child, with no sign-in, who never checked
    /// one in, never picked one up and was never chosen to pay for one, sent an invoice or paid, is removed
    /// too, so their details aren't kept for nothing.
    /// </summary>
    public async Task RemoveContactAsync(Guid linkId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var link = await FindLinkAsync(db, linkId, cancellationToken);
        db.ChildContacts.Remove(link);
        var otherLinks = await db.ChildContacts.AnyAsync(l => l.ContactId == link.ContactId && l.Id != link.Id, cancellationToken);
        if (!otherLinks && link.Contact.UserId is null
            && !await db.ChildBillings.AnyAsync(b => b.PayerContactId == link.ContactId, cancellationToken)
            && !await db.Invoices.AnyAsync(i => i.PayerContactId == link.ContactId, cancellationToken)
            && !await db.FamilyPayments.AnyAsync(p => p.PayerContactId == link.ContactId, cancellationToken)
            && !await db.AttendanceEvents.AnyAsync(e => e.PickedUpByContactId == link.ContactId || e.RecordedByContactId == link.ContactId, cancellationToken))
        {
            db.Contacts.Remove(link.Contact);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Guid> AddAlertAsync(Guid childId, AlertInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await FindChildAsync(db, childId, cancellationToken);
        var alert = new HealthAlert
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            ChildId = child.Id,
            Kind = input.Kind,
            Name = ChildRules.CleanName(input.Name, Words.Of("what the alert is about"), HealthAlert.MaxNameLength),
            IsSevere = input.IsSevere,
            Instructions = Optional(ChildRules.CleanName(input.Instructions, Words.Of("the instructions"), HealthAlert.MaxInstructionsLength, required: false)),
            CreatedAtUtc = time.GetUtcNow(),
        };
        db.HealthAlerts.Add(alert);
        await db.SaveChangesAsync(cancellationToken);
        return alert.Id;
    }

    public async Task RemoveAlertAsync(Guid alertId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var alert = await db.HealthAlerts.Include(a => a.Child).SingleOrDefaultAsync(a => a.Id == alertId, cancellationToken)
            ?? throw new ChildrenRefusedException(Words.Of("That health alert wasn't found."));
        RequireManager(alert.Child.CentreId);
        db.HealthAlerts.Remove(alert);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Badges for a child's alerts, severe first, then by name.</summary>
    public static IReadOnlyList<HealthBadge> BadgesFor(IEnumerable<(string Name, bool IsSevere, HealthAlertKind Kind)> alerts) =>
        alerts
            .OrderByDescending(a => a.IsSevere)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new HealthBadge(a.Name, a.IsSevere, KindText(a.Kind), a.Kind == HealthAlertKind.MedicalCondition))
            .ToList();

    public static string KindText(HealthAlertKind kind) => kind switch
    {
        HealthAlertKind.Allergy => Words.Of("Allergy"),
        HealthAlertKind.MedicalCondition => Words.Of("Medical condition"),
        HealthAlertKind.DietaryNeed => Words.Of("Dietary need"),
        _ => kind.ToString(),
    };

    public static string PickupText(PickupPermission pickup) => pickup switch
    {
        PickupPermission.MayPickUp => Words.Of("[pickup status] May pick up"),
        PickupPermission.NotOnPickupList => Words.Of("Not on the pickup list"),
        PickupPermission.MayNotPickUp => Words.Of("[pickup status] May not pick up"),
        _ => pickup.ToString(),
    };

    private List<ChildListRow> Rows(
        IEnumerable<Child> children, DateOnly today, string province, System.Security.Claims.ClaimsPrincipal viewer, HashSet<Guid> withConsent,
        Dictionary<Guid, ImmunizationRow> immunizations, HashSet<Guid> withPlan) =>
        children
            .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ChildListRow(
                c.Id, c.DisplayName, ChildRules.AgeText(c.DateOfBirth, today),
                BadgesFor(c.HealthAlerts.Select(a => (a.Name, a.IsSevere, a.Kind))),
                c.Contacts.Where(l => l.Pickup == PickupPermission.MayNotPickUp)
                    .Select(l => l.Contact.FullName)
                    .Order(StringComparer.CurrentCultureIgnoreCase)
                    .ToList(),
                photoLinks.For(viewer, c.OrganisationId, c.ProfilePhotoId),
                NoPhotos: !withConsent.Contains(c.Id),
                Immunization: ImmunizationRules.StateOf(immunizations.GetValueOrDefault(c.Id), c.StartDate, today, province),
                NeedsPlan: !withPlan.Contains(c.Id) && IndividualPlans.PlanNeeds.Of(c.HealthAlerts) == IndividualPlans.PlanNeed.Yes))
            .ToList();

    private async Task ApplyAsync(AlagaDbContext db, Child child, ChildInput input, CancellationToken cancellationToken)
    {
        child.FirstName = ChildRules.CleanName(input.FirstName, Words.Of("the child's first name"), Child.MaxNameLength);
        child.LastName = ChildRules.CleanName(input.LastName, Words.Of("the child's last name"), Child.MaxNameLength);
        child.PreferredName = Optional(ChildRules.CleanName(input.PreferredName, Words.Of("the preferred name"), Child.MaxNameLength, required: false));
        if (input.DateOfBirth is not { } dateOfBirth)
        {
            throw new ChildrenRefusedException(Words.Of("Enter the child's date of birth."));
        }
        var centre = await db.Centres.Where(c => c.Id == child.CentreId).Select(c => new { c.TimeZoneId, c.Province }).SingleAsync(cancellationToken);
        ChildRules.CheckDateOfBirth(dateOfBirth, TodayAt(centre.TimeZoneId), centre.Province);
        child.DateOfBirth = dateOfBirth;
        if (input.StartDate is { } start && start < dateOfBirth)
        {
            throw new ChildrenRefusedException(Words.Of("The start date can't be before the date of birth."));
        }
        child.StartDate = input.StartDate;

        if (input.RoomId is { } roomId
            && !await db.Rooms.AnyAsync(r => r.Id == roomId && r.CentreId == child.CentreId, cancellationToken))
        {
            throw new ChildrenRefusedException(Words.Of("That room isn't at this centre."));
        }
        child.RoomId = input.RoomId;
    }

    private static void Apply(Contact contact, ChildContact link, ContactInput input)
    {
        contact.FullName = ChildRules.CleanName(input.FullName, Words.Of("the contact's name"), Contact.MaxNameLength);
        contact.Phone = Optional(ChildRules.CleanName(input.Phone, Words.Of("the phone number"), Contact.MaxPhoneLength, required: false));
        var email = ChildRules.CleanName(input.Email, Words.Of("the email address"), Contact.MaxEmailLength, required: false);
        if (email.Length > 0 && !System.Net.Mail.MailAddress.TryCreate(email, out _))
        {
            throw new ChildrenRefusedException(Words.Of("Check the email address."));
        }
        contact.Email = Optional(email);

        link.Relationship = ChildRules.CleanName(input.Relationship, Words.Of("the relationship to the child"), ChildContact.MaxRelationshipLength);
        link.IsGuardian = input.IsGuardian;
        link.IsEmergencyContact = input.IsEmergencyContact;
        link.Pickup = input.Pickup;
        link.PickupNote = Optional(ChildRules.CleanName(input.PickupNote, Words.Of("the pickup note"), ChildContact.MaxNoteLength, required: false));
        if (link.IsGuardian && link.Pickup == PickupPermission.MayNotPickUp && link.PickupNote is null)
        {
            // A guardian who may not collect their own child is unusual enough that staff need the reason.
            throw new ChildrenRefusedException(Words.Of("Add a note saying why this guardian may not pick up, for example the court order."));
        }
    }

    private async Task<Child> FindChildAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken)
    {
        var child = await db.Children.SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            throw new ChildrenRefusedException(Words.Of("That child wasn't found."));
        }
        RequireManager(child.CentreId);
        return child;
    }

    private async Task<ChildContact> FindLinkAsync(AlagaDbContext db, Guid linkId, CancellationToken cancellationToken)
    {
        var link = await db.ChildContacts
            .Include(l => l.Contact)
            .Include(l => l.Child)
            .SingleOrDefaultAsync(l => l.Id == linkId, cancellationToken)
            ?? throw new ChildrenRefusedException(Words.Of("That contact wasn't found."));
        RequireManager(link.Child.CentreId);
        return link;
    }

    private void RequireManager(Guid centreId)
    {
        if (!ChildrenAccess.CanManage(currentUser.User, centreId))
        {
            throw new ChildrenRefusedException(Words.Of("You can't change children's records at that centre."));
        }
    }

    private static string? Optional(string value) => value.Length == 0 ? null : value;
}
