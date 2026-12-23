using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>
/// What a centre's tablet shows parents at the door (gaps in the plan, task 3): the code that proves a
/// parent stands in front of it (<see cref="Alaga.Ratios.DoorCodes"/>), to scan or to type.
/// </summary>
/// <param name="Code">As people read it: "K7QM-4TZD".</param>
/// <param name="Address">Where it is typed in, for a phone that doesn't scan: "alaga.example/door".</param>
/// <param name="Drawing">The code to scan, as the path of a drawing <paramref name="Size"/> units wide and high, white edge included.</param>
public sealed record DoorCode(string Code, string Address, string Drawing, int Size)
{
    /// <summary>How often a tablet asks for the code again.</summary>
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(15);

    /// <summary>How long a tablet that gets no new one goes on showing the last: well within the time a code can be opened.</summary>
    public static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(90);
}

/// <summary>What a parent did themselves at the door, in the words of the tablets' and the office's lists.</summary>
public static class DoorWords
{
    /// <summary>
    /// Where a child is, and who said so: "Here since 8:05 AM, checked in by Petra Novak". Without a
    /// parent, staff did, and <paramref name="status"/> stays as it is.
    /// </summary>
    public static string By(string status, bool came, string? parent) => parent is null
        ? status
        : came ? Words.Of("{0}, checked in by {1}", status, parent) : Words.Of("{0}, checked out by {1}", status, parent);
}
