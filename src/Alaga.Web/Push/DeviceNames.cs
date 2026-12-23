using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Push;

/// <summary>What a parent knows a phone or browser by, in the list of those that get notifications.</summary>
public static class DeviceNames
{
    private const string On = " on ";

    private static readonly (string Mark, string Name)[] Browsers =
    [
        // Most say "Chrome" and "Safari" as well, so those come last.
        ("Edg", "Edge"), ("OPR/", "Opera"), ("SamsungBrowser/", "Samsung Internet"), ("Firefox/", "Firefox"), ("Chrome/", "Chrome"), ("Safari/", "Safari"),
    ];

    private static readonly (string Mark, string Name)[] Systems =
    [
        ("Windows", "Windows"), ("Android", "Android"), ("CrOS", "ChromeOS"), ("Mac OS X", "Mac"), ("Linux", "Linux"),
    ];

    /// <summary>"iPhone", or "Chrome on Windows", from what the browser says it is.</summary>
    /// <param name="touch">The screen takes several fingers: an iPad says that it is a Mac, and no Mac does.</param>
    public static string From(string? userAgent, bool touch)
    {
        var text = userAgent ?? "";
        if (text.Contains("iPhone", StringComparison.Ordinal))
        {
            return "iPhone";
        }
        if (text.Contains("iPad", StringComparison.Ordinal) || (touch && text.Contains("Macintosh", StringComparison.Ordinal)))
        {
            return "iPad";
        }
        var browser = Browsers.FirstOrDefault(b => text.Contains(b.Mark, StringComparison.Ordinal)).Name;
        var system = Systems.FirstOrDefault(s => text.Contains(s.Mark, StringComparison.Ordinal)).Name;
        return (browser, system) switch
        {
            (null, null) => "Browser",
            (null, _) => system,
            (_, null) => browser,
            _ => browser + On + system,
        };
    }

    /// <summary>A stored name in the language shown now: "Chrome sur Windows".</summary>
    public static string InWords(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Split(On, 2) is [var browser, var system]
            ? Words.Of("[browser and system] {0} on {1}", browser, system)
            : name == "Browser" ? Words.Of("Browser") : name;
    }
}
