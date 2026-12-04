using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A person linked to one or more children of an organisation: a parent or guardian, an
/// emergency contact, or someone who may (or may not) pick a child up. One contact can be linked
/// to siblings, so their details are kept once. A parent who signs in is linked to their account.
/// </summary>
public class Contact : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxPhoneLength = 50;

    public const int MaxEmailLength = 256;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public required string FullName { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    /// <summary>The contact's sign-in account, once they have one (a parent who accepted an invitation).</summary>
    public Guid? UserId { get; set; }

    public AlagaUser? User { get; set; }

    /// <summary>The profile photo in the photo store, if there is one. Shown only through short-lived links.</summary>
    public Guid? ProfilePhotoId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public List<ChildContact> Children { get; } = [];
}
