using System.Net.Mail;
using System.Text.Json;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Shared;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Incidents;
using Alaga.Web.Setup;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Enrollment;

/// <summary>
/// A person on the enrollment forms: a guardian, an emergency contact, someone who may pick the
/// child up, or several of these. O. Reg. 137/15, s. 50(a)(i) lets staff release a child only to a
/// person a parent names, which is what <see cref="MayPickUp"/> records.
/// </summary>
public sealed record EnrollmentPerson(
    string? FullName, string? Relationship, string? Phone, string? Email, bool IsGuardian, bool IsEmergencyContact, bool MayPickUp)
{
    public bool IsBlank =>
        string.IsNullOrWhiteSpace(FullName) && string.IsNullOrWhiteSpace(Relationship) && string.IsNullOrWhiteSpace(Phone)
        && string.IsNullOrWhiteSpace(Email) && !IsGuardian && !IsEmergencyContact && !MayPickUp;
}

/// <summary>What the family fills in on the enrollment forms.</summary>
public sealed record EnrollmentFormInput(
    string? ChildFirstName, string? ChildLastName, string? ChildPreferredName, DateOnly? ChildDateOfBirth,
    string? Allergies, bool AllergyIsSevere, string? MedicalNeeds, string? DietaryNeeds, string? HealthNotes,
    IReadOnlyList<EnrollmentPerson> People, bool? PhotosAllowed, bool? SkinProductsAllowed);

/// <summary>The forms as the family's page shows them.</summary>
public sealed record EnrollmentFormView(
    Guid Id, string CentreName, string RoomName, DateOnly StartDate, CareDays Days, EnrollmentFormInput Input,
    DateTimeOffset? SignedAt, string? SignedByName);

/// <summary>A family's set of forms, as their home page lists them.</summary>
public sealed record MyEnrollmentForm(Guid Id, string ChildName, string CentreName, bool Signed);

/// <summary>A set of forms as the centre lists them, with the place it is for.</summary>
public sealed record EnrollmentFormRow(
    Guid Id, Guid PlaceOfferId, string ChildName, string RoomName, DateOnly StartDate, string ParentEmail,
    bool AccountReady, DateTimeOffset? SavedAt, DateTimeOffset? SignedAt, string? SignedByName, Guid? ChildId = null);

/// <summary>A signed PDF to send.</summary>
public sealed record EnrollmentPdfFile(byte[] Content, string FileName);

/// <summary>
/// What the enrollment forms need (Milestone 2.5, task 4). A draft keeps anything within the
/// lengths; signing needs the child's details, at least one guardian, one emergency contact and one
/// person who may pick the child up, each with a name, relationship and phone, and answers about
/// photos and skin products. O. Reg. 137/15, s. 72(1) lists what a child's record holds; the page
/// with it could not be read on Dec 5, 2026, so whether these forms cover all of it is UNVERIFIED
/// (see docs/STATUS.md). Immunization records are Milestone 2.6, task 3.
/// </summary>
public static class EnrollmentFormRules
{
    /// <summary>How many people the form has room for.</summary>
    public const int PeopleSlots = 4;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(IEnumerable<EnrollmentPerson> people) =>
        JsonSerializer.Serialize(people.Where(p => !p.IsBlank).Select(Trimmed).ToList(), Json);

