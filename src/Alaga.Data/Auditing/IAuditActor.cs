namespace Alaga.Data.Auditing;

/// <summary>
/// Who is making the changes a database context saves, for the audit log. The migration service
/// uses <see cref="FixedAuditActor.System"/>; the API will use the signed-in user once sign-in
/// lands (Milestone 0.2). A context with no actor records "Unknown".
/// </summary>
public interface IAuditActor
{
    /// <summary>The signed-in user's id, or null for the system.</summary>
    Guid? UserId { get; }

    /// <summary>The name to show in the log, for example "Maria Santos".</summary>
    string Name { get; }
}

/// <summary>An audit actor that is always the same person or process.</summary>
public sealed class FixedAuditActor(Guid? userId, string name) : IAuditActor
{
    public static FixedAuditActor System { get; } = new(null, "Alaga system");

    public static FixedAuditActor Unknown { get; } = new(null, "Unknown");

    public Guid? UserId { get; } = userId;

    public string Name { get; } = string.IsNullOrWhiteSpace(name)
        ? throw new ArgumentException("An audit actor needs a name.", nameof(name))
        : name;
}
