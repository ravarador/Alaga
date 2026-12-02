using System.Security.Claims;
using System.Text.Json;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Auditing;

/// <summary>One line of the audit log screen: when, who, and what changed, in words.</summary>
public sealed record AuditLine(long Id, DateTimeOffset OccurredAtUtc, string Who, string Summary, IReadOnlyList<string> Details);

/// <summary>Turns stored audit entries into words people read (Milestone 0.3, task 6).</summary>
public static class AuditWords
{
    // Columns every row has, which say nothing a reader needs.
    private static readonly HashSet<string> Hidden = new(StringComparer.Ordinal)
    {
        "Id", "OrganisationId", "CreatedAtUtc", "CentreId", "UserId", "RulePackId",
    };

    private static readonly Dictionary<string, string> Things = new(StringComparer.Ordinal)
    {
        ["Organisation"] = "organisation",
        ["Centre"] = "centre",
        ["Room"] = "room",
        ["RoleAssignment"] = "role",
    };

    private static readonly Dictionary<string, string> Fields = new(StringComparer.Ordinal)
    {
        ["Name"] = "Name",
        ["LicensedCapacity"] = "Licensed capacity",
        ["AgeGroup"] = "Age group",
        ["Province"] = "Province",
        ["Role"] = "Role",
    };

    /// <summary>
    /// The summary and details for one entry. <paramref name="currentName"/> names the row when the
    /// change itself doesn't, for example a room whose capacity changed.
    /// </summary>
    public static (string Summary, IReadOnlyList<string> Details) Describe(
        string entityType, AuditAction action, string changesJson, string? currentName)
    {
        var changes = Parse(changesJson);
        var thing = Things.GetValueOrDefault(entityType, entityType);
        var name = Value(changes, entityType == "RoleAssignment" ? "Role" : "Name", action == AuditAction.Deleted ? "old" : "new")
            ?? currentName;
        var verb = action switch
        {
            AuditAction.Added => "Added",
            AuditAction.Deleted => "Removed",
            _ => "Changed",
        };
        var summary = name is null ? $"{verb} {thing}" : $"{verb} {thing} {Show(name, entityType == "RoleAssignment" ? "Role" : "Name")}";

        var details = new List<string>();
        if (action == AuditAction.Modified)
        {
            foreach (var (field, values) in changes)
            {
                if (Hidden.Contains(field))
                {
                    continue;
                }
                var label = Fields.GetValueOrDefault(field, field);
                details.Add($"{label}: {Show(values.GetValueOrDefault("old"), field)} → {Show(values.GetValueOrDefault("new"), field)}");
            }
        }
        else
        {
            foreach (var (field, values) in changes)
            {
                if (Hidden.Contains(field) || field == "Name" || (entityType == "RoleAssignment" && field == "Role"))
                {
                    continue;
                }
                var label = Fields.GetValueOrDefault(field, field);
                details.Add($"{label}: {Show(values.GetValueOrDefault(action == AuditAction.Deleted ? "old" : "new"), field)}");
            }
        }

        return (summary, details);
    }

    /// <summary>The centre id a change records, old or new, if it records one.</summary>
    public static Guid? CentreIn(string changesJson)
    {
        var changes = Parse(changesJson);
        var value = Value(changes, "CentreId", "new") ?? Value(changes, "CentreId", "old");
        return Guid.TryParse(value, out var id) ? id : null;
    }

    private static string Show(string? value, string field) => value switch
    {
        null => "none",
        _ when field == "AgeGroup" && Enum.TryParse<AgeGroup>(value, out var ageGroup) => AgeGroupNames.Describe(ageGroup),
        _ when field == "Role" && Enum.TryParse<Role>(value, out var role) => RoleNames.Of(role),
        _ when field == "Province" && value.Trim() == Provinces.Ontario => "Ontario",
        _ => value,
    };

    private static string? Value(Dictionary<string, Dictionary<string, string?>> changes, string field, string which) =>
        changes.TryGetValue(field, out var values) ? values.GetValueOrDefault(which) : null;

