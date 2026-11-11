namespace Alaga.Web.Identity;

/// <summary>
/// Where to send someone after they sign in. Only an address on this site is followed, so a
/// link such as <c>/signin?ReturnUrl=https://elsewhere.example</c> can't send a signed-in person
/// to another site.
/// </summary>
public static class LocalUrl
{
    /// <summary>The page people land on after signing in when no other page asked for it.</summary>
    public const string AppHome = "/app";

    public static string OrDefault(string? returnUrl, string fallback = AppHome)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return fallback;
        }

        // A local path starts with one "/", and isn't "//host" or "/\host", which browsers treat as another site.
        var isLocal = returnUrl[0] == '/'
            && (returnUrl.Length == 1 || (returnUrl[1] != '/' && returnUrl[1] != '\\'))
            && !returnUrl.Any(char.IsControl);

        return isLocal ? returnUrl : fallback;
    }
}
