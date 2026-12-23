using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Setup;

/// <summary>A step of setting up a new organisation's first centre, in the order the wizard asks.</summary>
public enum GetStartedStep
{
    /// <summary>The centre's name, time zone and opening hours.</summary>
    Centre,

    /// <summary>At least one room.</summary>
    Rooms,

    /// <summary>At least one staff record at the centre, for ratios and the tablet's sign-in.</summary>
    Staff,

    /// <summary>Someone besides the owner invited to sign in.</summary>
    Team,

    /// <summary>At least one child at the centre, usually from the spreadsheet import.</summary>
    Children,
}

/// <summary>
/// Where an organisation's first centre stands. Read from the records themselves, so a step done
/// on its own page (Staff, People, the import) counts as done here too, and nothing is stored.
/// </summary>
/// <param name="Province">The first centre's province, whose time zones are offered.</param>
public sealed record GetStartedProgress(
    string OrganisationName, Guid? CentreId, string? CentreName, bool HoursSet,
    int Rooms, int Staff, int Team, int Children, string Province = Provinces.Ontario)
{
    public bool IsDone(GetStartedStep step) => step switch
    {
        GetStartedStep.Centre => CentreId is not null && HoursSet,
        GetStartedStep.Rooms => Rooms > 0,
        GetStartedStep.Staff => Staff > 0,
        GetStartedStep.Team => Team > 0,
        GetStartedStep.Children => Children > 0,
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, null),
    };

    public static IReadOnlyList<GetStartedStep> Steps { get; } = Enum.GetValues<GetStartedStep>();

    public int Done => Steps.Count(IsDone);

    public bool AllDone => Done == Steps.Count;

    /// <summary>The first step not done, which the wizard opens; null when all are done.</summary>
    public GetStartedStep? Next => Steps.Cast<GetStartedStep?>().FirstOrDefault(s => !IsDone(s!.Value));

    /// <summary>"2 of 5 steps done".</summary>
    public string DoneText => Words.Of("{0} of {1} steps done", Done, Steps.Count);
}

/// <summary>
/// The setup wizard's reading of an organisation (Milestone 4.1, task 2). The wizard's changes go
/// through <see cref="SetupService"/>, so they are checked and audited as on the Organisation and
/// Rooms pages.
/// </summary>
public sealed class GetStartedService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser)
{
    public const string Path = "/app/get-started";

    /// <summary>The organisation's progress, or null for someone who can't set it up.</summary>
    public async Task<GetStartedProgress?> ProgressAsync(CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageOrganisation(currentUser.User) || AlagaClaims.UserIdOf(currentUser.User) is not { } userId)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var organisation = await db.Organisations.AsNoTracking().Select(o => o.Name).SingleOrDefaultAsync(cancellationToken);
        if (organisation is null)
        {
            return null;
        }
        var centre = await db.Centres.AsNoTracking()
            .OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.Province, HoursSet = c.IsOpen24Hours || (c.OpensAt != null && c.ClosesAt != null) })
            .FirstOrDefaultAsync(cancellationToken);
        var team = await db.RoleAssignments.CountAsync(r => r.UserId != userId, cancellationToken);
        if (centre is null)
        {
            return new GetStartedProgress(organisation, null, null, false, 0, 0, team, 0);
        }
        return new GetStartedProgress(
            organisation, centre.Id, centre.Name, centre.HoursSet,
            await db.Rooms.CountAsync(r => r.CentreId == centre.Id, cancellationToken),
            await db.Staff.CountAsync(s => s.CentreId == centre.Id, cancellationToken),
            team,
            await db.Children.CountAsync(c => c.CentreId == centre.Id, cancellationToken),
            centre.Province);
    }
}
