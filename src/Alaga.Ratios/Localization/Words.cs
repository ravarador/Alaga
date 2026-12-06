using System.Globalization;
using System.Resources;

namespace Alaga.Ratios.Localization;

/// <summary>
/// Marks the app's words for <c>IStringLocalizer&lt;Strings&gt;</c> (Milestone 4.4): its resources are
/// Resources/Localization/Strings.fr.resx in this project, keyed by the English text.
/// </summary>
public sealed class Strings;

/// <summary>
/// The app's words from C# code, where pages use <c>L</c> (an <c>IStringLocalizer&lt;Strings&gt;</c>):
/// both read Alaga.Ratios's Resources/Localization/Strings.fr.resx, keyed by the English text. A word with no
/// French entry stays in English; a unit test checks every key used in the code has one.
/// </summary>
public static class Words
{
    /// <summary>The resources' name, as <c>ResourceManagerStringLocalizerFactory</c> finds them for <see cref="Strings"/>.</summary>
    public const string BaseName = "Alaga.Ratios.Resources.Localization.Strings";

    private static readonly ResourceManager Resources = new(BaseName, typeof(Words).Assembly);

    /// <summary>
    /// The English text in the language shown now. Two keys that differ only in capitals are one
    /// key to .NET's resources (the second is dropped when they are compiled), so a word needed in
    /// both forms, or one that means two things, is given its context in brackets: "[amount
    /// eaten] none". The context is the key's start; in English it is left out.
    /// </summary>
    public static string Of(string english) =>
        Resources.GetString(english, CultureInfo.CurrentUICulture) is { Length: > 0 } words ? words : WithoutContext(english);

    /// <summary>"[amount eaten] none" without its context: "none".</summary>
    public static string WithoutContext(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.StartsWith('[') && key.IndexOf("] ", StringComparison.Ordinal) is var end and > 0 ? key[(end + 2)..] : key;
    }

    /// <summary>The English text in the language shown now, with its {0} placeholders filled in.</summary>
    public static string Of(string english, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, Of(english), values);
}
