using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Alaga.Data.Tenancy;

/// <summary>
/// Tells SQL Server the context's tenant scope each time a connection opens, so the row-level
/// security policy (see <see cref="RowLevelSecurity"/>) can apply it. The values are set
/// read-only: nothing else on the connection, not even injected SQL, can change them. SQL Server
/// clears them when a pooled connection is reused, and they are set again on the next open.
/// </summary>
public sealed class TenantSessionInterceptor : DbConnectionInterceptor
{
    public static TenantSessionInterceptor Instance { get; } = new();

    private TenantSessionInterceptor()
    {
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateCommand(connection, eventData);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection, eventData);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbCommand CreateCommand(DbConnection connection, ConnectionEndEventData eventData)
    {
        var scope = (eventData.Context as AlagaDbContext)?.TenantScope ?? TenantScope.None;

        var command = connection.CreateCommand();
        command.CommandText =
            $"EXEC sp_set_session_context @key = N'{RowLevelSecurity.OrganisationKey}', @value = @organisation, @read_only = 1; " +
            $"EXEC sp_set_session_context @key = N'{RowLevelSecurity.SystemKey}', @value = @system, @read_only = 1;";
        AddParameter(command, "@organisation", scope.OrganisationId);
        AddParameter(command, "@system", scope.IsSystem);
        return command;
    }

    private static void AddParameter(DbCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }
}
