namespace Alaga.Data.Tenancy;

/// <summary>Thrown when a save would add, change or delete another organisation's rows.</summary>
public sealed class TenantViolationException(string message) : InvalidOperationException(message);
