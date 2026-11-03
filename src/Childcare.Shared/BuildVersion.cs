using System.Reflection;

namespace Childcare.Shared;

/// <summary>Turns an informational version such as "0.1.0+3f2a9c1e..." into "0.1.0 (3f2a9c1)".</summary>
public static class BuildVersion
{
    private const int ShortCommitLength = 7;

    /// <summary>The running app's own build version (the web app on the web, the mobile app on mobile).</summary>
    public static string Current { get; } = Of(Assembly.GetEntryAssembly() ?? typeof(BuildVersion).Assembly);

    /// <summary>The formatted build version of an assembly.</summary>
    public static string Of(Assembly assembly) =>
        Format(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    public static string Format(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return "unknown";
        }

        var plus = informationalVersion.IndexOf('+');
        if (plus < 0)
        {
            return informationalVersion.Trim();
        }

        var version = informationalVersion[..plus].Trim();
        var commit = informationalVersion[(plus + 1)..].Trim();
        if (commit.Length == 0)
        {
            return version;
        }

        if (commit.Length > ShortCommitLength)
        {
            commit = commit[..ShortCommitLength];
        }

        return $"{version} ({commit})";
    }
}
