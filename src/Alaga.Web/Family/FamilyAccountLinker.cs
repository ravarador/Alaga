using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Family;

/// <summary>
/// Links a child's guardian to the parent's sign-in (QA BUG-003). A parent sees a child on My
/// children only through a contact linked to their account (<see cref="Contact.UserId"/>), and
/// until this fix only Alaga's own enrollment set that link, so a parent invited from People never
/// saw a child the director had added by hand or imported.
/// <para>
/// The rule: in one organisation, a contact that is a guardian of at least one child and has no
/// sign-in yet is linked to the account with the same email (letter case aside), when that account
/// has confirmed its email (it accepted an invitation, or already had an account) and holds a
/// Parent role in the organisation. An account is one contact per organisation (the unique index
/// on <c>Contacts</c>), so an account that already has a contact here keeps it, and when several
/// guardians share the email the oldest is linked. Staff accounts with the same email aren't
/// linked: the family pages are for the Parent role only.
/// </para>
/// <para>
/// It runs when the link can first be made: when a parent accepts an invitation, when a parent
/// role is added to an account that already exists, and when a director adds or changes a contact
/// or imports children. The context must be scoped to one organisation; the change is audited as
/// whoever the context's actor is.
/// </para>
/// </summary>
public static class FamilyAccountLinker
{
    /// <summary>
    /// After a person accepts an invitation and so confirms their email: in each organisation
    /// where they are a parent, links them to the guardian with their email. Audited as them.
    /// </summary>
    public static async Task<int> LinkAcceptedAccountAsync(
        DbContextOptions<AlagaDbContext> options, TimeProvider time, AlagaUser user, CancellationToken cancellationToken)
    {
        if (!user.EmailConfirmed || user.Email is null)
        {
            return 0;
        }
        List<Guid> organisations;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            organisations = await system.RoleAssignments
                .Where(r => r.UserId == user.Id && r.Role == Role.Parent)
                .Select(r => r.OrganisationId).Distinct().ToListAsync(cancellationToken);
        }
        var linked = 0;
        foreach (var organisationId in organisations)
        {
            await using var db = new AlagaDbContext(
                options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)),
                new FixedAuditActor(user.Id, user.DisplayName), time);
            linked += await LinkAsync(db, [user.Email], cancellationToken);
        }
        return linked;
    }

    /// <summary>
    /// Links the organisation's unlinked guardians to their parent accounts, only for these
    /// emails when <paramref name="emails"/> is given. Saves, and returns how many were linked.
    /// </summary>
    public static async Task<int> LinkAsync(AlagaDbContext db, IEnumerable<string?>? emails, CancellationToken cancellationToken)
    {
        List<string>? wanted = null;
        if (emails is not null)
        {
            wanted = emails.Select(e => e?.Trim()).OfType<string>().Where(e => e.Length > 0)
                .Select(e => e.ToUpperInvariant()).Distinct().ToList();
            if (wanted.Count == 0)
            {
                return 0;
            }
        }

        // The context's tenant scope limits roles and contacts to its organisation.
        var parents = db.RoleAssignments.Where(r => r.Role == Role.Parent).Select(r => r.UserId);
        var accountsQuery = db.Users.AsNoTracking()
            .Where(u => u.EmailConfirmed && u.NormalizedEmail != null && parents.Contains(u.Id))
            .Where(u => !db.Contacts.Any(c => c.UserId == u.Id));
        if (wanted is not null)
        {
            accountsQuery = accountsQuery.Where(u => wanted.Contains(u.NormalizedEmail!));
        }
        var accounts = await accountsQuery.Select(u => new { u.Id, Email = u.NormalizedEmail! }).ToListAsync(cancellationToken);
        if (accounts.Count == 0)
        {
            return 0;
        }

        var accountEmails = accounts.Select(a => a.Email).ToList();
        var contacts = await db.Contacts
            .Where(c => c.UserId == null && c.Email != null && accountEmails.Contains(c.Email.ToUpper()))
            .Where(c => c.Children.Any(l => l.IsGuardian))
            .OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var linked = 0;
        foreach (var account in accounts)
        {
            var contact = contacts.FirstOrDefault(c => string.Equals(c.Email!.Trim(), account.Email, StringComparison.OrdinalIgnoreCase));
            if (contact is not null)
            {
                contact.UserId = account.Id;
                linked++;
            }
        }
        if (linked > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        return linked;
    }
}
