using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Family;

/// <summary>Which emails a guardian gets: true is on. Supply alerts always go, so they aren't here.</summary>
public sealed record FamilyEmailChoices(bool DailyReports, bool Messages, bool Announcements, bool Photos);

/// <summary>A guardian's email settings as their page shows them: the choices, and the addresses the emails go to.</summary>
public sealed record FamilyEmailSettings(FamilyEmailChoices Choices, IReadOnlyList<string> Addresses);

/// <summary>
/// A guardian's email settings (Milestone 1.5, task 3): they turn email off or on for daily
/// reports, messages from the centre, announcements and photo updates. The settings are kept on
/// their contact in the organisation they are signed in to, so they hold for each of their
/// children there; a parent with two contact records here (one per family, say) has both changed
/// together. Only a guardian who may see a child's records (<see cref="FamilyService"/>) has
/// settings. Saving goes through the tenant-scoped context, so it lands in the audit log.
/// </summary>
public sealed class FamilyEmailSettingsService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, FamilyService family)
{
    /// <summary>The signed-in guardian's settings, or null when they aren't a guardian of any child here.</summary>
    public async Task<FamilyEmailSettings?> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var contacts = await MyContactsAsync(db, cancellationToken);
        if (contacts.Count == 0)
        {
            return null;
        }
        // With two contact records, an email is shown on only when both have it on, as the senders
        // would still email the one that has it on.
        var choices = new FamilyEmailChoices(
            contacts.All(c => !c.ReportEmailsOff), contacts.All(c => !c.MessageEmailsOff),
            contacts.All(c => !c.AnnouncementEmailsOff), contacts.All(c => !c.PhotoEmailsOff));
        var addresses = contacts
            .Where(c => !string.IsNullOrWhiteSpace(c.Email))
            .Select(c => c.Email!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new FamilyEmailSettings(choices, addresses);
    }

    /// <summary>Saves the signed-in guardian's choices. Null when saved; otherwise why not.</summary>
    public async Task<string?> SaveAsync(FamilyEmailChoices choices, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choices);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var contacts = await MyContactsAsync(db, cancellationToken, tracked: true);
        if (contacts.Count == 0)
        {
            return Words.Of(NotAGuardian);
        }
        foreach (var contact in contacts)
        {
            contact.ReportEmailsOff = !choices.DailyReports;
            contact.MessageEmailsOff = !choices.Messages;
            contact.AnnouncementEmailsOff = !choices.Announcements;
            contact.PhotoEmailsOff = !choices.Photos;
        }
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    public const string NotAGuardian = "Only a child's guardian has email settings here.";

    /// <summary>
    /// The signed-in parent's contacts in this organisation that are a guardian of a child whose
    /// records they may see: the same rule as their own pages.
    /// </summary>
    private async Task<List<Contact>> MyContactsAsync(AlagaDbContext db, CancellationToken cancellationToken, bool tracked = false)
    {
        if (!family.IsParent() || AlagaClaims.UserIdOf(currentUser.User) is not { } userId)
        {
            return [];
        }
        var query = db.Contacts
            .Where(c => c.UserId == userId && c.Children.Any(l => l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp))
            .OrderBy(c => c.Id);
        return tracked
            ? await query.ToListAsync(cancellationToken)
            : await query.AsNoTracking().ToListAsync(cancellationToken);
    }
}
