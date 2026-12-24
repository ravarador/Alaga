using System.Text.RegularExpressions;

namespace Alaga.UnitTests;

/// <summary>
/// What Safari needs from <c>app.css</c>, which most parents' phones and any iPad in a classroom use. The browser tests run in
/// Chromium, where neither fault shows; both were found by measuring every page in Safari's engine (WebKitGTK 2.52).
/// </summary>
public class SafariStylesTests
{
    private static readonly string Styles = File.ReadAllText(Path.Combine(FindSourceFolder(), "Alaga.Shared", "wwwroot", "app.css"));

    [Fact]
    public void AFieldThatSharesRowsWithOthers_HasSomethingInItsLastRow()
    {
        // Safari leaves out the space under a subgrid when its last row is empty: the next label then touches the field above it.
        var field = Assert.Single(Rules(), r => r.Body.Contains("grid-template-rows: subgrid", StringComparison.Ordinal));
        var rows = Regex.Match(field.Body, @"grid-row: span (\d+);").Groups[1].Value;

        var last = Assert.Single(Rules(), r => r.Selector == $"{field.Selector}::after");
        Assert.Contains("content: \"\";", last.Body);
        Assert.Contains($"grid-row: {rows};", last.Body);
    }

    [Fact]
    public void AListToChooseFrom_HidesWhatDoesntFitInIt()
    {
        // In Safari a long choice otherwise runs on past the list, and the page can be moved sideways.
        var list = Assert.Single(Rules(), r => r.Selector == ":where(select)");

        Assert.Contains("overflow: hidden;", list.Body);
        Assert.Contains("text-overflow: ellipsis;", list.Body);
    }

    /// <summary>The innermost blocks: a selector and what it sets, without the comments.</summary>
    private static IEnumerable<(string Selector, string Body)> Rules() =>
        Regex.Matches(Regex.Replace(Styles, @"/\*.*?\*/", "", RegexOptions.Singleline), @"([^{};]+)\{([^{}]*)\}")
            .Select(m => (m.Groups[1].Value.Trim(), m.Groups[2].Value));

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