    public static IReadOnlyList<EnrollmentPerson> Deserialize(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<EnrollmentPerson>>(json, Json) ?? [];

    /// <summary>What is wrong, in the form's order, or nothing. <paramref name="signing"/> asks for a complete form.</summary>
    public static IReadOnlyList<string> Check(EnrollmentFormInput input, DateOnly today, bool signing)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (signing && (string.IsNullOrWhiteSpace(input.ChildFirstName) || string.IsNullOrWhiteSpace(input.ChildLastName)))
        {
            problems.Add(Words.Of("Enter your child's first and last name."));
        }
        if (TooLong(input.ChildFirstName, EnrollmentForm.MaxNameLength) || TooLong(input.ChildLastName, EnrollmentForm.MaxNameLength)
            || TooLong(input.ChildPreferredName, EnrollmentForm.MaxNameLength))
        {
            problems.Add(Words.Of("Your child's names can be at most {0} characters each.", EnrollmentForm.MaxNameLength));
        }
        if (input.ChildDateOfBirth is not { } born)
        {
            if (signing)
            {
                problems.Add(Words.Of("Enter your child's date of birth."));
            }
        }
        else if (born > today.AddYears(1) || born <= today.AddYears(-InquiryService.OldestYears))
        {
            problems.Add(Words.Of("Check your child's date of birth."));
        }
        if (TooLong(input.Allergies, EnrollmentForm.MaxHealthLength) || TooLong(input.MedicalNeeds, EnrollmentForm.MaxHealthLength)
            || TooLong(input.DietaryNeeds, EnrollmentForm.MaxHealthLength))
        {
            problems.Add(Words.Of("Allergies, medical needs and dietary needs can be at most {0} characters each.", EnrollmentForm.MaxHealthLength));
        }
        if (TooLong(input.HealthNotes, EnrollmentForm.MaxHealthNotesLength))
        {
            problems.Add(Words.Of("What staff should do can be at most {0} characters.", EnrollmentForm.MaxHealthNotesLength));
        }
        if (input.AllergyIsSevere && string.IsNullOrWhiteSpace(input.Allergies))
        {
            problems.Add(Words.Of("Name the allergy that can cause a severe reaction."));
        }

        var people = input.People.Where(p => !p.IsBlank).ToList();
        if (people.Count > PeopleSlots)
        {
            problems.Add(Words.Of("The form has room for {0} people.", PeopleSlots));
        }
        foreach (var (person, n) in people.Select((p, i) => (p, i + 1)))
        {
            if (string.IsNullOrWhiteSpace(person.FullName) || string.IsNullOrWhiteSpace(person.Relationship) || string.IsNullOrWhiteSpace(person.Phone))
            {
                problems.Add(Words.Of("Person {0}: enter their name, how they're related to your child, and their phone number.", n));
            }
            if (TooLong(person.FullName, Contact.MaxNameLength) || TooLong(person.Relationship, ChildContact.MaxRelationshipLength)
                || TooLong(person.Phone, Contact.MaxPhoneLength))
            {
                problems.Add(Words.Of("Person {0}: the name, relationship or phone is too long.", n));
            }
            if (!string.IsNullOrWhiteSpace(person.Email) && !IsEmail(person.Email))
            {
                problems.Add(Words.Of("Person {0}: check the email address.", n));
            }
            if (!person.IsGuardian && !person.IsEmergencyContact && !person.MayPickUp)
            {
                problems.Add(Words.Of("Person {0}: tick whether they're a guardian, an emergency contact, or may pick your child up.", n));
            }
        }
        if (signing)
        {
            if (!people.Any(p => p.IsGuardian))
            {
                problems.Add(Words.Of("Name at least one parent or guardian."));
            }
            if (!people.Any(p => p.IsEmergencyContact))
            {
                problems.Add(Words.Of("Name at least one emergency contact."));
            }
            if (!people.Any(p => p.MayPickUp))
            {
                problems.Add(Words.Of("Name at least one person who may pick your child up."));
            }
            if (input.PhotosAllowed is null)
            {
                problems.Add(Words.Of("Answer whether the centre may take photos of your child."));
            }
            if (input.SkinProductsAllowed is null)
            {
                problems.Add(Words.Of("Answer whether staff may put sunscreen and other skin products on your child."));
            }
        }
        return problems;
    }

    /// <summary>
    /// The question about skin products, as the signed forms keep it. Ontario's rule lets a centre
    /// apply these with one written authorization (O. Reg. 137/15, s. 40(4)(a)). UNVERIFIED: whether
    /// Alberta's medication rule (Alta. Reg. 143/2008, Schedule 1, s. 10) covers any of them, as its
    /// Child Care Licensing Handbook (September 2025) doesn't say.
    /// </summary>
    public static string SkinProductsText(string province) => province == Provinces.Ontario
        ? Words.Of("Staff may apply sunscreen, lotion, lip balm, insect repellent, hand sanitizer and diaper cream (O. Reg. 137/15, s. 40(4)(a))")
        : Words.Of("Staff may apply sunscreen, lotion, lip balm, insect repellent, hand sanitizer and diaper cream");

