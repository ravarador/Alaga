using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Alaga.Data.Demo;

/// <summary>
/// Adds the <see cref="DemoData"/> organisations, centres and test logins to the database.
/// Only adds what is missing, so it is safe to run at every start, and it never changes or
/// removes anything (a test login whose password you changed keeps the new one).
/// </summary>
public class DemoDataSeeder(
    AlagaDbContext db,
    UserManager<AlagaUser> userManager,
    TimeProvider timeProvider,
    ILogger<DemoDataSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var added = await SeedOrganisationAsync(
            DemoData.OrganisationId, DemoData.OrganisationName, DemoData.CentreId, DemoData.CentreName,
            DemoData.Logins, cancellationToken);
        added += await SeedOrganisationAsync(
            DemoData.SecondOrganisationId, DemoData.SecondOrganisationName, DemoData.SecondCentreId, DemoData.SecondCentreName,
            DemoData.SecondOrganisationLogins, cancellationToken);

        logger.LogInformation("Demo data is in place; added {Count} test logins", added);
    }

    private async Task<int> SeedOrganisationAsync(
        Guid organisationId,
        string organisationName,
        Guid centreId,
        string centreName,
        IReadOnlyList<DemoData.Login> logins,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        if (await db.Organisations.FindAsync([organisationId], cancellationToken) is null)
        {
            db.Organisations.Add(new Organisation { Id = organisationId, Name = organisationName, CreatedAtUtc = now });
        }

        if (await db.Centres.FindAsync([centreId], cancellationToken) is null)
        {
            db.Centres.Add(new Centre
            {
                Id = centreId,
                OrganisationId = organisationId,
                Name = centreName,
                CreatedAtUtc = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        var added = 0;
        foreach (var login in logins)
        {
            var user = await userManager.FindByEmailAsync(login.Email);
            if (user is null)
            {
                user = new AlagaUser
                {
                    UserName = login.Email,
                    Email = login.Email,
                    EmailConfirmed = true,
                    DisplayName = login.DisplayName,
                    CreatedAtUtc = now,
                };
                var result = await userManager.CreateAsync(user, DemoData.Password);
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Could not create test login {login.Email}: {string.Join(" ", result.Errors.Select(e => e.Description))}");
                }
                added++;
            }

            Guid? loginCentreId = login.WholeOrganisation ? null : centreId;
            var hasRole = await db.RoleAssignments.AnyAsync(
                r => r.UserId == user.Id && r.Role == login.Role && r.OrganisationId == organisationId && r.CentreId == loginCentreId,
                cancellationToken);
            if (!hasRole)
            {
                db.RoleAssignments.Add(new RoleAssignment
                {
                    UserId = user.Id,
                    Role = login.Role,
                    OrganisationId = organisationId,
                    CentreId = loginCentreId,
                    CreatedAtUtc = now,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return added;
    }
}
