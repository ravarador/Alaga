using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Identity;

namespace Alaga.Web.Setup;

/// <summary>
/// Who may change the organisation's setup (Milestone 0.3, task 5). A role with no centre covers
/// every centre in the organisation; a role at one centre covers only that centre.
/// </summary>
public static class SetupAccess
{
    /// <summary>The roles that add and change rooms.</summary>
    public static readonly IReadOnlySet<Role> RoomManagers = new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director };

    /// <summary>The roles that see rooms: the managers, and educators for the rooms they work in.</summary>
    public static readonly IReadOnlySet<Role> RoomViewers = new HashSet<Role>(RoomManagers) { Role.Educator };

    /// <summary>Only the owner renames the organisation and adds or renames centres.</summary>
    public static bool CanManageOrganisation(ClaimsPrincipal user) =>
        AlagaClaims.RolesOf(user).Any(r => r.Role == Role.Owner);

    public static bool CanManageRooms(ClaimsPrincipal user, Guid centreId) => Covers(user, RoomManagers, centreId);

    /// <summary>Who enters a centre's menu (Milestone 1.3, task 3): the same people who set up its rooms.</summary>
    public static bool CanManageMenus(ClaimsPrincipal user, Guid centreId) => Covers(user, RoomManagers, centreId);

    /// <summary>Who sets a centre's daily report send time and sends its reports (Milestone 1.3, task 4).</summary>
    public static bool CanSendReports(ClaimsPrincipal user, Guid centreId) => Covers(user, RoomManagers, centreId);

    /// <summary>
    /// Who sees a centre's inquiries and runs its waitlist (Milestone 2.5): the same people who set
    /// up its rooms, since they decide who gets a place in them.
    /// </summary>
    public static bool CanManageEnrollment(ClaimsPrincipal user, Guid centreId) => Covers(user, RoomManagers, centreId);

    /// <summary>Who publishes a centre's parent handbook and program statement and sees who signed (Milestone 2.6, task 2).</summary>
    public static bool CanManageDocuments(ClaimsPrincipal user, Guid centreId) => Covers(user, RoomManagers, centreId);

    /// <summary>
    /// Who handles what parents raise with a centre (gaps in the plan, task 11). One about someone who runs
    /// the centre is for the owner alone (<see cref="CanManageOrganisation"/>).
    /// </summary>
    public static bool CanHandleConcerns(ClaimsPrincipal user, Guid centreId) => Covers(user, RoomManagers, centreId);

    public static bool CanSeeRooms(ClaimsPrincipal user, Guid centreId) => Covers(user, RoomViewers, centreId);

    private static bool Covers(ClaimsPrincipal user, IReadOnlySet<Role> roles, Guid centreId) =>
        AlagaClaims.RolesOf(user).Any(r => roles.Contains(r.Role) && (r.CentreId is null || r.CentreId == centreId));
}
