using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.4, task 2: staff shifts, a week at a time, in the tenant policy.
/// </summary>
public partial class _20261206073525_StaffShifts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StaffShifts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                StartsAt = table.Column<TimeOnly>(type: "time", nullable: false),
                EndsAt = table.Column<TimeOnly>(type: "time", nullable: false),
                BreakMinutes = table.Column<int>(type: "int", nullable: false),
                PlannedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PlannedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StaffShifts", x => x.Id);
                table.CheckConstraint("CK_StaffShifts_PlannedByName", "LEN([PlannedByName]) > 0");
                table.CheckConstraint("CK_StaffShifts_Times", "[StartsAt] < [EndsAt] AND [BreakMinutes] >= 0 AND [BreakMinutes] < DATEDIFF(MINUTE, [StartsAt], [EndsAt])");
                table.ForeignKey(
                    name: "FK_StaffShifts_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffShifts_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffShifts_Rooms_CentreId_RoomId",
                    columns: x => new { x.CentreId, x.RoomId },
                    principalTable: "Rooms",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffShifts_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StaffShifts_CentreId_Day",
            table: "StaffShifts",
            columns: new[] { "CentreId", "Day" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffShifts_CentreId_RoomId",
            table: "StaffShifts",
            columns: new[] { "CentreId", "RoomId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffShifts_OrganisationId_CentreId",
            table: "StaffShifts",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffShifts_OrganisationId_StaffMemberId",
            table: "StaffShifts",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffShifts_StaffMemberId_Day",
            table: "StaffShifts",
            columns: new[] { "StaffMemberId", "Day" });

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffShifts],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffShifts] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffShifts] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[StaffShifts],
                DROP BLOCK PREDICATE ON [dbo].[StaffShifts] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[StaffShifts] AFTER UPDATE;
            """);

        migrationBuilder.DropTable(
            name: "StaffShifts");
    }
}
