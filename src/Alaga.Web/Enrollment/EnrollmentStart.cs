using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Reports;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Enrollment;

/// <summary>A health alert to make from the enrollment forms.</summary>
public sealed record StartAlert(HealthAlertKind Kind, string Name, bool IsSevere, string? Instructions);

/// <summary>
/// What the start date makes from signed enrollment forms (Milestone 2.5, task 5): the rules, kept
/// apart from the database so they can be tested on their own.
/// </summary>
public static class EnrollmentStartRules
{
    /// <summary>
    /// The person on the forms whose contact is linked to the family's account, so the child shows on
    /// their pages: the first guardian with the account's email address, or else the first guardian.
    /// Null only when the forms have no guardian, which signing doesn't allow.
    /// </summary>
    public static int? AccountPerson(IReadOnlyList<EnrollmentPerson> people, string? accountEmail)
    {
        ArgumentNullException.ThrowIfNull(people);
        int? firstGuardian = null;
        for (var i = 0; i < people.Count; i++)
        {
            if (!people[i].IsGuardian)
            {
                continue;
            }
            if (!string.IsNullOrWhiteSpace(accountEmail) && string.Equals(people[i].Email?.Trim(), accountEmail.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
            firstGuardian ??= i;
        }
        return firstGuardian;
    }

    /// <summary>
    /// A person the parent named as allowed to pick the child up may be given the child (O. Reg.
    /// 137/15, s. 50(a)(i)); anyone else is not on the pickup list, so staff ask a guardian first.
    /// </summary>
    public static PickupPermission PickupOf(EnrollmentPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return person.MayPickUp ? PickupPermission.MayPickUp : PickupPermission.NotOnPickupList;
    }

    /// <summary>
    /// One alert for each of the allergies, medical needs and dietary needs the forms name, each with
    /// what staff should do, so the instructions show whichever badge staff open.
    /// </summary>
    public static IReadOnlyList<StartAlert> Alerts(EnrollmentForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var instructions = string.IsNullOrWhiteSpace(form.HealthNotes) ? null : form.HealthNotes.Trim();
        var alerts = new List<StartAlert>();
        if (!string.IsNullOrWhiteSpace(form.Allergies))
        {
            alerts.Add(new StartAlert(HealthAlertKind.Allergy, form.Allergies.Trim(), form.AllergyIsSevere, instructions));
        }
        if (!string.IsNullOrWhiteSpace(form.MedicalNeeds))
        {
            alerts.Add(new StartAlert(HealthAlertKind.MedicalCondition, form.MedicalNeeds.Trim(), false, instructions));
        }
        if (!string.IsNullOrWhiteSpace(form.DietaryNeeds))
        {
            alerts.Add(new StartAlert(HealthAlertKind.DietaryNeed, form.DietaryNeeds.Trim(), false, instructions));
        }
        return alerts;
    }

    /// <summary>Who answered about photos, as the child's page shows it: "Ana Santos, on the enrollment forms".</summary>
    public static string ConsentGivenBy(string? signedByName)
    {
        var text = $"{(string.IsNullOrWhiteSpace(signedByName) ? "The family" : signedByName.Trim())}, on the enrollment forms";
        return text.Length <= PhotoConsent.MaxGivenByLength ? text : text[..PhotoConsent.MaxGivenByLength];
    }

    /// <summary>The same child: first and last names, ignoring case and spaces around them, and the date of birth.</summary>
    public static bool SameChild(string firstName, string lastName, DateOnly born, string otherFirst, string otherLast, DateOnly otherBorn) =>
        born == otherBorn
        && string.Equals(firstName.Trim(), otherFirst.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(lastName.Trim(), otherLast.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>What a run of the start date did.</summary>
public sealed record EnrollmentStartResult(int Started, int Linked);

/// <summary>
/// Wakes the start-date setup early: when forms are signed, or the demo clock moves. Otherwise it
/// checks once a minute.
/// </summary>
public sealed class EnrollmentStartWake : BackgroundWake
{
    /// <summary>How often the setup looks for children whose first day has come.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
}

/// <summary>
/// The start date (Milestone 2.5, task 5). From the first day of an accepted place at the centre,
/// once the family has signed the enrollment forms, the child is made in the offered room with the
/// forms' names, date of birth and first day; each person on the forms becomes a contact of the
/// organisation (one already there with the same email is linked instead of added again) with their
/// relationship, whether they are a guardian or emergency contact, and whether they may pick the
/// child up; the allergies, medical and dietary needs become health alerts with what staff should
/// do; and the answer about photos becomes the child's photo consent. The guardian with the
/// family's account (see <see cref="EnrollmentStartRules.AccountPerson"/>) is linked to it, so the
/// child shows on their pages. A child already at the centre with the same name and date of birth
/// is linked to the offer and left as it is. Forms signed after the first day are set up at once.
/// Each child is one save, audited as "Start date setup"; the offer's child is a concurrency check,
/// so the child is made once even from two servers. Times follow the app's clock, so the demo clock
/// can move to the first day. Billing is set up here once Milestone 2.2 exists.
/// </summary>
public static class EnrollmentStarting
{
    /// <summary>The name the audit log shows for the setup.</summary>
    public const string ActorName = "Start date setup";

    /// <summary>Sets up every child whose first day has come and whose forms are signed.</summary>
    public static async Task<EnrollmentStartResult> StartDueAsync(
        DbContextOptions<AlagaDbContext> options, TimeProvider time, ILogger logger, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        var now = time.GetUtcNow();
        List<(Guid OfferId, Guid OrganisationId)> due;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            var waiting = await system.EnrollmentForms.AsNoTracking()
                .Where(f => f.SignedAtUtc != null && f.PlaceOffer.Answer == OfferAnswer.Accepted && f.PlaceOffer.ChildId == null)
                .Select(f => new { f.PlaceOfferId, f.OrganisationId, f.PlaceOffer.StartDate, f.Centre.TimeZoneId })
                .ToListAsync(cancellationToken);
            due = waiting
                .Where(f => f.StartDate <= Today(now, f.TimeZoneId))
                .OrderBy(f => f.StartDate)
                .Select(f => (f.PlaceOfferId, f.OrganisationId))
                .ToList();
        }

        var started = 0;
        var linked = 0;
        foreach (var (offerId, organisationId) in due)
        {
            try
            {
                await using var db = new AlagaDbContext(
                    options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)), new FixedAuditActor(null, ActorName), time);
                switch (await StartAsync(db, offerId, now, cancellationToken))
                {
                    case true:
                        started++;
                        break;
                    case false:
                        linked++;
                        break;
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another server set this child up a moment ago; nothing of this save was kept.
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One child's failure mustn't stop the others' first days; the next run tries again.
                logger.LogError(e, "The start-date setup of place offer {OfferId} in organisation {OrganisationId} failed.", offerId, organisationId);
            }
        }
        return new EnrollmentStartResult(started, linked);
    }

    /// <summary>
    /// Sets up one child from an accepted offer's signed forms: true when the child was made, false
    /// when a child already at the centre was linked, null when there was nothing to do.
    /// </summary>
    /// <param name="db">A context scoped to the offer's organisation; its audit actor is who sets up.</param>
    public static async Task<bool?> StartAsync(AlagaDbContext db, Guid offerId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var offer = await db.PlaceOffers.SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);
        var form = await db.EnrollmentForms.AsNoTracking().SingleOrDefaultAsync(f => f.PlaceOfferId == offerId, cancellationToken);
        if (offer is not { Answer: OfferAnswer.Accepted, ChildId: null } || form?.SignedAtUtc is null)
        {
            return null;
        }

        var sameChild = (await db.Children
                .Where(c => c.CentreId == offer.CentreId && c.DateOfBirth == form.ChildDateOfBirth)
                .ToListAsync(cancellationToken))
            .FirstOrDefault(c => EnrollmentStartRules.SameChild(
                c.FirstName, c.LastName, c.DateOfBirth, form.ChildFirstName, form.ChildLastName, form.ChildDateOfBirth));
        if (sameChild is not null && !await db.PlaceOffers.AnyAsync(o => o.ChildId == sameChild.Id, cancellationToken))
        {
            offer.ChildId = sameChild.Id;
            await db.SaveChangesAsync(cancellationToken);
            return false;
        }

        var child = new Child
        {
            Id = Guid.NewGuid(),
            OrganisationId = offer.OrganisationId,
            CentreId = offer.CentreId,
            RoomId = offer.RoomId,
            FirstName = form.ChildFirstName,
            LastName = form.ChildLastName,
            PreferredName = form.ChildPreferredName,
            DateOfBirth = form.ChildDateOfBirth,
            StartDate = offer.StartDate,
            CreatedAtUtc = now,
        };
        db.Children.Add(child);

        var people = EnrollmentFormRules.Deserialize(form.PeopleJson);
        var accountEmail = await db.Users.AsNoTracking().Where(u => u.Id == form.UserId).Select(u => u.Email).SingleOrDefaultAsync(cancellationToken);
        var accountPerson = EnrollmentStartRules.AccountPerson(people, accountEmail);
        var emails = people.Select(p => p.Email?.Trim()).OfType<string>().Where(e => e.Length > 0).Select(e => e.ToUpperInvariant()).Distinct().ToList();
        var known = await db.Contacts
            .Where(c => c.UserId == form.UserId || (c.Email != null && emails.Contains(c.Email.ToUpper())))
            .OrderBy(c => c.CreatedAtUtc)
            .ToListAsync(cancellationToken);
        var linkedContacts = new HashSet<Guid>();
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            var email = string.IsNullOrWhiteSpace(person.Email) ? null : person.Email.Trim();
            var isAccount = i == accountPerson;
            Contact? contact = null;
            if (isAccount)
            {
                // The family's account is one contact per organisation: a sibling's guardian already has it.
                contact = known.FirstOrDefault(c => c.UserId == form.UserId)
                    ?? known.FirstOrDefault(c => c.UserId == null && email is not null && string.Equals(c.Email, email, StringComparison.OrdinalIgnoreCase));
                if (contact is not null)
                {
                    contact.UserId = form.UserId;
                }
            }
            else if (email is not null)
            {
                contact = known.FirstOrDefault(c => string.Equals(c.Email, email, StringComparison.OrdinalIgnoreCase));
            }
            if (contact is null)
            {
                contact = new Contact
                {
                    Id = Guid.NewGuid(),
                    OrganisationId = offer.OrganisationId,
                    FullName = person.FullName!.Trim(),
                    Phone = string.IsNullOrWhiteSpace(person.Phone) ? null : person.Phone.Trim(),
                    Email = email,
                    UserId = isAccount ? form.UserId : null,
                    CreatedAtUtc = now,
                };
                db.Contacts.Add(contact);
                known.Add(contact);
            }

            // The same person twice on the forms (the same email) is linked once, as the first entry says.
            if (!linkedContacts.Add(contact.Id))
            {
                continue;
            }
            db.ChildContacts.Add(new ChildContact
            {
                Id = Guid.NewGuid(),
                OrganisationId = offer.OrganisationId,
                ChildId = child.Id,
                ContactId = contact.Id,
                Relationship = person.Relationship!.Trim(),
                IsGuardian = person.IsGuardian,
                IsEmergencyContact = person.IsEmergencyContact,
                Pickup = EnrollmentStartRules.PickupOf(person),
                CreatedAtUtc = now,
            });
        }

        foreach (var alert in EnrollmentStartRules.Alerts(form))
        {
            db.HealthAlerts.Add(new HealthAlert
            {
                Id = Guid.NewGuid(),
                OrganisationId = offer.OrganisationId,
                ChildId = child.Id,
                Kind = alert.Kind,
                Name = alert.Name,
                IsSevere = alert.IsSevere,
                Instructions = alert.Instructions,
                CreatedAtUtc = now,
            });
        }

        if (form.PhotosAllowed is { } photos)
        {
            db.PhotoConsents.Add(new PhotoConsent
            {
                Id = Guid.NewGuid(),
                OrganisationId = offer.OrganisationId,
                ChildId = child.Id,
                IsGiven = photos,
                GivenBy = EnrollmentStartRules.ConsentGivenBy(form.SignedByName),
                RecordedAtUtc = form.SignedAtUtc.Value,
                RecordedByUserId = form.UserId,
            });
        }

        offer.ChildId = child.Id;
        // One save: the child, their people, alerts and consent land with the offer's link, or none does.
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static DateOnly Today(DateTimeOffset now, string timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);
}

/// <summary>Runs <see cref="EnrollmentStarting"/> once a minute, and when nudged.</summary>
public sealed class EnrollmentStarter(
    IServiceScopeFactory scopes, EnrollmentStartWake wake, TimeProvider time, ILogger<EnrollmentStarter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>();
                await EnrollmentStarting.StartDueAsync(options, time, logger, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "The start-date setup couldn't run; it tries again in a minute.");
            }

            try
            {
                await wake.WaitAsync(EnrollmentStartWake.CheckEvery, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
