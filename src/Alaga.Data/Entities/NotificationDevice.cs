using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A browser on which a parent turned Alaga's notifications on (gaps in the plan, task 4): on their phone,
/// or their computer. What the browser gave the site to reach it by is kept as bytes, so the audit log has
/// only its hash. The row goes when they turn notifications off or sign out there, and when the browser's
/// push service says that it is gone.
/// </summary>
public class NotificationDevice : ITenantOwned
{
    public const int MaxNameLength = 100;

    public const int MaxSiteLength = 300;

    /// <summary>The oldest gives way when somebody turns notifications on in one more.</summary>
    public const int MaxPerPerson = 10;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid UserId { get; set; }

    public AlagaUser User { get; set; } = null!;

    /// <summary>What the parent knows it by, in English: "iPhone", "Chrome on Windows".</summary>
    public required string Name { get; set; }

    /// <summary>
    /// Where the browser has Alaga open, "https://alaga.example/": what a notification leads to is there. The
    /// address the site itself is reached at isn't always set up (Alaga:PublicBaseUrl), and this is it.
    /// </summary>
    public required string Site { get; set; }

    /// <summary>The address at the browser's push service, in ASCII. One browser is one person's: the last who turned notifications on there.</summary>
    public required byte[] Address { get; set; }

    /// <summary>The browser's public key, which its notifications are encrypted for.</summary>
    public required byte[] PublicKey { get; set; }

    /// <summary>The secret the browser made to go with it.</summary>
    public required byte[] Secret { get; set; }

    public DateTimeOffset TurnedOnAtUtc { get; set; }
}
