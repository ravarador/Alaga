using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>A child leaving, in words, on the tablet and in the office (Alberta plan, task 18).</summary>
public static class LeavingWords
{
    /// <summary>What a parent allowed: "Leaves for school at about 8:20 AM", or "May leave on their own from 5:30 PM".</summary>
    public static string Allowed(LeavingFor leavesFor, TimeOnly at) => leavesFor == LeavingFor.School
        ? Words.Of("Leaves for school at about {0}", Dates.Format(at, "h:mm tt"))
        : Words.Of("May leave on their own from {0}", Dates.Format(at, "h:mm tt"));

    /// <summary>Where a child who was checked out went: "Left for school at 8:21 AM", or "Gone home at 4:45 PM" with someone from the pickup list.</summary>
    public static string LeftAt(LeavingFor? leftFor, string at) => leftFor switch
    {
        LeavingFor.School => Words.Of("Left for school at {0}", at),
        LeavingFor.Home => Words.Of("Left on their own at {0}", at),
        _ => Words.Of("Gone home at {0}", at),
    };
}
