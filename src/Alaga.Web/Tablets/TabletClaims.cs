using System.Security.Claims;
using Alaga.Web.Identity;

namespace Alaga.Web.Tablets;

/// <summary>
/// The sign-in a classroom tablet holds after a staff member unlocks it with their PIN
/// (Milestone 1.2, task 4). It names the organisation, so every query stays inside it, but it holds
/// no role and no account: a tablet opens only the tablet screens, never the office ones.
/// </summary>
public static class TabletClaims
{
    public const string TabletId = "alaga:tablet_id";

    public const string TabletName = "alaga:tablet_name";

    public const string CentreId = "alaga:tablet_centre_id";

    public const string StaffMemberId = "alaga:staff_member_id";

    public static ClaimsPrincipal Principal(Guid organisationId, Guid centreId, Guid tabletId, string tabletName, Guid staffMemberId, string staffName) =>
        new(new ClaimsIdentity(
            [
                new Claim(AlagaClaims.OrganisationId, organisationId.ToString()),
                new Claim(AlagaClaims.DisplayName, staffName),
                new Claim(CentreId, centreId.ToString()),
                new Claim(TabletId, tabletId.ToString()),
                new Claim(TabletName, tabletName),
                new Claim(StaffMemberId, staffMemberId.ToString()),
            ],
            TabletAuthentication.Scheme));

    public static bool IsTablet(ClaimsPrincipal user) => TabletIdOf(user) is not null;

    public static Guid? TabletIdOf(ClaimsPrincipal user) => Id(user, TabletId);

    public static Guid? CentreIdOf(ClaimsPrincipal user) => Id(user, CentreId);

    public static Guid? StaffMemberIdOf(ClaimsPrincipal user) => Id(user, StaffMemberId);

    public static string? TabletNameOf(ClaimsPrincipal user) => user.FindFirstValue(TabletName);

    private static Guid? Id(ClaimsPrincipal user, string type) =>
        user.Identity?.IsAuthenticated == true && Guid.TryParse(user.FindFirstValue(type), out var id) ? id : null;
}
