using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 0.3, task 2: SQL Server row-level security on the tenant-owned tables, the second
    /// lock behind the EF Core query filters (see Tenancy/RowLevelSecurity.cs). A row is visible,
    /// and can be written, only when the connection's session context names its organisation or
    /// the system scope. The filter predicate also stops updates and deletes of hidden rows; the
    /// block predicates stop inserting, or moving a row into, another organisation.
    /// The SQL is written out here, not built from code, so this migration never changes later.
    /// </summary>
    public partial class TenantIsolation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE SCHEMA [security];");

            migrationBuilder.Sql(
                """
                CREATE FUNCTION [security].[fn_TenantAccess](@OrganisationId uniqueidentifier)
                RETURNS TABLE
                WITH SCHEMABINDING
                AS
                RETURN SELECT 1 AS [Allowed]
                WHERE CAST(SESSION_CONTEXT(N'Alaga.System') AS bit) = 1
                   OR CAST(SESSION_CONTEXT(N'Alaga.OrganisationId') AS uniqueidentifier) = @OrganisationId;
                """);

            migrationBuilder.Sql(
                """
                CREATE SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([Id]) ON [dbo].[Organisations],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([Id]) ON [dbo].[Organisations] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([Id]) ON [dbo].[Organisations] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Centres],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Centres] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Centres] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Rooms],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Rooms] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Rooms] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[RoleAssignments],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[RoleAssignments] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[RoleAssignments] AFTER UPDATE
                WITH (STATE = ON);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SECURITY POLICY [security].[TenantPolicy];");
            migrationBuilder.Sql("DROP FUNCTION [security].[fn_TenantAccess];");
            migrationBuilder.Sql("DROP SCHEMA [security];");
        }
    }
}
