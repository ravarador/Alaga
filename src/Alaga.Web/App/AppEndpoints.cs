using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;
using Alaga.Web.Staff;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;

namespace Alaga.Web.App;

/// <summary>
/// What the Android app (Milestone 1.7, task 2) calls to register a classroom tablet and unlock it
/// with a PIN: docs/design/app-sign-in.md. The endpoints live in the website (decision
/// 2026-12-05), beside the tablet services the web tablet uses. Two bearer token schemes, one for a
/// director's one-time sign-in and one for an unlocked tablet session, so neither can act as the
/// other, and neither opens office or family pages, which take cookies.
/// </summary>
public static class AppEndpoints
{
    public const string Prefix = "/api/app";

    /// <summary>The director's sign-in on the tablet, only to register it.</summary>
    public const string DirectorScheme = "AppDirector";

    /// <summary>An unlocked tablet session in the app, for a shift.</summary>
    public const string TabletScheme = "AppTablet";

    public const string DirectorPolicy = "AppDirector";

    public const string TabletPolicy = "AppTablet";

    /// <summary>The header that carries the tablet's device credential.</summary>
    public const string DeviceHeader = "Alaga-Device";

    /// <summary>How long the director's sign-in lasts: long enough to choose a centre and name the tablet.</summary>
    public static readonly TimeSpan DirectorTokenLength = TimeSpan.FromHours(1);

    public const string WrongPassword =
        "That email and password don't match an account. An account that signs in only with a passkey can't sign in in the app yet.";

    public const string UnknownTablet = "This tablet isn't registered, or it was removed. A director needs to register it again.";

    public static AuthenticationBuilder AddAppAuthentication(this AuthenticationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // The handler's refresh tokens aren't accepted anywhere: there is no refresh endpoint.
        builder.AddBearerToken(DirectorScheme, options => options.BearerTokenExpiration = DirectorTokenLength);
        builder.AddBearerToken(TabletScheme, options => options.BearerTokenExpiration = TabletAuthentication.SessionLength);
        return builder;
    }

    public static AuthorizationBuilder AddAppPolicies(this AuthorizationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddPolicy(DirectorPolicy, policy => policy
            .AddAuthenticationSchemes(DirectorScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => !TabletClaims.IsTablet(context.User)));
        builder.AddPolicy(TabletPolicy, policy => policy
            .AddAuthenticationSchemes(TabletScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => TabletClaims.IsTablet(context.User)));
        return builder;
    }

