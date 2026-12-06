using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.4, task 5: staff members' time off requests, decided once (no delete, and no change
/// to a request already approved or declined), in the tenant policy.
/// </summary>
public partial class _20261206082400_TimeOffRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TimeOffRequests",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FirstDay = table.Column<DateOnly>(type: "date", nullable: false),
                LastDay = table.Column<DateOnly>(type: "date", nullable: false),
                Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RequestedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                State = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                DecidedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TimeOffRequests", x => x.Id);
                table.CheckConstraint("CK_TimeOffRequests_Days", "[FirstDay] <= [LastDay]");
                table.CheckConstraint("CK_TimeOffRequests_Decision", "([State] = 'Requested' AND [DecidedAtUtc] IS NULL AND [DecidedByName] IS NULL) OR ([State] IN ('Approved', 'Declined') AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedByName]) > 0)");
                table.CheckConstraint("CK_TimeOffRequests_RequestedByName", "LEN([RequestedByName]) > 0");
                table.ForeignKey(
                    name: "FK_TimeOffRequests_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TimeOffRequests_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TimeOffRequests_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TimeOffRequests_CentreId_LastDay",
            table: "TimeOffRequests",
            columns: new[] { "CentreId", "LastDay" });

        migrationBuilder.CreateIndex(
            name: "IX_TimeOffRequests_OrganisationId_CentreId",
            table: "TimeOffRequests",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_TimeOffRequests_OrganisationId_StaffMemberId",
            table: "TimeOffRequests",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_TimeOffRequests_StaffMemberId_LastDay",
            table: "TimeOffRequests",
            columns: new[] { "StaffMemberId", "LastDay" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_TimeOffRequests_Decided] ON [dbo].[TimeOffRequests]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    THROW 51000, 'A time off request can''t be deleted.', 1;
                IF EXISTS (SELECT 1 FROM deleted WHERE [State] <> 'Requested')
                    THROW 51000, 'A time off request is decided once: it can''t be changed after.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TimeOffRequests],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TimeOffRequests] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TimeOffRequests] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[TimeOffRequests],
                DROP BLOCK PREDICATE ON [dbo].[TimeOffRequests] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[TimeOffRequests] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_TimeOffRequests_Decided];");

        migrationBuilder.DropTable(
            name: "TimeOffRequests");
    }
}
