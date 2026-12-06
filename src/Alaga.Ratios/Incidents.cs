using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>
/// An incident report as the tablet sends it and the screens show it (Milestone 1.6, task 1): an
/// incident affecting a child's health, safety or well-being, which the centre's daily written
/// record must summarize (O. Reg. 137/15, s. 37). The device makes <paramref name="Id"/> and keeps
/// it while it retries, so sending twice is safe.
/// </summary>
/// <param name="OccurredAtUtc">When it happened.</param>
/// <param name="Location">Where it happened, for example "Playground, by the slide".</param>
/// <param name="Injury">Any injury, or null when there was none.</param>
/// <param name="FirstAid">The first aid given, or null when there was no injury.</param>
/// <param name="WhoWasTold">Who at the centre was told, for example the director, if anyone yet.</param>
/// <param name="RecordedBy">Who logged it, as the screens show it.</param>
public sealed record IncidentRecord(
    Guid Id, Guid ChildId, DateTimeOffset OccurredAtUtc, string Location, string WhatHappened,
    string? Injury = null, string? FirstAid = null, string? WhoWasTold = null, string? RecordedBy = null);

/// <summary>
/// The shape of an incident report, checked the same way on the tablet and on the server. The
/// lengths are this app's, not a regulation's.
/// </summary>
public static class IncidentRules
{
    public const int MaxLocationLength = 200;

    public const int MaxTextLength = 2000;

    public const int MaxWhoWasToldLength = 200;

    /// <summary>The report with its text trimmed, and an optional part left empty taken out.</summary>
    public static IncidentRecord Tidy(IncidentRecord incident)
    {
        ArgumentNullException.ThrowIfNull(incident);
        return incident with
        {
            OccurredAtUtc = incident.OccurredAtUtc.ToUniversalTime(),
            Location = incident.Location?.Trim() ?? "",
            WhatHappened = incident.WhatHappened?.Trim() ?? "",
            Injury = Optional(incident.Injury),
            FirstAid = Optional(incident.FirstAid),
            WhoWasTold = Optional(incident.WhoWasTold),
        };
    }

    /// <summary>What is wrong with a report, in words for the educator, or null when it can be stored. Check it tidied.</summary>
    public static string? Check(IncidentRecord incident)
    {
        ArgumentNullException.ThrowIfNull(incident);
        if (incident.Id == Guid.Empty)
        {
            return Words.Of("The incident report has no id.");
        }
        if (string.IsNullOrWhiteSpace(incident.Location))
        {
            return Words.Of("Say where it happened.");
        }
        if (incident.Location.Length > MaxLocationLength)
        {
            return Words.Of("Where it happened is longer than {0} characters.", MaxLocationLength);
        }
        if (string.IsNullOrWhiteSpace(incident.WhatHappened))
        {
            return Words.Of("Say what happened.");
        }
        if (incident.WhatHappened.Length > MaxTextLength
            || incident.Injury is { Length: > MaxTextLength }
            || incident.FirstAid is { Length: > MaxTextLength })
        {
            return Words.Of("Each part of the report must be {0} characters or fewer.", MaxTextLength);
        }
        if (incident.WhoWasTold is { Length: > MaxWhoWasToldLength })
        {
            return Words.Of("Who was told is longer than {0} characters.", MaxWhoWasToldLength);
        }
        if (!string.IsNullOrWhiteSpace(incident.Injury) && string.IsNullOrWhiteSpace(incident.FirstAid))
        {
            return Words.Of("Say what first aid was given for the injury, or write that none was needed.");
        }
        return null;
    }

    private static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