    /// <summary>The words that go in the PDF, in order.</summary>
    public static IReadOnlyList<(IncidentPdfMaker.Style Style, string Text)> PdfParts(
        EnrollmentForm form, string centreName, string province, string roomName, DateOnly startDate, CareDays days, string signerAccount, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(form);
        string Date(DateOnly d) => Dates.Format(d, "MMMM d, yyyy");
        string Answer(bool? yes) => yes switch { true => Words.Of("Yes"), false => Words.Of("No"), null => Words.Of("Not answered") };
        var name = $"{form.ChildFirstName} {form.ChildLastName}";
        var parts = new List<(IncidentPdfMaker.Style, string)>
        {
            (IncidentPdfMaker.Style.Title, Words.Of("Enrollment forms")),
            (IncidentPdfMaker.Style.Subtitle, centreName),
            (IncidentPdfMaker.Style.Heading, Words.Of("Child")),
            (IncidentPdfMaker.Style.Label, Words.Of("Name")),
            (IncidentPdfMaker.Style.Text, form.ChildPreferredName is { Length: > 0 } goesBy ? Words.Of("{0} (goes by {1})", name, goesBy) : name),
            (IncidentPdfMaker.Style.Label, Words.Of("Date of birth")),
            (IncidentPdfMaker.Style.Text, Date(form.ChildDateOfBirth)),
            (IncidentPdfMaker.Style.Label, Words.Of("Place")),
            (IncidentPdfMaker.Style.Text, Words.Of("{0}, from {1}, {2}", roomName, Date(startDate), InquiryService.Describe(days))),
            (IncidentPdfMaker.Style.Heading, Words.Of("Health")),
            (IncidentPdfMaker.Style.Label, Words.Of("Allergies")),
            (IncidentPdfMaker.Style.Text, (form.Allergies ?? Words.Of("None")) + (form.AllergyIsSevere ? " " + Words.Of("(can cause a severe reaction)") : "")),
            (IncidentPdfMaker.Style.Label, Words.Of("Medical needs")),
            (IncidentPdfMaker.Style.Text, form.MedicalNeeds ?? Words.Of("None")),
            (IncidentPdfMaker.Style.Label, Words.Of("Dietary needs")),
            (IncidentPdfMaker.Style.Text, form.DietaryNeeds ?? Words.Of("None")),
            (IncidentPdfMaker.Style.Label, Words.Of("What staff should do")),
            (IncidentPdfMaker.Style.Text, form.HealthNotes ?? Words.Of("Nothing more")),
            (IncidentPdfMaker.Style.Heading, Words.Of("People")),
        };
        foreach (var person in Deserialize(form.PeopleJson))
        {
            var roles = new List<string>();
            if (person.IsGuardian)
            {
                roles.Add(Words.Of("guardian"));
            }
            if (person.IsEmergencyContact)
            {
                roles.Add(Words.Of("[person's role] emergency contact"));
            }
            roles.Add(person.MayPickUp ? Words.Of("may pick up") : Words.Of("may not pick up"));
            parts.Add((IncidentPdfMaker.Style.Label, $"{person.FullName} ({person.Relationship})"));
            parts.Add((IncidentPdfMaker.Style.Text, $"{person.Phone}{(person.Email is { Length: > 0 } email ? $", {email}" : "")}. {string.Join(", ", roles)}."));
        }
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("Consents")));
        parts.Add((IncidentPdfMaker.Style.Label, Words.Of("The centre may take photos of the child and share them with the family")));
        parts.Add((IncidentPdfMaker.Style.Text, Answer(form.PhotosAllowed)));
        parts.Add((IncidentPdfMaker.Style.Label, SkinProductsText(province)));
        parts.Add((IncidentPdfMaker.Style.Text, Answer(form.SkinProductsAllowed)));
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("Signed by the family")));
        parts.Add((IncidentPdfMaker.Style.Text, Words.Of("{0} confirmed these forms are correct and signed them electronically in Alaga on {1}, signed in as {2}.",
            form.SignedByName, Alaga.Shared.DisplayTime.Format(form.SignedAtUtc!.Value, zone), signerAccount)));
        parts.Add((IncidentPdfMaker.Style.Small, Words.Of("Forms {0}. Made by Alaga when the forms were signed; kept by {1} and not changed afterwards.", form.Id, centreName)));
        return parts;
    }

    private static EnrollmentPerson Trimmed(EnrollmentPerson p) => p with
    {
        FullName = p.FullName?.Trim(), Relationship = p.Relationship?.Trim(), Phone = p.Phone?.Trim(),
        Email = string.IsNullOrWhiteSpace(p.Email) ? null : p.Email.Trim(),
    };

    private static bool TooLong(string? text, int max) => text is not null && text.Trim().Length > max;

    private static bool IsEmail(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= Contact.MaxEmailLength && MailAddress.TryCreate(trimmed, out var address)
            && address.Address == trimmed && address.Host.Contains('.', StringComparison.Ordinal);
    }
}

