using Alaga.Data;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Children;

/// <summary>A family's answer about photos, as the child's page shows it.</summary>
public sealed record PhotoConsentRow(bool IsGiven, string GivenBy, DateTimeOffset RecordedAtUtc, string? RecordedBy);

/// <summary>
/// Reads photo consent (Milestone 1.4, task 1). The latest answer for a child stands; a child with
/// no answer has no consent, so "no photos" is the default.
/// </summary>
public static class PhotoConsents
{
    /// <summary>The children, among those given, whose family's latest answer gives consent.</summary>
    public static async Task<HashSet<Guid>> GivenAsync(AlagaDbContext db, IReadOnlyCollection<Guid> childIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var answers = await db.PhotoConsents.AsNoTracking()
            .Where(c => childIds.Contains(c.ChildId))
            .Select(c => new { c.ChildId, c.IsGiven, c.RecordedAtUtc, c.Id })
            .ToListAsync(cancellationToken);
        return answers
            .GroupBy(a => a.ChildId)
            .Where(g => g.OrderBy(a => a.RecordedAtUtc).ThenBy(a => a.Id).Last().IsGiven)
            .Select(g => g.Key)
            .ToHashSet();
    }

    /// <summary>How the answer reads on screen: "Given by Ana Santos" or "Declined by Ana Santos", or none yet.</summary>
    public static string Text(PhotoConsentRow? answer) => answer switch
    {
        null => Words.Of("Not asked yet: photos of this child aren't shared."),
        { IsGiven: true } => Words.Of("Given by {0}: photos may be shared with the families of the children in them.", answer.GivenBy),
        _ => Words.Of("Declined by {0}: photos of this child aren't shared.", answer.GivenBy),
    };
}
