using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Family;

/// <summary>What a guardian hears about by email, or as a notification: true is on. What always comes isn't here.</summary>
public sealed record FamilyNewsChoices(bool DailyReports, bool Messages, bool Announcements, bool Photos);

/// <summary>A guardian's settings as their page shows them: what they get by email and as a notification, and the addresses the emails go to.</summary>
public sealed record FamilyEmailSettings(FamilyNewsChoices Choices, FamilyNewsChoices Notifications, IReadOnlyList<string> Addresses);

/// <summary>
/// A guardian's settings (Milestone 1.5, task 3): they turn email off or on for daily reports,
/// messages from the centre, announcements and photo updates, and the notifications on their phone
/// (gaps in the plan, task 4) apart from it. The settings are kept on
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
        var choices = new FamilyNewsChoices(
            contacts.All(c => !c.ReportEmailsOff), contacts.All(c => !c.MessageEmailsOff),
            contacts.All(c => !c.AnnouncementEmailsOff), contacts.All(c => !c.PhotoEmailsOff));
        var notifications = new FamilyNewsChoices(
            contacts.All(c => !c.ReportNotificationsOff), contacts.All(c => !c.MessageNotificationsOff),
            contacts.All(c => !c.AnnouncementNotificationsOff), contacts.All(c => !c.PhotoNotificationsOff));
        var addresses = contacts
            .Where(c => !string.IsNullOrWhiteSpace(c.Email))
            .Select(c => c.Email!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new FamilyEmailSettings(choices, notifications, addresses);
    }

    /// <summary>Saves the signed-in guardian's choices. Null when saved; otherwise why not.</summary>
    /// <param name="choices">What they get by email.</param>
    /// <param name="notifications">What they get as a notification, or null to leave that as it is.</param>
    public async Task<string?> SaveAsync(FamilyNewsChoices choices, FamilyNewsChoices? notifications = null, CancellationToken cancellationToken = default)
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
            if (notifications is not null)
            {
                contact.ReportNotificationsOff = !notifications.DailyReports;
                contact.MessageNotificationsOff = !notifications.Messages;
                contact.AnnouncementNotificationsOff = !notifications.Announcements;
                contact.PhotoNotificationsOff = !notifications.Photos;
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    public const string NotAGuardian = "Only a child's guardian has these settings here.";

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