    private static Dictionary<string, Dictionary<string, string?>> Parse(string changesJson)
    {
        var result = new Dictionary<string, Dictionary<string, string?>>(StringComparer.Ordinal);
        try
        {
            using var document = JsonDocument.Parse(changesJson);
            foreach (var field in document.RootElement.EnumerateObject())
            {
                var values = new Dictionary<string, string?>(StringComparer.Ordinal);
                foreach (var side in field.Value.EnumerateObject())
                {
                    values[side.Name] = side.Value.ValueKind switch
                    {
                        JsonValueKind.Null or JsonValueKind.Undefined => null,
                        JsonValueKind.String => side.Value.GetString(),
                        _ => side.Value.GetRawText(),
                    };
                }
                result[field.Name] = values;
            }
        }
        catch (JsonException)
        {
            // An entry that doesn't parse still shows who did what and when.
        }
        return result;
    }
}

/// <summary>Who sees which entries: the owner all of them, a director those about their centres.</summary>
public static class AuditLogAccess
{
    /// <summary>The centres whose entries this person sees, or null for every entry in the organisation.</summary>
    public static IReadOnlySet<Guid>? CentresFor(ClaimsPrincipal user)
    {
        var roles = AlagaClaims.RolesOf(user);
        if (roles.Any(r => r.Role == Role.Owner))
        {
            return null;
        }
        return roles.Where(r => r.Role == Role.Director && r.CentreId is not null).Select(r => r.CentreId!.Value).ToHashSet();
    }
}

/// <summary>Reads the audit log, newest first, for the signed-in person.</summary>
public sealed class AuditLogReader(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser)
{
    public const int PageSize = 50;

    /// <summary>
    /// Up to <see cref="PageSize"/> lines older than <paramref name="beforeId"/>, and whether there
    /// are more. A director's entries are picked out of the organisation's, so this reads in batches.
    /// </summary>
    public async Task<(IReadOnlyList<AuditLine> Lines, bool More)> PageAsync(long? beforeId, CancellationToken cancellationToken = default)
    {
        var centres = AuditLogAccess.CentresFor(currentUser.User);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var lines = new List<AuditLine>();
        var cursor = beforeId;
        while (true)
        {
            var batch = await db.AuditLog.AsNoTracking()
                .Where(e => cursor == null || e.Id < cursor)
                .OrderByDescending(e => e.Id)
                .Take(PageSize * 2)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                return (lines, false);
            }

            var names = await NamesAsync(db, batch, cancellationToken);
            foreach (var entry in batch)
            {
                if (centres is not null && !(await CentreOfAsync(db, entry, cancellationToken) is { } centre && centres.Contains(centre)))
                {
                    continue;
                }
                if (lines.Count == PageSize)
                {
                    return (lines, true);
                }
                var (summary, details) = AuditWords.Describe(entry.EntityType, entry.Action, entry.Changes, names.GetValueOrDefault((entry.EntityType, entry.EntityId)));
                lines.Add(new AuditLine(entry.Id, entry.OccurredAtUtc, entry.ActorName, summary, details));
            }
            cursor = batch[^1].Id;
        }
    }

    /// <summary>Current names of the organisations, centres and rooms a batch mentions.</summary>
    private static async Task<Dictionary<(string, string), string>> NamesAsync(
        AlagaDbContext db, List<AuditEntry> batch, CancellationToken cancellationToken)
    {
        var names = new Dictionary<(string, string), string>();
        var ids = batch.Select(e => Guid.TryParse(e.EntityId, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        foreach (var o in await db.Organisations.Where(o => ids.Contains(o.Id)).Select(o => new { o.Id, o.Name }).ToListAsync(cancellationToken))
        {
            names[("Organisation", o.Id.ToString())] = o.Name;
        }
        foreach (var c in await db.Centres.Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken))
        {
            names[("Centre", c.Id.ToString())] = c.Name;
        }
        foreach (var r in await db.Rooms.Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
        {
            names[("Room", r.Id.ToString())] = r.Name;
        }
        return names;
    }

    /// <summary>The centre an entry is about, if any: from the change itself, or from the row as it is now.</summary>
    private static async Task<Guid?> CentreOfAsync(AlagaDbContext db, AuditEntry entry, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(entry.EntityId, out var id))
        {
            return null;
        }
        return entry.EntityType switch
        {
            "Centre" => id,
            "Room" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Rooms.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "RoleAssignment" => AuditWords.CentreIn(entry.Changes)
                ?? await db.RoleAssignments.Where(r => r.Id == id).Select(r => r.CentreId).SingleOrDefaultAsync(cancellationToken),
            _ => null,
        };
    }
}
