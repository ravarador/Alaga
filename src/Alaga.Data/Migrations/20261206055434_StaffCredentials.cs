using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.3, task 1: staff members' credentials. Rows can't be changed or deleted (a renewal
/// is a new row), and the table is in the tenant policy.
/// </summary>
public partial class _20261206055434_StaffCredentials : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StaffCredentials",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                ExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
                Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StaffCredentials", x => x.Id);
                table.CheckConstraint("CK_StaffCredentials_ExpiresOn", "([Kind] IN ('EceRegistration', 'FirstAid') AND [ExpiresOn] IS NOT NULL AND [ExpiresOn] > [IssuedOn]) OR ([Kind] IN ('VulnerableSectorCheck', 'OffenceDeclaration') AND [ExpiresOn] IS NULL)");
                table.CheckConstraint("CK_StaffCredentials_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_StaffCredentials_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffCredentials_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StaffCredentials_OrganisationId_StaffMemberId",
            table: "StaffCredentials",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffCredentials_StaffMemberId_RecordedAtUtc",
            table: "StaffCredentials",
            columns: new[] { "StaffMemberId", "RecordedAtUtc" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_StaffCredentials_Stays] ON [dbo].[StaffCredentials]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'A staff credential can''t be changed or deleted; record a new one.', 1;
            END;
            """);

        // The new table joins the tenant policy (see RowLevelSecurity), so the database itself
        // keeps each organisation's staff credentials apart.
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffCredentials],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffCredentials] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffCredentials] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[StaffCredentials],
                DROP BLOCK PREDICATE ON [dbo].[StaffCredentials] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[StaffCredentials] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_StaffCredentials_Stays];");

        migrationBuilder.DropTable(
            name: "StaffCredentials");
    }
}
