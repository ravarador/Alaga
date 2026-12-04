using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Children;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Family;

/// <summary>One of a parent's children, as the parent's own pages show them.</summary>
public sealed record FamilyChild(
    Guid Id, string DisplayName, string FirstName, string LastName, string AgeText, DateOnly DateOfBirth, DateOnly? StartDate,
    string CentreName, string? RoomName, string Relationship, string? PhotoUrl,
    IReadOnlyList<HealthBadge> Badges, IReadOnlyList<AlertRow> Alerts);

/// <summary>
/// The thin parent view (Milestone 1.1, task 6): the children a signed-in parent is a guardian
/// of, and nothing else. A parent sees a child only when all of these hold:
/// they hold the parent role in the organisation they are signed in to; their account is linked
/// to a contact of that organisation; and that contact is the child's guardian and isn't marked
/// "may not pick up". The last rule keeps a guardian under, for example, a court order away from
/// the child's records until a director decides otherwise (STATUS, "Waiting on Ravni").
/// Other contacts, pickup lists and notes are never shown here.
/// </summary>
public sealed class FamilyService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, ChildrenService children, PhotoLinks photoLinks)
{
    /// <summary>True when the signed-in person is a parent in the current organisation.</summary>
    public bool IsParent() => AlagaClaims.RolesOf(currentUser.User).Any(r => r.Role == Role.Parent);

    public async Task<IReadOnlyList<FamilyChild>> LoadMyChildrenAsync(CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId: null, cancellationToken);
        return links
            .Select(ToFamilyChild)
            .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>One of the parent's children, or null when it isn't theirs to see.</summary>
    public async Task<FamilyChild?> LoadMyChildAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId, cancellationToken);
        return links.Count == 0 ? null : ToFamilyChild(links[0]);
    }

    private async Task<List<ChildContact>> MyLinksAsync(Guid? childId, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        if (!IsParent() || AlagaClaims.UserIdOf(user) is not { } userId)
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // The context is scoped to the organisation the parent is signed in to, so a contact of
        // another organisation never matches, even for the same account.
        var query = db.ChildContacts.AsNoTracking()
            .Where(l => l.Contact.UserId == userId && l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp);
        if (childId is { } id)
        {
            query = query.Where(l => l.ChildId == id);
        }
        var links = await query
            .Include(l => l.Child).ThenInclude(c => c.Centre)
            .Include(l => l.Child).ThenInclude(c => c.Room)
            .Include(l => l.Child).ThenInclude(c => c.HealthAlerts)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        // A child linked to the parent twice (two contact records) shows once.
        return links.GroupBy(l => l.ChildId).Select(g => g.First()).ToList();
    }

    private FamilyChild ToFamilyChild(ChildContact link)
    {
        var child = link.Child;
        var alerts = child.HealthAlerts
            .OrderByDescending(a => a.IsSevere)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new AlertRow(a.Id, a.Kind, a.Name, a.IsSevere, a.Instructions))
            .ToList();
        return new FamilyChild(
            child.Id, child.DisplayName, child.FirstName, child.LastName,
            ChildRules.AgeText(child.DateOfBirth, children.Today()), child.DateOfBirth, child.StartDate,
            child.Centre.Name, child.Room?.Name, link.Relationship,
            photoLinks.For(currentUser.User, child.OrganisationId, child.ProfilePhotoId),
            ChildrenService.BadgesFor(alerts.Select(a => (a.Name, a.IsSevere, a.Kind))),
            alerts);
    }
}
