using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Web.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Setup;

/// <summary>A change the signed-in person may not make, or one the data refuses, with a message for them.</summary>
public sealed class SetupRefusedException(string message) : Exception(message);

/// <param name="HasRooms">Whether the centre has a room yet: from then on its province stays.</param>
public sealed record CentreSetup(
    Guid Id, string Name, string Province,
    string TimeZoneId = OpeningHours.DefaultTimeZoneId, TimeOnly? OpensAt = null, TimeOnly? ClosesAt = null, bool IsOpen24Hours = false,
    bool HasRooms = false)
{
    /// <summary>The hours in words: "7:00 AM to 6:00 PM, Eastern time", "Open 24 hours", or "Not set".</summary>
    public string HoursText => SetupService.HoursText(OpensAt, ClosesAt, IsOpen24Hours, TimeZoneId, Province);
}

public sealed record OrganisationSetup(string Name, IReadOnlyList<CentreSetup> Centres);

/// <summary>A room as the Rooms page shows it, with its age group's rule from the centre's rule pack.</summary>
public sealed record RoomRow(
    Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity,
    RatioRule? Rule, IReadOnlyList<string> Warnings,
    TimeOnly? RestPeriodStartsAt = null, int? RestPeriodMinutes = null, int? SleepCheckMinutes = null)
{
    /// <summary>"Every 15 minutes", or null when the room has no timed sleep checks (Milestone 1.6, task 3).</summary>
    public string? SleepCheckText => SleepCheckMinutes is { } minutes ? Words.Of("Every {0} minutes", minutes) : null;

    /// <summary>"1:00 PM to 3:00 PM", or null when the room has no rest period.</summary>
    public string? RestPeriodText => RestPeriodStartsAt is { } start && RestPeriodMinutes is { } minutes
        ? Words.Of("{0} to {1}", Dates.Format(start, "h:mm tt"), Dates.Format(start.AddMinutes(minutes), "h:mm tt"))
        : null;
}

/// <param name="Rules">Its province's rules today, one for each age group, in order.</param>
public sealed record CentreRooms(
    Guid CentreId, string CentreName, bool CanManage, IReadOnlyList<RoomRow> Rooms, string Province, IReadOnlyList<RatioRule> Rules)
{
    /// <summary>The age groups its rooms can have: those of its province's rules today.</summary>
    public IReadOnlyList<AgeGroup> AgeGroups { get; } = [.. Rules.Select(r => r.AgeGroup)];

    /// <summary>The age group a new room's form starts on: toddler where the province has it, otherwise its first.</summary>
    public AgeGroup UsualAgeGroup => AgeGroups.Contains(AgeGroup.Toddler) ? AgeGroup.Toddler : AgeGroups.FirstOrDefault();
}

/// <summary>
/// Reads and changes the organisation, its centres and their rooms for the signed-in person.
/// Every change is checked against <see cref="SetupAccess"/> here, not only hidden on screen,
/// and goes through the tenant-scoped context, so it lands in the audit log under their name.
/// Each call opens its own context: interactive pages live for a whole circuit, longer than a
/// context should (see Microsoft's Blazor guidance on IDbContextFactory).
/// </summary>
public sealed class SetupService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, OfferedProvinces offered)
{
    public const int MaxNameLength = 200;

    /// <summary>A sanity limit on input, not a licensing rule: no room is licensed for this many.</summary>
    public const int MaxLicensedCapacity = 500;

