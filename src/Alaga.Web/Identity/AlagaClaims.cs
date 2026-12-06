using System.Globalization;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Alaga.Web.Identity;

/// <summary>Claims Alaga adds to a signed-in person's cookie, on top of Identity's own.</summary>
public static class AlagaClaims
{
    /// <summary>The name shown in the app, for example "Demo Director".</summary>
    public const string DisplayName = "alaga:display_name";

    /// <summary>The organisation the person is working in now. Every database query is limited to it.</summary>
    public const string OrganisationId = "alaga:organisation_id";

    /// <summary>The name of <see cref="OrganisationId"/>, for menus.</summary>
    public const string OrganisationName = "alaga:organisation_name";

    /// <summary>
    /// One claim per role in the current organisation: the role's name, then a colon and the
    /// centre id for a role over one centre, for example "Director:0a1a…" or "Owner".
    /// </summary>
    public const string Role = "alaga:role";

    /// <summary>The language the person chose (Milestone 4.4): "fr", or none for English.</summary>
    public const string Language = "alaga:language";

    /// <summary>The signed-in person's chosen language, or null when they chose none or are signed out.</summary>
    public static string? LanguageOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? user.FindFirstValue(Language) : null;

    /// <summary>The signed-in person's display name, falling back to their email.</summary>
    public static string DisplayNameOf(ClaimsPrincipal user) =>
        user.FindFirstValue(DisplayName) ?? user.Identity?.Name ?? "";

    /// <summary>The organisation the person is signed in to, or null if they hold no role anywhere.</summary>
    public static Guid? OrganisationIdOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
            && Guid.TryParse(user.FindFirstValue(OrganisationId), out var id)
            && id != Guid.Empty
                ? id
                : null;

    /// <summary>The signed-in person's account id, or null when signed out.</summary>
    public static Guid? UserIdOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
            && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                ? id
                : null;

    /// <summary>The person's roles in the current organisation, read back from their <see cref="Role"/> claims.</summary>
    public static IReadOnlyList<(Role Role, Guid? CentreId)> RolesOf(ClaimsPrincipal user)
    {
        var roles = new List<(Role, Guid?)>();
        foreach (var claim in user.FindAll(Role))
        {
            if (TryParseRole(claim.Value, out var role, out var centreId))
            {
                roles.Add((role, centreId));
            }
        }
        return roles;
    }

    /// <summary>The <see cref="Role"/> claim value for one role.</summary>
    public static string RoleValue(Role role, Guid? centreId) =>
        centreId is { } id ? $"{role}:{id.ToString("D", CultureInfo.InvariantCulture)}" : role.ToString();

    private static bool TryParseRole(string value, out Role role, out Guid? centreId)
    {
        centreId = null;
        var parts = value.Split(':', 2);
        if (!Enum.TryParse(parts[0], ignoreCase: false, out role) || !Enum.IsDefined(role))
        {
            return false;
        }
        if (parts.Length == 1)
        {
            return true;
        }
        if (Guid.TryParse(parts[1], out var id))
        {
            centreId = id;
            return true;
        }
        return false;
    }

    /// <summary>
    /// One claim per organisation the person holds a role in, current one included: its id, a
    /// space, then its name. The organisation switcher lists these.
    /// </summary>
    public const string Organisation = "alaga:organisation";

    /// <summary>The <see cref="Organisation"/> claim value for one organisation.</summary>
    public static string OrganisationValue(Guid organisationId, string name) =>
        $"{organisationId.ToString("D", CultureInfo.InvariantCulture)} {name}";

    /// <summary>Every organisation the person can switch to, in the order of their claims.</summary>
    public static IReadOnlyList<(Guid Id, string Name)> OrganisationsOf(ClaimsPrincipal user)
    {
        var organisations = new List<(Guid, string)>();
        if (user.Identity?.IsAuthenticated != true)
        {
            return organisations;
        }
        foreach (var claim in user.FindAll(Organisation))
        {
            var parts = claim.Value.Split(' ', 2);
            if (parts.Length == 2 && Guid.TryParse(parts[0], out var id) && id != Guid.Empty)
            {
                organisations.Add((id, parts[1]));
            }
        }
        return organisations;
    }

    /// <summary>
    /// The organisation a person works in: the one they last chose on this device if they still
    /// hold a role there, otherwise the first by name. Null when they hold no role anywhere.
    /// </summary>
    public static Guid? ChooseOrganisation(IReadOnlyList<Membership> memberships, Guid? chosen) =>
        chosen is { } id && memberships.Any(m => m.OrganisationId == id)
            ? id
            : memberships.Count == 0 ? null : memberships[0].OrganisationId;
}

/// <summary>Builds the signed-in person's claims when they sign in.</summary>
/// <remarks>
/// Identity calls this at sign-in, when the person switches organisation, and when its security
/// stamp check replaces the cookie's claims (every 30 minutes by default, see
/// SecurityStampValidatorOptions.ValidationInterval). Each time, roles are read again and the
/// organisation chosen on this device (see <see cref="OrganisationChoice"/>) is kept.
/// </remarks>
public class AlagaClaimsPrincipalFactory(
    UserManager<AlagaUser> userManager,
    IOptions<IdentityOptions> options,
    MembershipReader membershipReader,
    IHttpContextAccessor httpContextAccessor,
    SupportReader supportReader)
    : UserClaimsPrincipalFactory<AlagaUser>(userManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AlagaUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AlagaClaims.DisplayName, user.DisplayName));
        // A person who chose no language follows this device's choice (the language cookie).
        if (user.Language is { } language)
        {
            identity.AddClaim(new Claim(AlagaClaims.Language, Localization.Languages.Normalize(language)));
        }

        // Milestone 4.5, task 1: Alaga's support staff may open the support console.
        if (await supportReader.IsStaffAsync(user.Id))
        {
            identity.AddClaim(new Claim(Support.SupportClaims.Staff, "true"));
        }

        var memberships = await membershipReader.ForUserAsync(user.Id);
        foreach (var organisation in memberships.DistinctBy(m => m.OrganisationId))
        {
            identity.AddClaim(new Claim(AlagaClaims.Organisation,
                AlagaClaims.OrganisationValue(organisation.OrganisationId, organisation.OrganisationName)));
        }

        var chosen = httpContextAccessor.HttpContext is { } http ? OrganisationChoice.Read(http) : null;
        if (AlagaClaims.ChooseOrganisation(memberships, chosen) is { } organisationId)
        {
            var inOrganisation = memberships.Where(m => m.OrganisationId == organisationId).ToList();
            identity.AddClaim(new Claim(AlagaClaims.OrganisationId, organisationId.ToString("D", CultureInfo.InvariantCulture)));
            identity.AddClaim(new Claim(AlagaClaims.OrganisationName, inOrganisation[0].OrganisationName));
            foreach (var membership in inOrganisation)
            {
                identity.AddClaim(new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(membership.Role, membership.CentreId)));
            }
            // In a support session: each request checks it is still open (see SupportSessionCheck).
            if (inOrganisation.FirstOrDefault(m => m.SupportSessionId is not null)?.SupportSessionId is { } sessionId)
            {
                identity.AddClaim(new Claim(Support.SupportClaims.Session, sessionId.ToString("D", CultureInfo.InvariantCulture)));
            }
        }

        return identity;
    }
}
