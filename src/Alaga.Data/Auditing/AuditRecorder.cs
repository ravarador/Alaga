using System.Text.Json;
using System.Text.Json.Serialization;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Alaga.Data.Auditing;

/// <summary>
/// Turns the pending changes in a context into <see cref="AuditEntry"/> rows. Every tenant-owned
/// row is audited, and so is the organisation itself; shared rules and sign-in accounts are not.
/// </summary>
internal static class AuditRecorder
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static List<AuditEntry> Record(DbContext context, IAuditActor actor, DateTimeOffset now)
    {
        var entries = new List<AuditEntry>();

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.Entity is AuditEntry || OrganisationOf(entry) is not { } organisationId)
            {
                continue;
            }

            var action = entry.State switch
            {
                EntityState.Added => AuditAction.Added,
                EntityState.Modified => AuditAction.Modified,
                EntityState.Deleted => AuditAction.Deleted,
                _ => (AuditAction?)null,
            };
            if (action is null)
            {
                continue;
            }

            var changes = Changes(entry, action.Value);
            if (changes.Count == 0)
            {
                // Marked modified, but nothing actually changed.
                continue;
            }

            entries.Add(new AuditEntry
            {
                OrganisationId = organisationId,
                OccurredAtUtc = now,
                ActorUserId = actor.UserId,
                ActorName = actor.Name,
                Action = action.Value,
                EntityType = entry.Metadata.ClrType.Name,
                EntityId = string.Join(",", entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue)),
                Changes = JsonSerializer.Serialize(changes, Json),
            });
        }

        return entries;
    }

    private static Guid? OrganisationOf(EntityEntry entry) => entry.Entity switch
    {
        ITenantOwned owned => owned.OrganisationId,
        Organisation organisation => organisation.Id,
        _ => null,
    };

    private static SortedDictionary<string, Dictionary<string, object?>> Changes(EntityEntry entry, AuditAction action)
    {
        var changes = new SortedDictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);

        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            switch (action)
            {
                case AuditAction.Added:
                    changes[name] = new() { ["new"] = property.CurrentValue };
                    break;
                case AuditAction.Deleted:
                    changes[name] = new() { ["old"] = property.OriginalValue };
                    break;
                case AuditAction.Modified when property.IsModified && !Equals(property.OriginalValue, property.CurrentValue):
                    changes[name] = new() { ["old"] = property.OriginalValue, ["new"] = property.CurrentValue };
                    break;
            }
        }

        return changes;
    }
}
