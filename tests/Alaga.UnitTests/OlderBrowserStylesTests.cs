namespace Alaga.UnitTests;

/// <summary>
/// The style files on a classroom tablet whose browser was never updated. How its screens look there is in
/// <c>OlderTabletScreenTests</c>; this holds for every style file.
/// </summary>
public class OlderBrowserStylesTests
{
    [Fact]
    public void AHeightInDvh_StandsAfterTheSameInVh()
    {
        // A browser from before Chrome 108 (2022) doesn't know dvh and passes over the line, so the line before it counts there.
        var (heights, alone) = (0, new List<string>());
        foreach (var file in StyleFiles())
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("dvh", StringComparison.Ordinal))
                {
                    heights++;
                    if (i == 0 || lines[i - 1] != lines[i].Replace("dvh", "vh", StringComparison.Ordinal))
                    {
                        alone.Add($"{Path.GetFileName(file)}, line {i + 1}: {lines[i].Trim()}");
                    }
                }
            }
        }

        Assert.NotEqual(0, heights);
        Assert.True(alone.Count == 0, "Put the same line with vh before:\n" + string.Join("\n", alone));
    }

    private static IEnumerable<string> StyleFiles() =>
        Directory.EnumerateFiles(FindSourceFolder(), "*.css", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string FindSourceFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Alaga.Server.slnf")))
            {
                return Path.Combine(folder.FullName, "src");
            }
        }
        throw new InvalidOperationException("The repository wasn't found above the test's folder.");
    }
}
