using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Classroom;

/// <summary>
/// What the ratio guard has to know about a centre on a day: its rooms, the staff who sign in to
/// them, and the rules in force. The classroom tablet and the office's attendance page both read it
/// here, so a room can't be within ratio on one and over it on the other.
/// </summary>
internal static class CentreDay
{
    /// <summary>The centre's rooms, by name.</summary>
    public static async Task<List<ClassroomRoom>> RoomsAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.CentreId == centreId)
            .OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.AgeGroup, r.LicensedCapacity, r.RestPeriodStartsAt, r.RestPeriodMinutes, r.SleepCheckMinutes })
            .ToListAsync(cancellationToken);
        return rooms.Select(r => new ClassroomRoom(
            r.Id, r.Name, r.AgeGroup, r.LicensedCapacity,
            r is { RestPeriodStartsAt: { } starts, RestPeriodMinutes: { } minutes } ? new RestPeriod(starts, minutes) : null,
            r.SleepCheckMinutes)).ToList();
    }

    /// <summary>The staff who can sign in to a room on the day, by name, and what each counts for.</summary>
    public static async Task<List<ClassroomStaff>> StaffAsync(AlagaDbContext db, Centre centre, DateOnly today, CancellationToken cancellationToken)
    {
        // Other staff, such as a cook, don't sign in to a room (a known gap for R6).
        var staff = await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == centre.Id && s.Kind != StaffKind.Other && (s.EndDate == null || s.EndDate >= today))
            .OrderBy(s => s.FullName)
            .Select(s => new { s.Id, s.FullName, s.Kind, s.Qualification, s.StartDate, s.TurnsEighteenOn })
            .ToListAsync(cancellationToken);
        // Alberta: who may be alone with the children yet. The screens get the answer, not the reason.
        var credentials = centre.Province == Provinces.Alberta
            ? await Staff.StaffCredentialService.AllAsync(db, staff.Select(s => s.Id).ToList(), cancellationToken)
            : [];
        bool MayBeAlone(Guid id, Staff.StaffFacts facts) =>
            facts.Province != Provinces.Alberta || Staff.AlbertaStaffRules.MayBeAlone(facts, credentials.GetValueOrDefault(id) ?? [], today);
        return staff.Select(s => new ClassroomStaff(
            s.Id, s.FullName, ServerClassroomStore.AdultKindOf(s.Kind), StaffQualifications.IsQualified(s.Qualification),
            IsAdult: s.TurnsEighteenOn is null || s.TurnsEighteenOn <= today,
            MayBeAlone: MayBeAlone(s.Id, new(centre.Province, s.Kind, s.Qualification, s.StartDate, TurnsEighteenOn: s.TurnsEighteenOn)))).ToList();
    }

    /// <summary>The province's rules in force on the day.</summary>
    public static async Task<GuardRules> RulesAsync(AlagaDbContext db, string province, DateOnly today, CancellationToken cancellationToken)
    {
        var pack = await db.RulePacks.AsNoTracking()
            .Include(p => p.RatioRules)
            .Where(p => p.Province == province && p.EffectiveFrom <= today && (p.EffectiveTo == null || p.EffectiveTo >= today))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"No rule pack covers {province} on {today:yyyy-MM-dd}.");
        return GuardRuleBook.ToGuardRules(pack, pack.RatioRules);
    }

    /// <summary>The name a child goes by at the centre, with their last name.</summary>
    public static string ChildName(string firstName, string? preferredName, string lastName) =>
        $"{(string.IsNullOrWhiteSpace(preferredName) ? firstName : preferredName)} {lastName}";
}
