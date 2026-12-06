using Microsoft.AspNetCore.Identity;

namespace Alaga.Data.Entities;

/// <summary>
/// A person who signs in: staff, owners and parents alike. What they may do comes from their
/// <see cref="RoleAssignment"/> rows, not from the account itself, so one person can hold
/// different roles in different centres.
/// </summary>
public class AlagaUser : IdentityUser<Guid>
{
    /// <summary>The name shown in menus and lists, for example "Maria Santos".</summary>
    public required string DisplayName { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// The language the person chose for the app and the emails Alaga sends them (Milestone 4.4):
    /// "en" or "fr", or null until they choose one (then the device's choice applies, and emails are in English).
    /// </summary>
    public string? Language { get; set; }

    public List<RoleAssignment> RoleAssignments { get; } = [];
}
