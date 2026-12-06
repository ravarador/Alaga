using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A child's enrollment forms (Milestone 2.5, task 4): what the family fills in after accepting a
/// place, on their own account, and signs. Started when the place is accepted, with what the
/// inquiry already said; saved as often as the family likes; locked once signed, with the PDF of
/// the forms as signed kept in the same row (the database refuses changes after signing). On the
/// start date (task 5) the child, guardians, pickup list and health alerts are made from it.
/// </summary>
public class EnrollmentForm : ITenantOwned
{
    public const int MaxNameLength = 100;

    public const int MaxHealthLength = 200;

    public const int MaxHealthNotesLength = 1000;

    public const int MaxSignerLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    /// <summary>The accepted offer the forms are for; one set of forms per offer.</summary>
    public Guid PlaceOfferId { get; set; }

    public PlaceOffer PlaceOffer { get; set; } = null!;

    /// <summary>The family's account, which alone fills in and signs the forms.</summary>
    public Guid UserId { get; set; }

    public required string ChildFirstName { get; set; }

    public required string ChildLastName { get; set; }

    public string? ChildPreferredName { get; set; }

    public DateOnly ChildDateOfBirth { get; set; }

    public string? Allergies { get; set; }

    /// <summary>The allergy can cause anaphylaxis (O. Reg. 137/15, s. 39 calls for a plan for it).</summary>
    public bool AllergyIsSevere { get; set; }

    public string? MedicalNeeds { get; set; }

    public string? DietaryNeeds { get; set; }

    /// <summary>What staff should do about the child's health needs.</summary>
    public string? HealthNotes { get; set; }

    /// <summary>The guardians, emergency contacts and people who may pick the child up, as JSON (see the web app's EnrollmentPerson).</summary>
    public string PeopleJson { get; set; } = "[]";

    /// <summary>The family's answer about photos of the child; null until they answer.</summary>
    public bool? PhotosAllowed { get; set; }

    /// <summary>
    /// The family's written authorization for sunscreen and other skin products, which O. Reg.
    /// 137/15, s. 40(4)(a) requires before staff apply them; null until they answer.
    /// </summary>
    public bool? SkinProductsAllowed { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? SavedAtUtc { get; set; }

    public DateTimeOffset? SignedAtUtc { get; set; }

    /// <summary>The name the family typed to sign.</summary>
    public string? SignedByName { get; set; }

    /// <summary>The forms as signed, as a PDF, made in the same save as the signature.</summary>
    public byte[]? SignedPdf { get; set; }
}
