using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 7: a centre's closed days, early closings, days without school and events, and
/// the rooms each is about. The new tables join the tenant policy.
/// </summary>
public partial class _20261223090531_CentreCalendar : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CalendarDays",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                FirstDay = table.Column<DateOnly>(type: "date", nullable: false),
                LastDay = table.Column<DateOnly>(type: "date", nullable: false),
                StartsAt = table.Column<TimeOnly>(type: "time", nullable: true),
                EndsAt = table.Column<TimeOnly>(type: "time", nullable: true),
                Title = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                IsUnplanned = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ChangedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ChangedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ToldAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ToldAs = table.Column<string>(type: "nvarchar(max)", nullable: true),
                RemovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RemovedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CalendarDays", x => x.Id);
                table.UniqueConstraint("AK_CalendarDays_CentreId_Id", x => new { x.CentreId, x.Id });
                table.CheckConstraint("CK_CalendarDays_Changed", "([ChangedAtUtc] IS NULL AND [ChangedByName] IS NULL) OR ([ChangedAtUtc] IS NOT NULL AND [ChangedByName] IS NOT NULL AND LEN([ChangedByName]) > 0)");
                table.CheckConstraint("CK_CalendarDays_CreatedByName", "LEN([CreatedByName]) > 0");
                table.CheckConstraint("CK_CalendarDays_Days", "[LastDay] >= [FirstDay]");
                table.CheckConstraint("CK_CalendarDays_Removed", "([RemovedAtUtc] IS NULL AND [RemovedByName] IS NULL) OR ([RemovedAtUtc] IS NOT NULL AND [RemovedByName] IS NOT NULL AND LEN([RemovedByName]) > 0)");
                table.CheckConstraint("CK_CalendarDays_Shape", "([Kind] = 'Closed' AND [StartsAt] IS NULL AND [EndsAt] IS NULL) OR ([Kind] = 'ClosesEarly' AND [StartsAt] IS NULL AND [EndsAt] IS NOT NULL) OR ([Kind] = 'NoSchool' AND [StartsAt] IS NULL AND [EndsAt] IS NULL AND [IsUnplanned] = 0) OR ([Kind] = 'Event' AND ([EndsAt] IS NULL OR ([StartsAt] IS NOT NULL AND [EndsAt] > [StartsAt])) AND [IsUnplanned] = 0)");
                table.CheckConstraint("CK_CalendarDays_Words", "LEN([Title]) > 0 AND ([Note] IS NULL OR LEN([Note]) > 0)");
                table.ForeignKey(
                    name: "FK_CalendarDays_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CalendarDays_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "CalendarDayRooms",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CalendarDayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CalendarDayRooms", x => x.Id);
                table.ForeignKey(
                    name: "FK_CalendarDayRooms_CalendarDays_CentreId_CalendarDayId",
                    columns: x => new { x.CentreId, x.CalendarDayId },
                    principalTable: "CalendarDays",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CalendarDayRooms_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CalendarDayRooms_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CalendarDayRooms_Rooms_CentreId_RoomId",
                    columns: x => new { x.CentreId, x.RoomId },
                    principalTable: "Rooms",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CalendarDayRooms_CalendarDayId_RoomId",
            table: "CalendarDayRooms",
            columns: new[] { "CalendarDayId", "RoomId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CalendarDayRooms_CentreId_CalendarDayId",
            table: "CalendarDayRooms",
            columns: new[] { "CentreId", "CalendarDayId" });

        migrationBuilder.CreateIndex(
            name: "IX_CalendarDayRooms_CentreId_RoomId",
            table: "CalendarDayRooms",
            columns: new[] { "CentreId", "RoomId" });

        migrationBuilder.CreateIndex(
            name: "IX_CalendarDayRooms_OrganisationId_CentreId",
            table: "CalendarDayRooms",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_CalendarDays_CentreId_LastDay",
            table: "CalendarDays",
            columns: new[] { "CentreId", "LastDay" });

        migrationBuilder.CreateIndex(
            name: "IX_CalendarDays_OrganisationId_CentreId",
            table: "CalendarDays",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CalendarDays],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CalendarDays] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CalendarDays] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CalendarDayRooms],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CalendarDayRooms] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CalendarDayRooms] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[CalendarDayRooms],
                DROP BLOCK PREDICATE ON [dbo].[CalendarDayRooms] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[CalendarDayRooms] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[CalendarDays],
                DROP BLOCK PREDICATE ON [dbo].[CalendarDays] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[CalendarDays] AFTER UPDATE;
            """);

        migrationBuilder.DropTable(
            name: "CalendarDayRooms");

        migrationBuilder.DropTable(
            name: "CalendarDays");
    }
}