/// <summary>
/// The enrollment forms (Milestone 2.5, task 4). When a family accepts a place, the forms are
/// started with what the inquiry said, and the family is given an account: a parent role at the
/// centre for the inquiry's email address, with an email to choose a password (or, for an address
/// that already has one, to sign in). On their account the family fills the forms in, saves them as
/// often as they like, and signs by typing their name; a PDF of the forms as signed is kept in the
/// same save, and the forms can't change after that. The centre's managers see where each family is
/// and download the signed PDF. Every change is audited.
/// </summary>
public sealed class EnrollmentFormService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    DbContextOptions<AlagaDbContext> options,
    CurrentUser currentUser,
    TimeProvider time,
    UserManager<AlagaUser> userManager,
    IEmailSender email,
    ILogger<EnrollmentFormService> logger,
    EnrollmentStartWake? starts = null)
{
    public const string NotYours = "These forms aren't on your account.";

    public const string SignedAlready = "These forms are signed, so they can't be changed.";

    /// <summary>The family's page for a set of forms.</summary>
    public static string FormPath(Guid formId) => $"/app/family/enrollment/{formId}";

    /// <summary>
    /// Starts the forms for an accepted offer, gives the family an account, and emails them the
    /// way in. Written as <paramref name="actorName"/> (the offer link). Does nothing when the
    /// forms exist already. An email that doesn't go out is logged; the forms are kept.
    /// </summary>
    public async Task StartAsync(Guid placeOfferId, string baseUri, string actorName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseUri);
        PlaceOffer offer;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            offer = await system.PlaceOffers.AsNoTracking().Include(o => o.Inquiry).Include(o => o.Centre).ThenInclude(c => c.Organisation)
                .SingleAsync(o => o.Id == placeOfferId, cancellationToken);
            if (await system.EnrollmentForms.AnyAsync(f => f.PlaceOfferId == placeOfferId, cancellationToken))
            {
                return;
            }
        }
        var inquiry = offer.Inquiry;
        var now = time.GetUtcNow();

        var user = await userManager.FindByEmailAsync(inquiry.ParentEmail);
        if (user is null)
        {
            user = new AlagaUser
            {
                UserName = inquiry.ParentEmail, Email = inquiry.ParentEmail, EmailConfirmed = false,
                DisplayName = inquiry.ParentName, CreatedAtUtc = now,
                // Milestone 4.4: the account starts in the language of the family's inquiry.
                Language = inquiry.Language,
            };
            var created = await userManager.CreateAsync(user);
            if (!created.Succeeded)
            {
                throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
            }
        }

        var form = new EnrollmentForm
        {
            Id = Guid.NewGuid(), OrganisationId = offer.OrganisationId, CentreId = offer.CentreId, PlaceOfferId = offer.Id, UserId = user.Id,
            ChildFirstName = inquiry.ChildFirstName, ChildLastName = inquiry.ChildLastName, ChildDateOfBirth = inquiry.ChildDateOfBirth,
            PeopleJson = EnrollmentFormRules.Serialize(
                [new EnrollmentPerson(inquiry.ParentName, "Parent", inquiry.ParentPhone, inquiry.ParentEmail, IsGuardian: true, IsEmergencyContact: false, MayPickUp: true)]),
            CreatedAtUtc = now,
        };
        await using (var db = new AlagaDbContext(
            options, new FixedTenantContext(TenantScope.ForOrganisation(offer.OrganisationId)), new FixedAuditActor(null, actorName), time))
        {
            if (!await db.RoleAssignments.AnyAsync(r => r.UserId == user.Id && r.Role == Role.Parent && r.CentreId == offer.CentreId, cancellationToken))
            {
                db.RoleAssignments.Add(new RoleAssignment
                {
                    UserId = user.Id, Role = Role.Parent, OrganisationId = offer.OrganisationId, CentreId = offer.CentreId, CreatedAtUtc = now,
                });
            }
            db.EnrollmentForms.Add(form);
            await db.SaveChangesAsync(cancellationToken);
        }

        var formUrl = baseUri.TrimEnd('/') + FormPath(form.Id);
        try
        {
            if (!user.EmailConfirmed)
            {
                var token = await userManager.GenerateUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose);
                var link = InvitationLinks.Build(baseUri, inquiry.ParentEmail, token) + "&returnUrl=" + Uri.EscapeDataString(FormPath(form.Id));
                await email.SendAsync(Alaga.Web.Localization.Languages.In(user.Language ?? inquiry.Language, () => new EmailMessage(
                    inquiry.ParentEmail,
                    Words.Of("Next: {0}'s enrollment forms for {1}", inquiry.ChildFirstName, offer.Centre.Name),
                    Words.Of("Thank you for accepting the place at {0}. Open the link below to choose a password for your {1} account, then fill in and sign {2}'s enrollment forms. The link works for {3}.",
                        offer.Centre.Name, Product.Name, inquiry.ChildFirstName, Words.Of(InvitationTokenProviderOptions.LifespanText)), link)), cancellationToken);
            }
            else
            {
                await email.SendAsync(Alaga.Web.Localization.Languages.In(user.Language ?? inquiry.Language, () => new EmailMessage(
                    inquiry.ParentEmail,
                    Words.Of("Next: {0}'s enrollment forms for {1}", inquiry.ChildFirstName, offer.Centre.Name),
                    Words.Of("Thank you for accepting the place at {0}. Sign in to {1} with your usual email and password, then fill in and sign {2}'s enrollment forms.",
                        offer.Centre.Name, Product.Name, inquiry.ChildFirstName), formUrl)), cancellationToken);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The email for enrollment forms {FormId} didn't go out", form.Id);
        }
    }

    /// <summary>The signed-in family's forms in their current organisation.</summary>
    public async Task<IReadOnlyList<MyEnrollmentForm>> MineAsync(CancellationToken cancellationToken = default)
    {
        if (AlagaClaims.UserIdOf(currentUser.User) is not { } userId)
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.EnrollmentForms.AsNoTracking()
            .Where(f => f.UserId == userId)
            .OrderBy(f => f.CreatedAtUtc)
            .Select(f => new MyEnrollmentForm(f.Id, f.ChildFirstName + " " + f.ChildLastName, f.Centre.Name, f.SignedAtUtc != null))
            .ToListAsync(cancellationToken);
    }

    /// <summary>A set of forms for the family's page, or null when it isn't theirs.</summary>
    public async Task<EnrollmentFormView?> LoadAsync(Guid formId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var form = await MineQuery(db).Include(f => f.Centre).Include(f => f.PlaceOffer).ThenInclude(o => o.Room)
            .AsNoTracking().SingleOrDefaultAsync(f => f.Id == formId, cancellationToken);
        if (form is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(form.Centre.TimeZoneId);
        return new EnrollmentFormView(
            form.Id, form.Centre.Name, form.PlaceOffer.Room.Name, form.PlaceOffer.StartDate, form.PlaceOffer.Days, InputOf(form),
            form.SignedAtUtc is { } signed ? TimeZoneInfo.ConvertTime(signed, zone) : null, form.SignedByName);
    }

    /// <summary>Saves the forms as they are, to finish later. Nothing when saved; otherwise what is wrong.</summary>
    public Task<IReadOnlyList<string>> SaveAsync(Guid formId, EnrollmentFormInput input, CancellationToken cancellationToken = default) =>
        ChangeAsync(formId, input, signature: null, cancellationToken);

    /// <summary>
    /// Signs the forms: they must be complete, and the family types their name and confirms. The
    /// PDF of the forms as signed is made and kept in the same save.
    /// </summary>
    public Task<IReadOnlyList<string>> SignAsync(
        Guid formId, EnrollmentFormInput input, string? typedName, bool confirmed, CancellationToken cancellationToken = default) =>
        ChangeAsync(formId, input, (typedName, confirmed), cancellationToken);

    /// <summary>A centre's forms, newest first, for its managers.</summary>
    public async Task<IReadOnlyList<EnrollmentFormRow>> ForCentreAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageEnrollment(currentUser.User, centreId))
        {
            throw new InvalidOperationException(OfferService.NotAllowed);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var zoneId = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        if (zoneId is null)
        {
            return [];
        }
        var zone = CentreTime.Zone(zoneId);
        var forms = await db.EnrollmentForms.AsNoTracking()
            .Where(f => f.CentreId == centreId)
            .OrderByDescending(f => f.CreatedAtUtc)
            .Select(f => new
            {
                f.Id, f.PlaceOfferId, Child = f.ChildFirstName + " " + f.ChildLastName, Room = f.PlaceOffer.Room.Name, f.PlaceOffer.StartDate,
                f.PlaceOffer.Inquiry.ParentEmail, f.UserId, f.SavedAtUtc, f.SignedAtUtc, f.SignedByName, f.PlaceOffer.ChildId,
            })
            .ToListAsync(cancellationToken);
        var userIds = forms.Select(f => f.UserId).Distinct().ToList();
        // Read through this call's own context: the user manager's is shared by the whole page, and two
        // centres chosen quickly would use it at the same time.
        var ready = (await db.Users.Where(u => userIds.Contains(u.Id) && u.EmailConfirmed).Select(u => u.Id).ToListAsync(cancellationToken)).ToHashSet();
        return forms.Select(f => new EnrollmentFormRow(
            f.Id, f.PlaceOfferId, f.Child, f.Room, f.StartDate, f.ParentEmail, ready.Contains(f.UserId),
            f.SavedAtUtc is { } saved ? TimeZoneInfo.ConvertTime(saved, zone) : null,
            f.SignedAtUtc is { } signed ? TimeZoneInfo.ConvertTime(signed, zone) : null, f.SignedByName, f.ChildId)).ToList();
    }

    /// <summary>The signed PDF for the family whose forms they are; null otherwise, or before signing.</summary>
    public async Task<EnrollmentPdfFile?> FamilyPdfAsync(Guid formId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return File(await MineQuery(db).AsNoTracking().SingleOrDefaultAsync(f => f.Id == formId, cancellationToken));
    }

    /// <summary>The signed PDF for the centre's managers; null otherwise, or before signing.</summary>
    public async Task<EnrollmentPdfFile?> CentrePdfAsync(Guid formId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var form = await db.EnrollmentForms.AsNoTracking().SingleOrDefaultAsync(f => f.Id == formId, cancellationToken);
        return form is not null && SetupAccess.CanManageEnrollment(currentUser.User, form.CentreId) ? File(form) : null;
    }

    private async Task<IReadOnlyList<string>> ChangeAsync(
        Guid formId, EnrollmentFormInput input, (string? TypedName, bool Confirmed)? signature, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var form = await MineQuery(db).Include(f => f.Centre).Include(f => f.PlaceOffer).ThenInclude(o => o.Room)
            .SingleOrDefaultAsync(f => f.Id == formId, cancellationToken);
        if (form is null)
        {
            return [Words.Of(NotYours)];
        }
        if (form.SignedAtUtc is not null)
        {
            return [Words.Of(SignedAlready)];
        }
        var zone = CentreTime.Zone(form.Centre.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
        var problems = EnrollmentFormRules.Check(input, today, signing: signature is not null).ToList();
        var typed = signature?.TypedName?.Trim();
        if (signature is { } s)
        {
            if (string.IsNullOrEmpty(typed))
            {
                problems.Add(Words.Of("Type your full name to sign."));
            }
            else if (typed.Length > EnrollmentForm.MaxSignerLength)
            {
                problems.Add(Words.Of("Your name can be at most {0} characters.", EnrollmentForm.MaxSignerLength));
            }
            if (!s.Confirmed)
            {
                problems.Add(Words.Of("Tick the box to confirm the forms are correct."));
            }
        }
        if (problems.Count > 0)
        {
            return problems;
        }

        var now = time.GetUtcNow();
        form.ChildFirstName = input.ChildFirstName?.Trim() is { Length: > 0 } first ? first : form.ChildFirstName;
        form.ChildLastName = input.ChildLastName?.Trim() is { Length: > 0 } last ? last : form.ChildLastName;
        form.ChildPreferredName = Clean(input.ChildPreferredName);
        form.ChildDateOfBirth = input.ChildDateOfBirth ?? form.ChildDateOfBirth;
        form.Allergies = Clean(input.Allergies);
        form.AllergyIsSevere = input.AllergyIsSevere;
        form.MedicalNeeds = Clean(input.MedicalNeeds);
        form.DietaryNeeds = Clean(input.DietaryNeeds);
        form.HealthNotes = Clean(input.HealthNotes);
        form.PeopleJson = EnrollmentFormRules.Serialize(input.People);
        form.PhotosAllowed = input.PhotosAllowed;
        form.SkinProductsAllowed = input.SkinProductsAllowed;
        form.SavedAtUtc = now;
        if (signature is not null)
        {
            form.SignedAtUtc = now;
            form.SignedByName = typed;
            var account = currentUser.User.Identity?.Name ?? AlagaClaims.DisplayNameOf(currentUser.User);
            form.SignedPdf = IncidentPdfMaker.Make(
                EnrollmentFormRules.PdfParts(form, form.Centre.Name, form.Centre.Province, form.PlaceOffer.Room.Name, form.PlaceOffer.StartDate, form.PlaceOffer.Days, account, zone),
                Words.Of("Enrollment forms: {0}", $"{form.ChildFirstName} {form.ChildLastName}"), form.Centre.Name, now,
                Words.Of("{0}, enrollment forms", $"{form.ChildFirstName} {form.ChildLastName}"));
        }
        await db.SaveChangesAsync(cancellationToken);
        if (signature is not null)
        {
            // Forms signed on or after the first day set the child up now, not at the next check.
            starts?.Nudge();
        }
        return [];
    }

    /// <summary>The signed-in person's own forms: matched on their account, inside their organisation's scope.</summary>
    private IQueryable<EnrollmentForm> MineQuery(AlagaDbContext db)
    {
        var userId = AlagaClaims.UserIdOf(currentUser.User) ?? Guid.Empty;
        return db.EnrollmentForms.Where(f => f.UserId == userId);
    }

    private static EnrollmentFormInput InputOf(EnrollmentForm f) => new(
        f.ChildFirstName, f.ChildLastName, f.ChildPreferredName, f.ChildDateOfBirth, f.Allergies, f.AllergyIsSevere, f.MedicalNeeds,
        f.DietaryNeeds, f.HealthNotes, EnrollmentFormRules.Deserialize(f.PeopleJson), f.PhotosAllowed, f.SkinProductsAllowed);

    private static EnrollmentPdfFile? File(EnrollmentForm? form) =>
        form?.SignedPdf is { } pdf ? new EnrollmentPdfFile(pdf, $"Enrollment forms {form.ChildFirstName} {form.ChildLastName}.pdf") : null;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
