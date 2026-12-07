namespace Alaga.Data.Entities;

/// <summary>
/// One minute in which the website was running and could reach its database (Milestone 4.5,
/// task 2). The website writes one each minute; a minute without one counts as down on the status
/// page. Not tenant data. Kept for <see cref="Platform.UptimeRules.KeptFor"/>.
/// </summary>
public class UptimeBeat
{
    /// <summary>The minute, in UTC, with its seconds cut off.</summary>
    public DateTimeOffset MinuteUtc { get; set; }
}
