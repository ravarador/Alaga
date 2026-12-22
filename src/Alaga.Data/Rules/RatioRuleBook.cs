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

    /// <summary>
    /// Every age group's rule in the pack in force on <paramref name="onDate"/>, in age-group order,
    /// or none if no pack covers that day. These are the age groups a province's rooms can have.
    /// </summary>
    public async Task<IReadOnlyList<RatioRule>> AllAsync(string province, DateOnly onDate, CancellationToken cancellationToken = default)
    {
        var pack = await db.RulePacks
            .AsNoTracking()
            .Include(p => p.RatioRules)
            .Where(p => p.Province == province && p.EffectiveFrom <= onDate && (p.EffectiveTo == null || p.EffectiveTo >= onDate))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);
        return pack is null ? [] : [.. pack.RatioRules.OrderBy(r => r.AgeGroup)];
    }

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
