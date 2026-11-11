using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Alaga.Data.Demo;

/// <summary>
/// Adds the <see cref="DemoData"/> organisation, centre and test logins to the database.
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
        var now = timeProvider.GetUtcNow();

        if (await db.Organisations.FindAsync([DemoData.OrganisationId], cancellationToken) is null)
        {
            db.Organisations.Add(new Organisation { Id = DemoData.OrganisationId, Name = DemoData.OrganisationName, CreatedAtUtc = now });
        }

        if (await db.Centres.FindAsync([DemoData.CentreId], cancellationToken) is null)
        {
            db.Centres.Add(new Centre
            {
                Id = DemoData.CentreId,
                OrganisationId = DemoData.OrganisationId,
                Name = DemoData.CentreName,
                CreatedAtUtc = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        var added = 0;
        foreach (var login in DemoData.Logins)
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

            Guid? centreId = login.WholeOrganisation ? null : DemoData.CentreId;
            var hasRole = await db.RoleAssignments.AnyAsync(
                r => r.UserId == user.Id && r.Role == login.Role && r.OrganisationId == DemoData.OrganisationId && r.CentreId == centreId,
                cancellationToken);
            if (!hasRole)
            {
                db.RoleAssignments.Add(new RoleAssignment
                {
                    UserId = user.Id,
                    Role = login.Role,
                    OrganisationId = DemoData.OrganisationId,
                    CentreId = centreId,
                    CreatedAtUtc = now,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Demo data is in place; added {Count} test logins", added);
    }
}
