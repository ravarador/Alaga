using System.Text.RegularExpressions;
using Alaga.Web.Components;

namespace Alaga.UnitTests;

/// <summary>
/// Two quick actions on one page. The browser hears a moment later that a page is busy, so a second choice
/// or click can arrive while the first is still being worked on.
/// </summary>
public class QuickActionsTests
{
    // The methods that set a busy flag without a look at it first, and why they must run every time.
    private static readonly HashSet<string> RunEveryTime =
    [
        // They only load, and show the newest load.
        "Inspection.razor LoadAsync",
        "Timesheets.razor ShowAsync",
        // A file was chosen, and the page already shows its name: the last one chosen counts.
        "Documents.razor ChooseAsync",
        "ImportChildren.razor ChooseAsync",
        "Menus.razor UploadAsync",
        "Child.razor ChangeAsync",
        // The waitlist's lists come here too, and the page already shows what was chosen. Its buttons look first.
        "Enrollment.razor RunAsync",
        // Registering the tablet loads the lock screen while it is still busy.
        "AppShell.razor LoadLockScreenAsync",
    ];

    [Fact]
    public async Task ASlowFirstLoad_DoesNotReplaceTheSecond()
    {
        var loads = new NewestLoad();
        var shown = "";
        var (november, december) = (new TaskCompletionSource<string>(), new TaskCompletionSource<string>());
        async Task ShowAsync(Task<string> month)
        {
            var isNewest = loads.Start();
            var loaded = await month;
            if (isNewest())
            {
                shown = loaded;
            }
        }

        var first = ShowAsync(november.Task);
        var second = ShowAsync(december.Task);
        december.SetResult("December");
        await second;
        november.SetResult("November");
        await first;

        Assert.Equal("December", shown);
    }

    [Fact]
    public void ALoad_IsTheNewest_UntilAnotherStarts()
    {
        var loads = new NewestLoad();
        var first = loads.Start();
        Assert.True(first());

        var second = loads.Start();
        Assert.False(first());
        Assert.True(second());
    }

    [Fact]
    public void EveryButtonThatSaves_IgnoresASecondClick()
    {
        string[] folders = [Path.Combine(SourceFolder(), "Alaga.Web", "Components"), Path.Combine(SourceFolder(), "Alaga.Shared", "Classroom")];
        var method = new Regex(@"\n    (?:private|protected|public|internal)[^\n;=]*?\b(?<name>\w+)\([^\n]*\n    \{\n(?<body>.*?)\n    \}\n", RegexOptions.Singleline);
        var busy = new Regex(@"\b(?<flag>busy|sending|savingPhoto|savingObservation) = true;");
        var (guarded, unguarded) = (0, new List<string>());
        foreach (var file in folders.SelectMany(f => Directory.EnumerateFiles(f, "*.razor", SearchOption.AllDirectories)).Order(StringComparer.Ordinal))
        {
            foreach (Match found in method.Matches(File.ReadAllText(file).ReplaceLineEndings("\n")))
            {
                var body = found.Groups["body"].Value;
                if (busy.Match(body) is not { Success: true } set)
                {
                    continue;
                }
                if (Regex.IsMatch(body[..set.Index], $@"\bif \({set.Groups["flag"].Value}\b"))
                {
                    guarded++;
                }
                else
                {
                    unguarded.Add($"{Path.GetFileName(file)} {found.Groups["name"].Value}");
                }
            }
        }

        // Too few means the pattern no longer finds the methods, rather than that all is well.
        Assert.InRange(guarded, 40, 200);
        var wrong = unguarded.Where(m => !RunEveryTime.Contains(m)).ToList();
        Assert.True(wrong.Count == 0, "A second click would do it twice. Start with \"if (busy) { return; }\" in:\n" + string.Join("\n", wrong));
        Assert.Empty(RunEveryTime.Except(unguarded));
    }

    private static string SourceFolder()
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
