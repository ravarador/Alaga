using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data.Rules;

/// <summary>Finds the ratio rule that applies to an age group in a province on a given day.</summary>
public class RatioRuleBook(AlagaDbContext db)
{
    /// <summary>The rule in force on <paramref name="onDate"/>, or null if no pack covers that day.</summary>
    public Task<RatioRule?> FindAsync(
        string province, AgeGroup ageGroup, DateOnly onDate, CancellationToken cancellationToken = default) =>
        db.RatioRules
            .AsNoTracking()
            .Include(r => r.RulePack)
            .Where(r => r.AgeGroup == ageGroup
                && r.RulePack.Province == province
                && r.RulePack.EffectiveFrom <= onDate
                && (r.RulePack.EffectiveTo == null || r.RulePack.EffectiveTo >= onDate))
            .OrderByDescending(r => r.RulePack.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>The rule that applies to <paramref name="room"/> on <paramref name="onDate"/>, using its centre's province.</summary>
    public async Task<RatioRule?> ForRoomAsync(Room room, DateOnly onDate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        var province = await db.Centres
            .Where(c => c.Id == room.CentreId)
            .Select(c => c.Province)
            .SingleAsync(cancellationToken);
        return await FindAsync(province, room.AgeGroup, onDate, cancellationToken);
    }
}