    /// <summary>The app's answers are JSON: the site's "not found" page never replaces them.</summary>
    public static IApplicationBuilder UseAppStatusCodes(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(Prefix) && context.Features.Get<IStatusCodePagesFeature>() is { } pages)
            {
                pages.Enabled = false;
            }
            return next(context);
        });

    public static IEndpointRouteBuilder MapAppEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var app = endpoints.MapGroup(Prefix).DisableAntiforgery();

        app.MapPost("/signin", SignInAsync).AllowAnonymous();
        app.MapGet("/centres", CentresAsync).RequireAuthorization(DirectorPolicy);
        app.MapPost("/tablets", RegisterAsync).RequireAuthorization(DirectorPolicy);
        app.MapGet("/tablet", TabletAsync).AllowAnonymous();
        app.MapGet("/door", DoorAsync).AllowAnonymous();
        app.MapPost("/unlock", UnlockAsync).AllowAnonymous();
        app.MapGet("/session", SessionAsync).RequireAuthorization(TabletPolicy);
        app.MapGet("/pins", PinsAsync).RequireAuthorization(TabletPolicy);
        app.MapPost("/unlocks", OfflineTriesAsync).AllowAnonymous();
        app.MapPut("/push", PushIdAsync).AllowAnonymous();
        return endpoints;
    }

    public sealed record SignInRequest(string? Email, string? Password);

    public sealed record CentreAnswer(Guid Id, string Name);

    public sealed record RegisterRequest(Guid CentreId, string? Name);

    public sealed record RegisterAnswer(string Credential, Guid TabletId);

    public sealed record TabletAnswer(string CentreName, string TabletName, IReadOnlyList<StaffAnswer> Staff, bool ParentsCheckIn);

    public sealed record StaffAnswer(Guid Id, string Name);

    public sealed record UnlockRequest(Guid StaffMemberId, string? Pin);

    public sealed record SessionAnswer(string StaffName, string TabletName, string CentreName);

    public sealed record Problem(string Message);

    /// <summary>Task 6: the app's Firebase installation ID, or null to stop notifications.</summary>
    public sealed record PushIdRequest(string? PushId);

    /// <summary>The PINs the app keeps to unlock with no connection, and when the server gave them (task 5).</summary>
    public sealed record PinsAnswer(DateTimeOffset IssuedAtUtc, IReadOnlyList<OfflinePin> Staff);

    /// <summary>Step 1: a director's email and password, with the web's lockout; an access token.</summary>
    private static async Task<IResult> SignInAsync(
        SignInRequest request, UserManager<AlagaUser> users, SignInManager<AlagaUser> signIn, ILoggerFactory loggers)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return Refused(StatusCodes.Status400BadRequest, Words.Of("Enter your email and password."));
        }
        var user = await users.FindByNameAsync(request.Email.Trim());
        if (user is null)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(WrongPassword));
        }
        // Each wrong password counts toward the same timed lockout as on the web (SignInRules).
        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            loggers.CreateLogger(typeof(AppEndpoints)).LogWarning("An app sign-in was refused because the account is locked");
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(SignInRules.LockedOutMessage));
        }
        if (!result.Succeeded)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(WrongPassword));
        }
        var principal = await signIn.CreateUserPrincipalAsync(user);
        return TypedResults.SignIn(principal, authenticationScheme: DirectorScheme);
    }

    /// <summary>Step 2: the centres where this person may register tablets, as on the office Tablets page.</summary>
    private static async Task<IResult> CentresAsync(HttpContext context, CurrentUser currentUser, TabletService tablets)
    {
        currentUser.User = context.User;
        var centres = await tablets.LoadAsync(context.RequestAborted);
        return centres.Count == 0
            ? Refused(StatusCodes.Status403Forbidden, Words.Of("Only a director can register a classroom tablet."))
            : TypedResults.Ok(centres.Select(c => new CentreAnswer(c.CentreId, c.CentreName)).ToList());
    }

    /// <summary>Step 3: registers the tablet; the app keeps the credential and forgets the director's token.</summary>
    private static async Task<IResult> RegisterAsync(RegisterRequest request, HttpContext context, CurrentUser currentUser, TabletService tablets)
    {
        currentUser.User = context.User;
        if (!StaffAccess.CanManage(context.User, request.CentreId))
        {
            return Refused(StatusCodes.Status403Forbidden, Words.Of("You can't manage tablets at this centre."));
        }
        try
        {
            var credential = await tablets.RegisterAsync(request.CentreId, request.Name, context.RequestAborted);
            return TypedResults.Ok(new RegisterAnswer(credential.ToString(), credential.TabletId));
        }
        catch (TabletRefusedException refused)
        {
            return Refused(StatusCodes.Status400BadRequest, refused.Message);
        }
    }

    /// <summary>Step 4: the lock screen: the tablet's centre and who can unlock it.</summary>
    private static async Task<IResult> TabletAsync(HttpContext context, TabletService tablets)
    {
        if (await IdentifyAsync(context, tablets) is not { } tablet)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(UnknownTablet));
        }
        var staff = await tablets.StaffForAsync(tablet, context.RequestAborted);
        return TypedResults.Ok(new TabletAnswer(
            tablet.CentreName, tablet.TabletName, staff.Select(s => new StaffAnswer(s.Id, s.FullName)).ToList(), tablet.ParentsCheckIn));
    }

    /// <summary>
    /// The code a parent scans at the door (gaps in the plan, task 3), or "no content" when the centre
    /// doesn't use one. The tablet is locked then, so only the device credential is needed.
    /// </summary>
    private static async Task<IResult> DoorAsync(HttpContext context, TabletService tablets, TimeProvider time)
    {
        if (await IdentifyAsync(context, tablets) is not { } tablet)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(UnknownTablet));
        }
        return DoorDrawing.For(tablet, time.GetUtcNow(), DoorDrawing.SiteOf(context.Request)) is { } code
            ? TypedResults.Ok(code)
            : TypedResults.NoContent();
    }

    /// <summary>Step 5: a PIN on this tablet, with the web's lockouts; a session token for the shift.</summary>
    private static async Task<IResult> UnlockAsync(UnlockRequest request, HttpContext context, TabletService tablets)
    {
        if (await IdentifyAsync(context, tablets) is not { } tablet)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(UnknownTablet));
        }
        var result = await tablets.UnlockAsync(tablet, request.StaffMemberId, request.Pin, context.RequestAborted);
        return result is { Succeeded: true, Principal: { } principal }
            ? TypedResults.SignIn(principal, authenticationScheme: TabletScheme)
            : Refused(StatusCodes.Status401Unauthorized, result.Message ?? Words.Of("That PIN isn't right. Try again."));
    }

    /// <summary>
    /// Step 6's check, which the classroom calls of tasks 3 and 4 make too: the session's tablet is
    /// the one whose credential came with the call, it isn't revoked, and the staff member is still
    /// at its centre with a PIN.
    /// </summary>
    private static async Task<IResult> SessionAsync(HttpContext context, TabletService tablets)
    {
        if (await SessionTabletAsync(context, tablets) is not { } tablet)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(UnknownTablet));
        }
        return TypedResults.Ok(new SessionAnswer(
            AlagaClaims.DisplayNameOf(context.User), tablet.TabletName, tablet.CentreName));
    }

    /// <summary>
    /// Task 5: the PINs this tablet keeps for unlocking with no connection. Only for an unlocked
    /// session on the tablet whose credential came with the call.
    /// </summary>
    private static async Task<IResult> PinsAsync(HttpContext context, TabletService tablets, TimeProvider time)
    {
        if (await SessionTabletAsync(context, tablets) is not { } tablet)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(UnknownTablet));
        }
        var issuedAt = time.GetUtcNow();
        return TypedResults.Ok(new PinsAnswer(issuedAt, await tablets.OfflinePinsAsync(tablet, context.RequestAborted)));
    }

    /// <summary>
    /// Task 5: the tries the app made with no connection, sent when it reconnects. Only the device
    /// credential is needed: after an offline unlock the app has no session token yet.
    /// </summary>
    private static async Task<IResult> OfflineTriesAsync(IReadOnlyList<OfflineTry> tries, HttpContext context, TabletService tablets)
    {
        if (await IdentifyAsync(context, tablets) is not { } tablet)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(UnknownTablet));
        }
        try
        {
            return TypedResults.Ok(await tablets.RecordOfflineTriesAsync(tablet, tries, context.RequestAborted));
        }
        catch (TabletRefusedException refused)
        {
            return Refused(StatusCodes.Status400BadRequest, refused.Message);
        }
    }

    /// <summary>
    /// Task 6: the app gives its push ID whenever Firebase gives it one, locked or not, so only the
    /// device credential is needed.
    /// </summary>
    private static async Task<IResult> PushIdAsync(PushIdRequest request, HttpContext context, TabletService tablets)
    {
        if (await IdentifyAsync(context, tablets) is not { } tablet)
        {
            return Refused(StatusCodes.Status401Unauthorized, Words.Of(UnknownTablet));
        }
        try
        {
            await tablets.SetPushIdAsync(tablet, request.PushId, context.RequestAborted);
            return TypedResults.NoContent();
        }
        catch (TabletRefusedException refused)
        {
            return Refused(StatusCodes.Status400BadRequest, refused.Message);
        }
    }

    /// <summary>The tablet behind a session call, or null when the session no longer holds.</summary>
    public static async Task<TabletIdentity?> SessionTabletAsync(HttpContext context, TabletService tablets)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tablets);
        var tablet = await IdentifyAsync(context, tablets);
        return tablet is not null
            && TabletClaims.TabletIdOf(context.User) == tablet.TabletId
            && await tablets.IsSessionValidAsync(context.User, context.RequestAborted)
            ? tablet
            : null;
    }

    /// <summary>The registered tablet whose credential came with the call, or null.</summary>
    internal static Task<TabletIdentity?> IdentifyAsync(HttpContext context, TabletService tablets) =>
        tablets.IdentifyAsync(TabletAuthentication.DeviceCredential.Parse(context.Request.Headers[DeviceHeader].ToString()), context.RequestAborted);

    private static IResult Refused(int status, string message) => TypedResults.Json(new Problem(message), statusCode: status);
}
