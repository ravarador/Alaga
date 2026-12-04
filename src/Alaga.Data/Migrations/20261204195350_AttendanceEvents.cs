using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.2, task 3: attendance events. The table is append-only, like the audit log,
    /// and joins the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class AttendanceEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_Staff_OrganisationId_Id",
                table: "Staff",
                columns: new[] { "OrganisationId", "Id" });

            migrationBuilder.CreateTable(
                name: "AttendanceEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    UndoesEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceEvents", x => x.Id);
                    table.UniqueConstraint("AK_AttendanceEvents_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_AttendanceEvents_Note", "[Note] IS NULL OR [Kind] = 'ChildAbsent'");
                    table.CheckConstraint("CK_AttendanceEvents_Shape", "([Kind] IN ('ChildCheckedIn', 'ChildMoved') AND [ChildId] IS NOT NULL AND [StaffMemberId] IS NULL AND [RoomId] IS NOT NULL AND [UndoesEventId] IS NULL) OR ([Kind] IN ('ChildCheckedOut', 'ChildAbsent') AND [ChildId] IS NOT NULL AND [StaffMemberId] IS NULL AND [RoomId] IS NULL AND [UndoesEventId] IS NULL) OR ([Kind] = 'StaffSignedIn' AND [ChildId] IS NULL AND [StaffMemberId] IS NOT NULL AND [RoomId] IS NOT NULL AND [UndoesEventId] IS NULL) OR ([Kind] = 'StaffSignedOut' AND [ChildId] IS NULL AND [StaffMemberId] IS NOT NULL AND [RoomId] IS NULL AND [UndoesEventId] IS NULL) OR ([Kind] = 'Undone' AND [ChildId] IS NULL AND [StaffMemberId] IS NULL AND [RoomId] IS NULL AND [UndoesEventId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_AttendanceEvents_AttendanceEvents_CentreId_UndoesEventId",
                        columns: x => new { x.CentreId, x.UndoesEventId },
                        principalTable: "AttendanceEvents",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceEvents_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceEvents_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceEvents_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceEvents_Rooms_CentreId_RoomId",
                        columns: x => new { x.CentreId, x.RoomId },
                        principalTable: "Rooms",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceEvents_Staff_OrganisationId_StaffMemberId",
                        columns: x => new { x.OrganisationId, x.StaffMemberId },
                        principalTable: "Staff",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_CentreId_OccurredAtUtc",
                table: "AttendanceEvents",
                columns: new[] { "CentreId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_CentreId_RoomId",
                table: "AttendanceEvents",
                columns: new[] { "CentreId", "RoomId" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_CentreId_UndoesEventId",
                table: "AttendanceEvents",
                columns: new[] { "CentreId", "UndoesEventId" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_OrganisationId_CentreId",
                table: "AttendanceEvents",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_OrganisationId_ChildId",
                table: "AttendanceEvents",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_OrganisationId_StaffMemberId",
                table: "AttendanceEvents",
                columns: new[] { "OrganisationId", "StaffMemberId" });

            // Events are never changed or deleted: a mistake is put right with an "Undone" event.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_AttendanceEvents_AppendOnly] ON [dbo].[AttendanceEvents]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, 'Attendance events are append-only: they can''t be changed or deleted. Record an "Undone" event instead.', 1;
                END;
                """);

            // The new table joins the tenant policy (see RowLevelSecurity), so the database itself
            // keeps each organisation's attendance apart.
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AttendanceEvents],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AttendanceEvents] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AttendanceEvents] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[AttendanceEvents],
                    DROP BLOCK PREDICATE ON [dbo].[AttendanceEvents] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[AttendanceEvents] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "AttendanceEvents");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Staff_OrganisationId_Id",
                table: "Staff");
        }
    }
}
