using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.4, task 1: the app's words in French. Every English text the code asks for has a
/// French entry, the compiled resources are found the way the pages find them, and the language
/// choice is read and kept as intended.
/// </summary>
public class LocalizationTests
{
    private static readonly string WebFolder = FindWebFolder();

    private static readonly Dictionary<string, string> French = XDocument
        .Load(Path.Combine(WebFolder, "Resources", "Localization", "Strings.fr.resx"))
        .Root!.Elements("data")
        .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);

    // L["..."] in pages and Words.Of("...") in code, with C#'s \" and \\ escapes.
    private static readonly Regex KeyPattern = new(@"(?:\bL\[|Words\.Of\()\s*""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled);

    [Fact]
    public void Every_text_the_code_translates_has_a_French_entry()
    {
        var used = UsedKeys();
        Assert.NotEmpty(used);
        var missing = used.Where(k => !French.ContainsKey(k.Key)).Select(k => $"{k.Key} ({k.File})").ToList();
        Assert.True(missing.Count == 0, "No French for:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Texts_chosen_at_run_time_have_French_entries()
    {
        // Keys the scan above can't see, because the page passes a value rather than the text.
        var keys = AppAreas.All.Select(a => a.Label)
            .Concat(AppAreas.All.Select(a => a.ParentLabel).OfType<string>())
            .Concat([
                PasswordResetLinks.LifespanText,
                PasswordResetLinks.ExpiredMessage,
                InvitationLinks.ExpiredMessage,
                SignInRules.LockedOutMessage,
            ]);
        var missing = keys.Where(k => !French.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, "No French for:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void French_keeps_each_placeholder_of_the_English()
    {
        var placeholder = new Regex(@"\{\d+\}");
        foreach (var (english, french) in French)
        {
            Assert.False(string.IsNullOrWhiteSpace(french), $"Empty French for: {english}");
            Assert.Equal(
                placeholder.Matches(english).Select(m => m.Value).Order(),
                placeholder.Matches(french).Select(m => m.Value).Order());
        }
    }

    [Fact]
    public void Words_are_French_only_while_French_is_chosen()
    {
        Assert.Equal("Se connecter", Languages.In(Languages.French, () => Words.Of("Sign in")));
        Assert.Equal("Sign in", Languages.In(Languages.English, () => Words.Of("Sign in")));
        Assert.Equal("Bienvenue sur Alaga", Languages.In(Languages.French, () => Words.Of("Welcome to {0}", "Alaga")));
        // A text with no French entry stays in English rather than failing.
        Assert.Equal("Not translated yet", Languages.In(Languages.French, () => Words.Of("Not translated yet")));
    }

    [Fact]
    public void Pages_find_the_same_resources_through_the_string_localizer()
    {
        // As AddLocalization(o => o.ResourcesPath = "Resources") sets it up in Program.cs.
        var factory = new ResourceManagerStringLocalizerFactory(
            Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }), NullLoggerFactory.Instance);
        var localizer = new StringLocalizer<Strings>(factory);

        var french = Languages.In(Languages.French, () => localizer["Sign out"]);
        Assert.Equal("Se déconnecter", french.Value);
        Assert.False(french.ResourceNotFound);
        Assert.Equal("Clés d'accès", Languages.In("fr", () => localizer["Passkeys"].Value));
        Assert.Equal("Sign out", Languages.In(Languages.English, () => localizer["Sign out"].Value));
    }

    [Fact]
    public void Form_check_messages_follow_the_language()
    {
        Assert.Equal("Entrez votre courriel.", Languages.In("fr", () => CheckWords.EnterEmail));
        Assert.Equal("Enter your email.", Languages.In("en", () => CheckWords.EnterEmail));
        foreach (var property in typeof(CheckWords).GetProperties())
        {
            var english = Languages.In("en", () => (string)property.GetValue(null)!);
            Assert.True(French.ContainsKey(english), $"No French for the {property.Name} check: {english}");
        }
    }

    [Fact]
    public void Password_rule_messages_are_Identitys_own_in_English_and_translated_in_French()
    {
        var plain = new IdentityErrorDescriber();
        var localized = new LocalizedIdentityErrors();
        var pairs = new (Func<IdentityErrorDescriber, IdentityError> Error, string Name)[]
        {
            (d => d.PasswordTooShort(6), "too short"),
            (d => d.PasswordRequiresUniqueChars(1), "unique"),
            (d => d.PasswordRequiresNonAlphanumeric(), "non alphanumeric"),
            (d => d.PasswordRequiresDigit(), "digit"),
            (d => d.PasswordRequiresLower(), "lower"),
            (d => d.PasswordRequiresUpper(), "upper"),
            (d => d.PasswordMismatch(), "mismatch"),
        };
        foreach (var (error, name) in pairs)
        {
            var english = Languages.In("en", () => error(plain));
            Assert.Equal(english.Description, Languages.In("en", () => error(localized)).Description);
            var french = Languages.In("fr", () => error(localized));
            Assert.Equal(english.Code, french.Code);
            Assert.NotEqual(english.Description, french.Description);
            Assert.True(French.ContainsKey(english.Description), $"No French for Identity's {name} message");
        }
    }

    [Theory]
    [InlineData("fr", "fr")]
    [InlineData("FR", "fr")]
    [InlineData(" fr ", "fr")]
    [InlineData("fr-CA", "fr")]
    [InlineData("fr-FR", "fr")]
    [InlineData("fresh", "en")]
    [InlineData("en-CA", "en")]
    [InlineData("en", "en")]
    [InlineData(null, "en")]
    [InlineData("", "en")]
    [InlineData("es", "en")]
    public void Only_French_or_English_is_kept(string? asked, string kept) => Assert.Equal(kept, Languages.Normalize(asked));

    [Fact]
    public void The_switch_offers_the_other_language_in_its_own_words()
    {
        Assert.Equal((Languages.French, "Français"), Languages.In("en", () => Languages.Other));
        Assert.Equal((Languages.English, "English"), Languages.In("fr", () => Languages.Other));
        Assert.Equal("fr", Languages.In("fr", () => Languages.Current));
        Assert.Equal("fr-CA", Languages.CultureOf("fr").Name);
    }

    [Fact]
    public void Short_dates_follow_the_language()
    {
        var date = new DateTimeOffset(2026, 12, 6, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal("Dec 6, 2026", Languages.In("en", () => Languages.ShortDate(date)));
        Assert.Equal("6 déc. 2026", Languages.In("fr", () => Languages.ShortDate(date)));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(null, "fr", "fr-CA")]
    [InlineData(null, "en", "en")]
    [InlineData("fr", null, "fr-CA")]
    [InlineData("en", "fr", "en")]
    [InlineData("fr", "en", "fr-CA")]
    public async Task The_account_choice_comes_before_the_device_choice(string? account, string? device, string? expected)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        if (account is not null)
        {
            context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(AlagaClaims.Language, account)], "test"));
        }
        if (device is not null)
        {
            // The cookie exactly as the language endpoint writes it.
            var value = Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.MakeCookieValue(
                new Microsoft.AspNetCore.Localization.RequestCulture(Languages.CultureOf(device)));
            context.Request.Headers.Cookie = $"{Languages.CookieName}={Uri.EscapeDataString(value)}";
        }

        var provider = Assert.Single(Languages.Options().RequestCultureProviders);
        var result = await provider.DetermineProviderCultureResult(context);

        Assert.Equal(expected, result?.UICultures.Single().Value);
    }

    [Fact]
    public void The_language_claim_is_read_only_for_a_signed_in_person()
    {
        var claim = new System.Security.Claims.Claim(AlagaClaims.Language, "fr");
        var signedIn = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([claim], "test"));
        var anonymous = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([claim]));
        Assert.Equal("fr", AlagaClaims.LanguageOf(signedIn));
        Assert.Null(AlagaClaims.LanguageOf(anonymous));
    }

    private static List<(string Key, string File)> UsedKeys()
    {
        var keys = new List<(string, string)>();
        foreach (var file in Directory.EnumerateFiles(WebFolder, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                 && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            foreach (var line in File.ReadLines(file))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }
                foreach (Match match in KeyPattern.Matches(line))
                {
                    keys.Add((match.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal),
                        Path.GetRelativePath(WebFolder, file)));
                }
            }
        }
        return keys;
    }

    private static string FindWebFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Alaga.slnx")))
            {
                return Path.Combine(dir.FullName, "src", "Alaga.Web");
            }
        }

        throw new DirectoryNotFoundException("Couldn't find the repository root (Alaga.slnx) above " + AppContext.BaseDirectory);
    }
}
