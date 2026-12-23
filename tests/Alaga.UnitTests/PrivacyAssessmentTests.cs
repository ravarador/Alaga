using Alaga.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>
/// The privacy impact assessment (docs/privacy/privacy-impact-assessment.md, audit H8) says what
/// Alaga stores about people, and a lawyer relies on it. Its section 9 asks for a row for each new
/// table that holds personal information, in the same pull request. This fails until a new table is
/// either named there or listed here as holding none.
/// </summary>
public class PrivacyAssessmentTests
{
    /// <summary>Tables with nothing about a person: what an organisation is made of, the rules, and the site's own running.</summary>
    private static readonly string[] NothingPersonal =
    [
        "Organisations", "Centres", "Rooms", "RulePacks", "RatioRules", "ParentFeeRules", "MenuItems",
        "PlatformStarts", "UptimeBeats", "DemoClock", "WebPushKeys",
    ];

    [Fact]
    public void EveryTable_IsInTheAssessment_OrHoldsNothingPersonal()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "privacy", "privacy-impact-assessment.md"));

        var missing = Tables()
            .Where(t => !NothingPersonal.Contains(t) && !text.Contains($"`{t}`", StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0,
            "Add a row to section 2 of docs/privacy/privacy-impact-assessment.md for: " + string.Join(", ", missing));
    }

    [Fact]
    public void TheListOfTablesWithNothingPersonal_NamesOnlyTablesThatExist()
    {
        Assert.Empty(NothingPersonal.Except(Tables()));
    }

    /// <summary>Alaga's own tables. Identity's (AspNetUsers and the like) have one row in the assessment, by that name.</summary>
    private static List<string> Tables()
    {
        var services = new ServiceCollection().AddAlagaIdentitySchema().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(services)
            .UseSqlServer("Server=localhost;Database=unused")
            .Options;
        using var db = new AlagaDbContext(options);
        return [.. db.Model.GetEntityTypes()
            .Select(e => e.GetTableName())
            .OfType<string>()
            .Where(t => !t.StartsWith("AspNet", StringComparison.Ordinal))
            .Distinct()
            .Order(StringComparer.Ordinal)];
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Alaga.Server.slnf")))
            {
                return folder.FullName;
            }
        }
        throw new InvalidOperationException("The repository wasn't found above the test's folder.");
    }
}
