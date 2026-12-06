using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.2, task 2: a planned activity can be marked done, and the report entries it makes
/// point back at it. Both tables are already in the tenant policy; adding a column to
/// ReportEntries doesn't touch its append-only trigger.
/// </summary>
public partial class _20261206043855_PlannedActivitiesDone : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PlannedActivityId",
            table: "ReportEntries",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "DoneAtUtc",
            table: "PlannedActivities",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DoneByName",
            table: "PlannedActivities",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "AK_PlannedActivities_CentreId_Id",
            table: "PlannedActivities",
            columns: new[] { "CentreId", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_ReportEntries_CentreId_PlannedActivityId",
            table: "ReportEntries",
            columns: new[] { "CentreId", "PlannedActivityId" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_ReportEntries_PlannedActivity",
            table: "ReportEntries",
            sql: "[PlannedActivityId] IS NULL OR [Kind] = 'Activity'");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PlannedActivities_Done",
            table: "PlannedActivities",
            sql: "([DoneAtUtc] IS NULL AND [DoneByName] IS NULL) OR ([DoneAtUtc] IS NOT NULL AND LEN([DoneByName]) > 0)");

        migrationBuilder.AddForeignKey(
            name: "FK_ReportEntries_PlannedActivities_CentreId_PlannedActivityId",
            table: "ReportEntries",
            columns: new[] { "CentreId", "PlannedActivityId" },
            principalTable: "PlannedActivities",
            principalColumns: new[] { "CentreId", "Id" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ReportEntries_PlannedActivities_CentreId_PlannedActivityId",
            table: "ReportEntries");

        migrationBuilder.DropIndex(
            name: "IX_ReportEntries_CentreId_PlannedActivityId",
            table: "ReportEntries");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ReportEntries_PlannedActivity",
            table: "ReportEntries");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_PlannedActivities_CentreId_Id",
            table: "PlannedActivities");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PlannedActivities_Done",
            table: "PlannedActivities");

        migrationBuilder.DropColumn(
            name: "PlannedActivityId",
            table: "ReportEntries");

        migrationBuilder.DropColumn(
            name: "DoneAtUtc",
            table: "PlannedActivities");

        migrationBuilder.DropColumn(
            name: "DoneByName",
            table: "PlannedActivities");
    }
}