    public async Task<OrganisationSetup> LoadOrganisationAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var organisation = await db.Organisations.AsNoTracking().SingleAsync(cancellationToken);
        var centres = await db.Centres.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CentreSetup(c.Id, c.Name, c.Province, c.TimeZoneId, c.OpensAt, c.ClosesAt, c.IsOpen24Hours, c.Rooms.Any()))
            .ToListAsync(cancellationToken);
        return new OrganisationSetup(organisation.Name, centres);
    }

    /// <summary>
    /// The provinces a centre can be added in, in the order of their names: those this site offers
    /// (<see cref="OfferedProvinces"/>) whose rules are in force today.
    /// </summary>
    public async Task<IReadOnlyList<string>> ProvincesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await ProvincesAsync(db, cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ProvincesAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        var packs = await db.RulePacks.AsNoTracking()
            .Select(p => new { p.Province, p.EffectiveFrom, p.EffectiveTo })
            .ToListAsync(cancellationToken);
        return
        [
            .. offered.Codes.Where(code => TodayAt(UsualTimeZoneId(code)) is var today
                && packs.Any(p => p.Province == code && p.EffectiveFrom <= today && (p.EffectiveTo is null || p.EffectiveTo >= today))),
        ];
    }

    /// <summary>The time zone most of a province uses: the first one offered to its centres.</summary>
    private static string UsualTimeZoneId(string province) => OpeningHours.TimeZonesIn(province)[0].Id;

    public async Task RenameOrganisationAsync(string name, CancellationToken cancellationToken = default)
    {
        RequireOwner();
        var cleaned = CleanName(name, Words.Of("the organisation"));
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var organisation = await db.Organisations.SingleAsync(cancellationToken);
        organisation.Name = cleaned;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Adds a centre in one of <see cref="ProvincesAsync"/>. The province sets the centre's rules:
    /// its age groups, ratios and time zones. Until its hours are set, it is on the province's usual
    /// time zone.
    /// </summary>
    public async Task<Guid> AddCentreAsync(string name, string? province, CancellationToken cancellationToken = default)
    {
        RequireOwner();
        var cleaned = CleanName(name, Words.Of("the centre"));
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chosen = await ChosenProvinceAsync(db, province, cancellationToken);
        var organisationId = db.TenantScope.OrganisationId
            ?? throw new SetupRefusedException(Words.Of("Your account isn't part of an organisation."));
        if (await db.Centres.AnyAsync(c => c.Name == cleaned, cancellationToken))
        {
            throw new SetupRefusedException(Words.Of("There's already a centre called \"{0}\".", cleaned));
        }

        var centre = new Centre
        {
            Id = Guid.NewGuid(),
            OrganisationId = organisationId,
            Name = cleaned,
            Province = chosen,
            TimeZoneId = UsualTimeZoneId(chosen),
            CreatedAtUtc = time.GetUtcNow(),
        };
        db.Centres.Add(centre);
        await db.SaveChangesAsync(cancellationToken);
        return centre.Id;
    }

    /// <summary>
    /// Corrects a centre's province, while it has no rooms: a room's age group comes from the
    /// province's rules, so from the first room on the province stays. A time zone the new province
    /// doesn't use becomes its usual one.
    /// </summary>
    public async Task SetCentreProvinceAsync(Guid centreId, string? province, CancellationToken cancellationToken = default)
    {
        RequireOwner();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chosen = await ChosenProvinceAsync(db, province, cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of("That centre wasn't found."));
        if (centre.Province == chosen)
        {
            return;
        }
        if (await db.Rooms.AnyAsync(r => r.CentreId == centreId, cancellationToken))
        {
            throw new SetupRefusedException(Words.Of("{0} has rooms, whose age groups follow its province's rules, so its province can't change.", centre.Name));
        }
        centre.Province = chosen;
        if (OpeningHours.CheckTimeZone(centre.TimeZoneId, chosen) is not null)
        {
            centre.TimeZoneId = UsualTimeZoneId(chosen);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The province someone chose, refused unless it is one of <see cref="ProvincesAsync"/>.</summary>
    private async Task<string> ChosenProvinceAsync(AlagaDbContext db, string? province, CancellationToken cancellationToken) =>
        (await ProvincesAsync(db, cancellationToken)).FirstOrDefault(p => p == province)
        ?? throw new SetupRefusedException(Words.Of("Choose the centre's province."));

    public async Task RenameCentreAsync(Guid centreId, string name, CancellationToken cancellationToken = default)
    {
        RequireOwner();
        var cleaned = CleanName(name, Words.Of("the centre"));
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of("That centre wasn't found."));
        if (await db.Centres.AnyAsync(c => c.Id != centreId && c.Name == cleaned, cancellationToken))
        {
            throw new SetupRefusedException(Words.Of("There's already a centre called \"{0}\".", cleaned));
        }
        centre.Name = cleaned;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Sets a centre's opening hours and time zone (Milestone 1.2, task 1). Refused when a room's
    /// rest period would fall outside the new hours, so the two never disagree.
    /// </summary>
    public async Task SetCentreHoursAsync(
        Guid centreId, string? timeZoneId, TimeOnly? opensAt, TimeOnly? closesAt, bool isOpen24Hours,
        CancellationToken cancellationToken = default)
    {
        RequireOwner();
        if (isOpen24Hours)
        {
            opensAt = null;
            closesAt = null;
        }
        if (OpeningHours.CheckTimes(opensAt, closesAt, isOpen24Hours) is { } badTimes)
        {
            throw new SetupRefusedException(badTimes);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.Include(c => c.Rooms).SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of("That centre wasn't found."));
        if (OpeningHours.CheckTimeZone(timeZoneId, centre.Province) is { } badZone)
        {
            throw new SetupRefusedException(badZone);
        }
        foreach (var room in centre.Rooms.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (OpeningHours.CheckRestPeriod(room.AgeGroup, room.RestPeriodStartsAt, room.RestPeriodMinutes, opensAt, closesAt, isOpen24Hours) is not null)
            {
                throw new SetupRefusedException(Words.Of("{0}'s rest period would fall outside these hours. Change it on the Rooms page first.", room.Name));
            }
        }
        centre.TimeZoneId = timeZoneId!;
        centre.OpensAt = opensAt;
        centre.ClosesAt = closesAt;
        centre.IsOpen24Hours = isOpen24Hours;
        await db.SaveChangesAsync(cancellationToken);
    }

    public static string HoursText(TimeOnly? opensAt, TimeOnly? closesAt, bool isOpen24Hours, string timeZoneId, string? province = null)
    {
        // "Eastern time", or in French "heure de l'Est", in the middle of a sentence.
        var shortZone = OpeningHours.ZoneName(timeZoneId, province);
        if (Dates.IsFrench && shortZone.Length > 0)
        {
            shortZone = char.ToLowerInvariant(shortZone[0]) + shortZone[1..];
        }
        return isOpen24Hours ? Words.Of("Open 24 hours, {0}", shortZone)
            : opensAt is { } opens && closesAt is { } closes ? Words.Of("{0} to {1}, {2}", Dates.Format(opens, "h:mm tt"), Dates.Format(closes, "h:mm tt"), shortZone)
            : Words.Of("Not set");
    }

    /// <summary>The centres this person may see rooms for, each with its rooms and their rules.</summary>
    public async Task<IReadOnlyList<CentreRooms>> LoadRoomsAsync(CancellationToken cancellationToken = default)
    {
        var user = currentUser.User;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking()
                .Include(c => c.Rooms)
                .OrderBy(c => c.Name)
                .ToListAsync(cancellationToken))
            .Where(c => SetupAccess.CanSeeRooms(user, c.Id))
            .ToList();

        var rules = new RatioRuleBook(db);
        var result = new List<CentreRooms>();
        foreach (var centre in centres)
        {
            var inForce = await rules.AllAsync(centre.Province, TodayAt(centre.TimeZoneId), cancellationToken);
            var rows = new List<RoomRow>();
            foreach (var room in centre.Rooms.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var rule = inForce.FirstOrDefault(r => r.AgeGroup == room.AgeGroup);
                rows.Add(new RoomRow(
                    room.Id, room.Name, room.AgeGroup, room.LicensedCapacity, rule, WarningsFor(room.LicensedCapacity, rule),
                    room.RestPeriodStartsAt, room.RestPeriodMinutes, room.SleepCheckMinutes));
            }
            result.Add(new CentreRooms(
                centre.Id, centre.Name, SetupAccess.CanManageRooms(user, centre.Id), rows, centre.Province, inForce));
        }
        return result;
    }

    /// <summary>The warnings a room with this capacity and rule would show, before it is saved.</summary>
    public static IReadOnlyList<string> WarningsFor(int licensedCapacity, RatioRule? rule) =>
        rule is null
            ? [Words.Of("No ratio rule covers this age group in this centre's province today. Check the room's setup.")]
            : RoomCheck.Warnings(licensedCapacity, rule);

    /// <summary>The rule an age group gets at a centre today, for showing it while a room is being set up.</summary>
    public async Task<RatioRule?> RuleForAsync(Guid centreId, AgeGroup ageGroup, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.Where(c => c.Id == centreId).Select(c => new { c.Province, c.TimeZoneId }).SingleOrDefaultAsync(cancellationToken);
        return centre is null ? null : await new RatioRuleBook(db).FindAsync(centre.Province, ageGroup, TodayAt(centre.TimeZoneId), cancellationToken);
    }

    /// <summary>
    /// Adds a room, for one of the age groups of its centre's province (Alberta plan, task 3). A room
    /// whose ratio is lower at rest (<see cref="OpeningHours.MayHaveRestPeriod"/>) may have a rest
    /// period (start and length, both or neither), which must fall within the centre's hours
    /// (Milestone 1.2, task 1). Any room may have a sleep-check interval from the centre's sleep
    /// policy (Milestone 1.6, task 3).
    /// </summary>
    public async Task<Guid> AddRoomAsync(
        Guid centreId, string name, AgeGroup ageGroup, int licensedCapacity,
        TimeOnly? restPeriodStartsAt = null, int? restPeriodMinutes = null, CancellationToken cancellationToken = default,
        int? sleepCheckMinutes = null)
    {
        CheckSleepChecks(sleepCheckMinutes);
        RequireRoomManager(centreId);
        var cleaned = CleanName(name, Words.Of("the room"));
        CheckCapacity(licensedCapacity);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of("That centre wasn't found."));
        await CheckAgeGroupAsync(db, centre, ageGroup, cancellationToken);
        CheckRestPeriod(centre, ageGroup, restPeriodStartsAt, restPeriodMinutes);

        var room = new Room
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            Name = cleaned,
            AgeGroup = ageGroup,
            LicensedCapacity = licensedCapacity,
            RestPeriodStartsAt = restPeriodStartsAt,
            RestPeriodMinutes = restPeriodMinutes,
            SleepCheckMinutes = sleepCheckMinutes,
            CreatedAtUtc = time.GetUtcNow(),
        };
        db.Rooms.Add(room);
        await SaveRoomAsync(db, cleaned, cancellationToken);
        return room.Id;
    }

    /// <summary>Changes a room, its rest period and sleep-check interval included: nulls clear them.</summary>
    public async Task UpdateRoomAsync(
        Guid roomId, string name, AgeGroup ageGroup, int licensedCapacity,
        TimeOnly? restPeriodStartsAt = null, int? restPeriodMinutes = null, CancellationToken cancellationToken = default,
        int? sleepCheckMinutes = null)
    {
        CheckSleepChecks(sleepCheckMinutes);
        var cleaned = CleanName(name, Words.Of("the room"));
        CheckCapacity(licensedCapacity);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var room = await db.Rooms.Include(r => r.Centre).SingleOrDefaultAsync(r => r.Id == roomId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of("That room wasn't found."));
        RequireRoomManager(room.CentreId);
        if (room.AgeGroup != ageGroup)
        {
            await CheckAgeGroupAsync(db, room.Centre, ageGroup, cancellationToken);
        }
        CheckRestPeriod(room.Centre, ageGroup, restPeriodStartsAt, restPeriodMinutes);

        room.Name = cleaned;
        room.AgeGroup = ageGroup;
        room.LicensedCapacity = licensedCapacity;
        room.RestPeriodStartsAt = restPeriodStartsAt;
        room.RestPeriodMinutes = restPeriodMinutes;
        room.SleepCheckMinutes = sleepCheckMinutes;
        await SaveRoomAsync(db, cleaned, cancellationToken);
    }

    private static async Task SaveRoomAsync(AlagaDbContext db, string name, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // 2601 and 2627: SQL Server's duplicate-key errors, here the one-name-per-centre index.
            throw new SetupRefusedException(Words.Of("This centre already has a room called \"{0}\".", name));
        }
    }

    // Rule packs take effect on a date, which each centre reaches at its own midnight.
    private DateOnly TodayAt(string timeZoneId) => CentreTime.DayAt(time.GetUtcNow(), timeZoneId);

    private void RequireOwner()
    {
        if (!SetupAccess.CanManageOrganisation(currentUser.User))
        {
            throw new SetupRefusedException(Words.Of("Only the organisation's owner can change this."));
        }
    }

    private void RequireRoomManager(Guid centreId)
    {
        if (!SetupAccess.CanManageRooms(currentUser.User, centreId))
        {
            throw new SetupRefusedException(Words.Of("You can't change rooms at that centre."));
        }
    }

    /// <summary>A room's age group is one its centre's province has a rule for today.</summary>
    private async Task CheckAgeGroupAsync(AlagaDbContext db, Centre centre, AgeGroup ageGroup, CancellationToken cancellationToken)
    {
        if (await new RatioRuleBook(db).FindAsync(centre.Province, ageGroup, TodayAt(centre.TimeZoneId), cancellationToken) is null)
        {
            throw new SetupRefusedException(Words.Of("Choose an age group from the list for {0}.", Provinces.Name(centre.Province)));
        }
    }

    private static void CheckSleepChecks(int? minutes)
    {
        if (Alaga.Ratios.SleepChecks.CheckInterval(minutes) is { } problem)
        {
            throw new SetupRefusedException(problem);
        }
    }

    private static void CheckRestPeriod(Centre centre, AgeGroup ageGroup, TimeOnly? startsAt, int? minutes)
    {
        if (OpeningHours.CheckRestPeriod(ageGroup, startsAt, minutes, centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours) is { } problem)
        {
            throw new SetupRefusedException(problem);
        }
    }

    private static string CleanName(string? name, string what)
    {
        var cleaned = name?.Trim() ?? "";
        if (cleaned.Length == 0)
        {
            throw new SetupRefusedException(Words.Of("Enter a name for {0}.", what));
        }
        if (cleaned.Length > MaxNameLength)
        {
            throw new SetupRefusedException(Words.Of("The name is too long. Keep it under {0} characters.", MaxNameLength));
        }
        return cleaned;
    }

    private static void CheckCapacity(int licensedCapacity)
    {
        if (licensedCapacity is < 1 or > MaxLicensedCapacity)
        {
            throw new SetupRefusedException(Words.Of("Enter the licensed capacity, from 1 to {0}.", MaxLicensedCapacity));
        }
    }
}
