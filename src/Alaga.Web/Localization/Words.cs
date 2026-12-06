using System.Globalization;
using System.Resources;
using Microsoft.AspNetCore.Identity;

namespace Alaga.Web.Localization;

/// <summary>
/// The app's words from C# code, where pages use <c>L</c> (an <c>IStringLocalizer&lt;Strings&gt;</c>):
/// both read Resources/Localization/Strings.fr.resx, keyed by the English text. A word with no
/// French entry stays in English; a unit test checks every key used in the code has one.
/// </summary>
public static class Words
{
    /// <summary>The resources' name, as <c>ResourceManagerStringLocalizerFactory</c> finds them for <see cref="Strings"/>.</summary>
    public const string BaseName = "Alaga.Web.Resources.Localization.Strings";

    private static readonly ResourceManager Resources = new(BaseName, typeof(Words).Assembly);

    /// <summary>The English text in the language shown now.</summary>
    public static string Of(string english) =>
        Resources.GetString(english, CultureInfo.CurrentUICulture) is { Length: > 0 } words ? words : english;

    /// <summary>The English text in the language shown now, with its {0} placeholders filled in.</summary>
    public static string Of(string english, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, Of(english), values);
}

/// <summary>
/// The messages of form checks (DataAnnotations), which take a resource type and a property name:
/// <c>[Required(ErrorMessageResourceType = typeof(CheckWords), ErrorMessageResourceName = nameof(CheckWords.EnterEmail))]</c>.
/// </summary>
public static class CheckWords
{
    public static string EnterEmail => Words.Of("Enter your email.");

    public static string EnterEmailAddress => Words.Of("Enter an email address, like name@example.com.");

    public static string EnterPassword => Words.Of("Enter your password.");

    public static string EnterNewPassword => Words.Of("Enter a new password.");

    public static string ChoosePassword => Words.Of("Choose a password.");

    public static string PasswordsDontMatch => Words.Of("The two passwords don't match.");
}

/// <summary>
/// ASP.NET Core Identity's messages for the password rules, in the language shown now. Its own
/// English text is the key, so English stays exactly as Identity writes it.
/// </summary>
public sealed class LocalizedIdentityErrors : IdentityErrorDescriber
{
    public override IdentityError PasswordTooShort(int length) => Translated(base.PasswordTooShort(length));

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Translated(base.PasswordRequiresUniqueChars(uniqueChars));

    public override IdentityError PasswordRequiresNonAlphanumeric() => Translated(base.PasswordRequiresNonAlphanumeric());

    public override IdentityError PasswordRequiresDigit() => Translated(base.PasswordRequiresDigit());

    public override IdentityError PasswordRequiresLower() => Translated(base.PasswordRequiresLower());

    public override IdentityError PasswordRequiresUpper() => Translated(base.PasswordRequiresUpper());

    public override IdentityError PasswordMismatch() => Translated(base.PasswordMismatch());

    private static IdentityError Translated(IdentityError error)
    {
        // Identity's English text is the key; a number in it (a length) is kept as written.
        var english = error.Description;
        return new IdentityError { Code = error.Code, Description = Words.Of(english) };
    }
}
