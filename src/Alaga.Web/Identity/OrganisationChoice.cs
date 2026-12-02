using System.Globalization;

namespace Alaga.Web.Identity;

/// <summary>
/// Which organisation a person last chose on this device, kept in its own cookie so it lasts
/// through sign-out, the next sign-in and Identity's claim refreshes. The cookie only says which
/// organisation to prefer: the claims factory checks the person still holds a role there, so
/// editing it can't reach another organisation's data.
/// </summary>
public static class OrganisationChoice
{
    public const string CookieName = ".Alaga.Organisation";

    public const string SwitchPath = "/app/organisation/switch";

    private static readonly object ItemKey = new();

    /// <summary>The organisation chosen in this request, or else the one the cookie holds.</summary>
    public static Guid? Read(HttpContext context)
    {
        if (context.Items.TryGetValue(ItemKey, out var item) && item is Guid chosen)
        {
            return chosen;
        }
        return Guid.TryParse(context.Request.Cookies[CookieName], out var id) && id != Guid.Empty ? id : null;
    }

    /// <summary>Remembers <paramref name="organisationId"/> on this device, starting with this request.</summary>
    public static void Write(HttpContext context, Guid organisationId)
    {
        context.Items[ItemKey] = organisationId;
        context.Response.Cookies.Append(CookieName, organisationId.ToString("D", CultureInfo.InvariantCulture), new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(365),
        });
    }
}
