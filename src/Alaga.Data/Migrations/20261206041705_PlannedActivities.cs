using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.2, task 1: activities planned for a room on a day, the weekly planner; the table is
/// in the tenant policy.
/// </summary>
public partial class _20261206041705_PlannedActivities : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlannedActivities",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                Foundations = table.Column<int>(type: "int", nullable: false),
                PlannedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PlannedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlannedActivities", x => x.Id);
                table.UniqueConstraint("AK_PlannedActivities_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_PlannedActivities_Foundations", "[Foundations] BETWEEN 0 AND 15");
                table.CheckConstraint("CK_PlannedActivities_PlannedByName", "LEN([PlannedByName]) > 0");
                table.CheckConstraint("CK_PlannedActivities_Title", "LEN([Title]) > 0");
                table.ForeignKey(
                    name: "FK_PlannedActivities_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PlannedActivities_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PlannedActivities_Rooms_CentreId_RoomId",
                    columns: x => new { x.CentreId, x.RoomId },
                    principalTable: "Rooms",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PlannedActivities_CentreId_RoomId",
            table: "PlannedActivities",
            columns: new[] { "CentreId", "RoomId" });

        migrationBuilder.CreateIndex(
            name: "IX_PlannedActivities_OrganisationId_CentreId",
            table: "PlannedActivities",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_PlannedActivities_RoomId_Day",
            table: "PlannedActivities",
            columns: new[] { "RoomId", "Day" });

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PlannedActivities],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PlannedActivities] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PlannedActivities] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[PlannedActivities],
                DROP BLOCK PREDICATE ON [dbo].[PlannedActivities] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[PlannedActivities] AFTER UPDATE;
            """);

        migrationBuilder.DropTable(
            name: "PlannedActivities");
    }
}
