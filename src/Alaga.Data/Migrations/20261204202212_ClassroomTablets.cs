using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.2, task 4: classroom tablets, staff PINs and PIN unlocks. Both new tables join
    /// the tenant policy (see RowLevelSecurity); unlocks are append-only, like the audit log.
    /// Attendance events gain the tablet and the staff member who recorded them.
    /// </summary>
    public partial class ClassroomTablets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PinHash",
                table: "Staff",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecordedByStaffMemberId",
                table: "AttendanceEvents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TabletId",
                table: "AttendanceEvents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClassroomTablets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SecretHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    RegisteredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RegisteredByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassroomTablets", x => x.Id);
                    table.UniqueConstraint("AK_ClassroomTablets_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.ForeignKey(
                        name: "FK_ClassroomTablets_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassroomTablets_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TabletUnlocks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClearedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TabletUnlocks", x => x.Id);
                    table.CheckConstraint("CK_TabletUnlocks_ClearedBy", "([Outcome] = 'Cleared') OR [ClearedByUserId] IS NULL");
                    table.ForeignKey(
                        name: "FK_TabletUnlocks_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TabletUnlocks_ClassroomTablets_CentreId_TabletId",
                        columns: x => new { x.CentreId, x.TabletId },
                        principalTable: "ClassroomTablets",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TabletUnlocks_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TabletUnlocks_Staff_OrganisationId_StaffMemberId",
                        columns: x => new { x.OrganisationId, x.StaffMemberId },
                        principalTable: "Staff",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_CentreId_TabletId",
                table: "AttendanceEvents",
                columns: new[] { "CentreId", "TabletId" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_OrganisationId_RecordedByStaffMemberId",
                table: "AttendanceEvents",
                columns: new[] { "OrganisationId", "RecordedByStaffMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassroomTablets_CentreId_Name",
                table: "ClassroomTablets",
                columns: new[] { "CentreId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassroomTablets_OrganisationId_CentreId",
                table: "ClassroomTablets",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_TabletUnlocks_CentreId_TabletId",
                table: "TabletUnlocks",
                columns: new[] { "CentreId", "TabletId" });

            migrationBuilder.CreateIndex(
                name: "IX_TabletUnlocks_OrganisationId_CentreId",
                table: "TabletUnlocks",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_TabletUnlocks_OrganisationId_StaffMemberId",
                table: "TabletUnlocks",
                columns: new[] { "OrganisationId", "StaffMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_TabletUnlocks_TabletId_StaffMemberId_OccurredAtUtc",
                table: "TabletUnlocks",
                columns: new[] { "TabletId", "StaffMemberId", "OccurredAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_AttendanceEvents_ClassroomTablets_CentreId_TabletId",
                table: "AttendanceEvents",
                columns: new[] { "CentreId", "TabletId" },
                principalTable: "ClassroomTablets",
                principalColumns: new[] { "CentreId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AttendanceEvents_Staff_OrganisationId_RecordedByStaffMemberId",
                table: "AttendanceEvents",
                columns: new[] { "OrganisationId", "RecordedByStaffMemberId" },
                principalTable: "Staff",
                principalColumns: new[] { "OrganisationId", "Id" },
                onDelete: ReferentialAction.Restrict);

            // Unlocks are never changed or deleted: the lockout is worked out from them.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_TabletUnlocks_AppendOnly] ON [dbo].[TabletUnlocks]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, 'Tablet unlocks are append-only: they can''t be changed or deleted.', 1;
                END;
                """);

            // The new tables join the tenant policy (see RowLevelSecurity).
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ClassroomTablets],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ClassroomTablets] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ClassroomTablets] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TabletUnlocks],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TabletUnlocks] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TabletUnlocks] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[ClassroomTablets],
                    DROP BLOCK PREDICATE ON [dbo].[ClassroomTablets] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[ClassroomTablets] AFTER UPDATE,
                    DROP FILTER PREDICATE ON [dbo].[TabletUnlocks],
                    DROP BLOCK PREDICATE ON [dbo].[TabletUnlocks] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[TabletUnlocks] AFTER UPDATE;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_AttendanceEvents_ClassroomTablets_CentreId_TabletId",
                table: "AttendanceEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_AttendanceEvents_Staff_OrganisationId_RecordedByStaffMemberId",
                table: "AttendanceEvents");

            migrationBuilder.DropTable(
                name: "TabletUnlocks");

            migrationBuilder.DropTable(
                name: "ClassroomTablets");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceEvents_CentreId_TabletId",
                table: "AttendanceEvents");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceEvents_OrganisationId_RecordedByStaffMemberId",
                table: "AttendanceEvents");

            migrationBuilder.DropColumn(
                name: "PinHash",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "RecordedByStaffMemberId",
                table: "AttendanceEvents");

            migrationBuilder.DropColumn(
                name: "TabletId",
                table: "AttendanceEvents");
        }
    }
}
