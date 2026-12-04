using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Identity;

namespace Alaga.Web.Children;

/// <summary>
/// Who may see and change children's records (Milestone 1.1, task 2). Owners, regional managers
/// and directors add and change them; educators see them. A role with no centre covers every
/// centre in the organisation. Billing admins never see children (product plan, roles table);
/// parents see only their own, on their own page (task 6).
/// </summary>
public static class ChildrenAccess
{
    public static readonly IReadOnlySet<Role> Managers = new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director };

    public static readonly IReadOnlySet<Role> Viewers = new HashSet<Role>(Managers) { Role.Educator };

    public static bool CanManage(ClaimsPrincipal user, Guid centreId) => Covers(user, Managers, centreId);

    public static bool CanSee(ClaimsPrincipal user, Guid centreId) => Covers(user, Viewers, centreId);

    /// <summary>True when the person's only way into the children area is as a parent.</summary>
    public static bool IsOnlyParent(ClaimsPrincipal user)
    {
        var roles = AlagaClaims.RolesOf(user).Select(r => r.Role).ToHashSet();
        return roles.Contains(Role.Parent) && !roles.Overlaps(Viewers);
    }

    private static bool Covers(ClaimsPrincipal user, IReadOnlySet<Role> roles, Guid centreId) =>
        AlagaClaims.RolesOf(user).Any(r => roles.Contains(r.Role) && (r.CentreId is null || r.CentreId == centreId));
}
