using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Alaga.Web.Tablets;

/// <summary>
/// How a classroom tablet signs in (Milestone 1.2, task 4; docs/design/phase-1-spike.md, section 5).
/// Two cookies, both readable only by the server:
/// <list type="bullet">
/// <item>the device credential, set when a director registers the tablet and kept until it is
/// revoked: the organisation, the tablet's id and a random secret;</item>
/// <item>the tablet session, a sign-in of its own scheme made when a staff member unlocks the
/// tablet with their PIN, which ends when they lock it or after <see cref="SessionLength"/>.</item>
/// </list>
/// A request carrying a tablet session and no account sign-in is the tablet's; anything else is
/// Identity's, so a director signed in on a tablet is themselves, and office screens never open
/// for a tablet session.
/// </summary>
public static class TabletAuthentication
{
    public const string Scheme = "Tablet";

    /// <summary>The default scheme: picks the tablet session or the account sign-in for each request.</summary>
    public const string SelectorScheme = "Alaga";

    public const string SessionCookie = "Alaga.Tablet";

    public const string DeviceCookie = "Alaga.Device";

    public const string UnlockPath = "/tablet";

    public const string HomePath = "/tablet/home";

    /// <summary>The code for parents who check their children in and out themselves (gaps in the plan, task 3).</summary>
    public const string DoorPath = "/tablet/door";

    /// <summary>A tablet session lasts at most a shift; then the next person unlocks it again.</summary>
    public static readonly TimeSpan SessionLength = TimeSpan.FromHours(12);

    /// <summary>How long the device credential lasts in the browser before the tablet must be registered again.</summary>
    public static readonly TimeSpan DeviceCredentialLength = TimeSpan.FromDays(365);

    /// <summary>The policy for the tablet's own screens: an unlocked tablet session, read from its own cookie.</summary>
    public const string Policy = "Tablet";

    public static AuthorizationBuilder AddTabletPolicy(this AuthorizationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddPolicy(Policy, policy => policy
            .AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => TabletClaims.IsTablet(context.User)));
    }

    public static AuthenticationBuilder AddTabletAuthentication(this AuthenticationBuilder builder)
    {
        builder.AddCookie(Scheme, options =>
        {
            options.Cookie.Name = SessionCookie;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = SessionLength;
            options.SlidingExpiration = false;
            options.LoginPath = UnlockPath;
            // An unlocked tablet that opens an office page goes back to its own home screen.
            options.AccessDeniedPath = HomePath;
            options.LogoutPath = "/tablet/lock";
            // The browser counts the shift from when the tablet was unlocked, by its own clock: the end as a
            // date is by the site's, and a demo clock put back half a day or more would make it pass at once.
            // Max-Age goes before Expires (developer.mozilla.org, Set-Cookie, read December 23, 2026).
            options.Events.OnSigningIn = context =>
            {
                context.CookieOptions.MaxAge = SessionLength;
                return Task.CompletedTask;
            };
            // A revoked tablet, or a staff member who has left or lost their PIN, stops at the next request.
            options.Events.OnValidatePrincipal = async context =>
            {
                var tablets = context.HttpContext.RequestServices.GetRequiredService<TabletService>();
                if (context.Principal is null || !await tablets.IsSessionValidAsync(context.Principal, context.HttpContext.RequestAborted))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(Scheme);
                }
            };
        });

        builder.AddPolicyScheme(SelectorScheme, SelectorScheme, options =>
        {
            options.ForwardDefaultSelector = context =>
            {
                var identityCookie = context.RequestServices
                    .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                    .Get(IdentityConstants.ApplicationScheme).Cookie.Name ?? ".AspNetCore." + IdentityConstants.ApplicationScheme;
                return context.Request.Cookies.ContainsKey(SessionCookie) && !context.Request.Cookies.ContainsKey(identityCookie)
                    ? Scheme
                    : IdentityConstants.ApplicationScheme;
            };
        });
        return builder;
    }

    /// <summary>
    /// POST /tablet/lock ends the tablet session and goes back to the lock screen. It takes a form
    /// field so the antiforgery check runs: another site can't lock a tablet by posting to it.
    /// </summary>
    public static IEndpointRouteBuilder MapTabletLockEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/tablet/lock", async (HttpContext context, [Microsoft.AspNetCore.Mvc.FromForm] string? returnUrl) =>
        {
            await context.SignOutAsync(Scheme);
            return TypedResults.LocalRedirect(UnlockPath + "?locked=true");
        });
        return endpoints;
    }

    /// <summary>The device credential's three parts, as the cookie holds them.</summary>
    public sealed record DeviceCredential(Guid OrganisationId, Guid TabletId, byte[] Secret)
    {
        public static DeviceCredential New(Guid organisationId, Guid tabletId) =>
            new(organisationId, tabletId, RandomNumberGenerator.GetBytes(32));

        public byte[] SecretHash => SHA256.HashData(Secret);

        public override string ToString() => $"{OrganisationId:N}.{TabletId:N}.{Base64Url(Secret)}";

        public static DeviceCredential? Parse(string? value)
        {
            var parts = value?.Split('.');
            if (parts is not { Length: 3 }
                || !Guid.TryParseExact(parts[0], "N", out var organisationId)
                || !Guid.TryParseExact(parts[1], "N", out var tabletId))
            {
                return null;
            }
            try
            {
                var secret = Convert.FromBase64String(parts[2].Replace('-', '+').Replace('_', '/') + new string('=', (4 - parts[2].Length % 4) % 4));
                return secret.Length == 32 ? new DeviceCredential(organisationId, tabletId, secret) : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>Whether this credential's secret is the one whose hash is stored, compared in constant time.</summary>
        public bool Matches(byte[] storedHash) => CryptographicOperations.FixedTimeEquals(SecretHash, storedHash);

        private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static DeviceCredential? ReadDeviceCredential(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return DeviceCredential.Parse(context.Request.Cookies[DeviceCookie]);
    }

    public static void WriteDeviceCredential(HttpContext context, DeviceCredential credential, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(credential);
        context.Response.Cookies.Append(DeviceCookie, credential.ToString(), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            Expires = now + DeviceCredentialLength,
            Path = "/",
        });
    }

    public static void ForgetDeviceCredential(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Cookies.Delete(DeviceCookie, new CookieOptions { Path = "/" });
    }
}
