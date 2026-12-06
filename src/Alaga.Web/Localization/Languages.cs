using System.Globalization;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Localization;

/// <summary>
/// The app's languages (Milestone 4.4): English, and French for Ontario's francophone centres and
/// families. Each person chooses theirs; it is kept on their account, so it follows them to every
/// device, and in a cookie, so the sign-in page is in it too.
/// </summary>
public static class Languages
{
    public const string English = "en";

    public const string French = "fr";

    /// <summary>Where the language form posts: it saves the choice and goes back to the page.</summary>
    public const string ChoosePath = "/language";

    /// <summary>The cookie that keeps the choice on this device, as ASP.NET Core's request localization names it.</summary>
    public static readonly string CookieName = CookieRequestCultureProvider.DefaultCookieName;

    /// <summary>
    /// The header the classroom tablet app sends with the language it shows (Milestone 4.4,
    /// task 5), so the messages the app's endpoints answer with come back in it.
    /// </summary>
    public const string LanguageHeader = "Alaga-Language";

    /// <summary>The cultures the app's text comes in: the UI culture picks the words.</summary>
    public static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en");

    public static readonly CultureInfo FrenchCulture = CultureInfo.GetCultureInfo("fr-CA");

    /// <summary>A language code as the app keeps it: "fr" for French ("fr", or a culture such as "fr-CA"), or "en" for anything else.</summary>
    public static string Normalize(string? language) =>
        language?.Trim() is { } code
        && (code.Equals(French, StringComparison.OrdinalIgnoreCase) || code.StartsWith(French + "-", StringComparison.OrdinalIgnoreCase))
            ? French
            : English;

    /// <summary>The language of the text shown now.</summary>
    public static string Current => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == French ? French : English;

    public static bool IsFrench => Current == French;

    public static CultureInfo CultureOf(string? language) => Normalize(language) == French ? FrenchCulture : EnglishCulture;

    /// <summary>A short date in the language shown now: "Dec 6, 2026" or "6 déc. 2026".</summary>
    public static string ShortDate(DateTimeOffset date) =>
        IsFrench ? date.ToString("d MMM yyyy", FrenchCulture) : date.ToString("MMM d, yyyy", EnglishCulture);

    /// <summary>The other language, which the switch in the header offers, named in itself.</summary>
    public static (string Code, string Name) Other => IsFrench ? (English, "English") : (French, "Français");

    /// <summary>
    /// Runs <paramref name="work"/> with the text in <paramref name="language"/>, for things made
    /// for someone other than the person signed in, such as an email to a parent.
    /// </summary>
    public static T In<T>(string? language, Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureOf(language);
        try
        {
            return work();
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    /// <summary>
    /// Request localization for every request, including the one that opens an interactive page's
    /// connection, so the page keeps the language: the signed-in person's choice, then this
    /// device's cookie, then the tablet app's <see cref="LanguageHeader"/>, then English. Only the UI culture (the words) changes; how numbers and
    /// dates are formatted stays as it was, and each screen picks French formats as it is translated.
    /// </summary>
    public static RequestLocalizationOptions Options()
    {
        var formats = CultureInfo.CurrentCulture;
        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(formats, EnglishCulture),
            SupportedCultures = [formats],
            SupportedUICultures = [EnglishCulture, FrenchCulture],
            FallBackToParentUICultures = true,
        };
        options.RequestCultureProviders.Clear();
        options.RequestCultureProviders.Add(new CustomRequestCultureProvider(context =>
        {
            var language = AlagaClaims.LanguageOf(context.User)
                ?? (context.Request.Cookies.TryGetValue(CookieName, out var cookie)
                    && CookieRequestCultureProvider.ParseCookieValue(cookie) is { } parsed && parsed.UICultures.Count > 0
                        ? parsed.UICultures[0].Value
                        : null)
                ?? (context.Request.Headers[LanguageHeader].FirstOrDefault() is { Length: > 0 } header ? header : null);
            return Task.FromResult<ProviderCultureResult?>(
                language is null ? null : new ProviderCultureResult(formats.Name, CultureOf(language).Name));
        }));
        return options;
    }

    /// <summary>
    /// POST /language: saves the person's choice (on their account when signed in, and on this
    /// device) and goes back to the page they were on. A form post, so antiforgery applies.
    /// </summary>
    public static IEndpointRouteBuilder MapLanguageEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(ChoosePath, async (
            HttpContext context,
            [FromServices] UserManager<AlagaUser> userManager,
            [FromServices] SignInManager<AlagaUser> signInManager,
            [FromForm] string? language,
            [FromForm] string? returnUrl) =>
        {
            var chosen = Normalize(language);
            context.Response.Cookies.Append(
                CookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(CultureOf(chosen))),
                new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax });
            if (context.User.Identity?.IsAuthenticated == true && await userManager.GetUserAsync(context.User) is { } user)
            {
                user.Language = chosen;
                await userManager.UpdateAsync(user);
                await signInManager.RefreshSignInAsync(user);
            }
            return Results.LocalRedirect(LocalUrl.OrDefault(returnUrl));
        });
        return endpoints;
    }
}
