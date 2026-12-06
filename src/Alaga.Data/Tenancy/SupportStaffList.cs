using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data.Tenancy;

/// <summary>What making the support staff match the list changed.</summary>
/// <param name="NoAccount">Emails in the list with no confirmed account yet: they are added once they have one.</param>
public sealed record SupportStaffChange(int Added, int Removed, IReadOnlyList<string> NoAccount);

/// <summary>
/// Alaga's support staff come from the migration service's <c>Support:Staff</c> setting, a list of
/// account emails (Milestone 4.5, task 1): at each start, the table is made to match it, so adding
/// or removing someone is a settings change and a deploy, never a change made from inside the app.
/// </summary>
public static class SupportStaffList
{
    public const string Setting = "Support:Staff";

    /// <summary>
    /// Makes <see cref="AlagaDbContext.SupportStaff"/> hold exactly the confirmed accounts with
    /// these <paramref name="emails"/>. The context needs no tenant scope: accounts and support
    /// staff belong to no organisation.
    /// </summary>
    public static async Task<SupportStaffChange> ApplyAsync(AlagaDbContext db, IEnumerable<string> emails, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var wanted = emails
            .Select(e => e.Trim())
            .Where(e => e.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var normalised = wanted.Select(e => e.ToUpperInvariant()).ToList();
        var accounts = await db.Users
            .Where(u => u.EmailConfirmed && u.NormalizedEmail != null && normalised.Contains(u.NormalizedEmail))
            .Select(u => new { u.Id, u.NormalizedEmail })
            .ToListAsync(cancellationToken);
        var current = await db.SupportStaff.ToListAsync(cancellationToken);

        var wantedIds = accounts.Select(a => a.Id).ToHashSet();
        var removed = current.Where(s => !wantedIds.Contains(s.UserId)).ToList();
        db.SupportStaff.RemoveRange(removed);
        var added = wantedIds.Except(current.Select(s => s.UserId)).ToList();
        db.SupportStaff.AddRange(added.Select(id => new SupportStaffMember { UserId = id, AddedAtUtc = nowUtc }));
        await db.SaveChangesAsync(cancellationToken);

        var found = accounts.Select(a => a.NormalizedEmail).ToHashSet();
        return new(added.Count, removed.Count, wanted.Where(e => !found.Contains(e.ToUpperInvariant())).ToList());
    }
}
