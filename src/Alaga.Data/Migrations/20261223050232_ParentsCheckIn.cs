using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 3: whether a centre lets parents check their own children in and out, off for
/// every centre there is; and which parent did it. Attendance stays append-only as it was.
/// </summary>
public partial class _20261223050232_ParentsCheckIn : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "ParentsCheckIn",
            table: "Centres",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "RecordedByContactId",
            table: "AttendanceEvents",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_AttendanceEvents_OrganisationId_RecordedByContactId",
            table: "AttendanceEvents",
            columns: new[] { "OrganisationId", "RecordedByContactId" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_AttendanceEvents_RecordedByContact",
            table: "AttendanceEvents",
            sql: "[RecordedByContactId] IS NULL OR ([RecordedByStaffMemberId] IS NULL AND ([Kind] = 'ChildCheckedIn' OR ([Kind] = 'ChildCheckedOut' AND [PickedUpByContactId] IS NOT NULL AND [PickedUpByContactId] = [RecordedByContactId])))");

        migrationBuilder.AddForeignKey(
            name: "FK_AttendanceEvents_Contacts_OrganisationId_RecordedByContactId",
            table: "AttendanceEvents",
            columns: new[] { "OrganisationId", "RecordedByContactId" },
            principalTable: "Contacts",
            principalColumns: new[] { "OrganisationId", "Id" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_AttendanceEvents_Contacts_OrganisationId_RecordedByContactId",
            table: "AttendanceEvents");

        migrationBuilder.DropIndex(
            name: "IX_AttendanceEvents_OrganisationId_RecordedByContactId",
            table: "AttendanceEvents");

        migrationBuilder.DropCheckConstraint(
            name: "CK_AttendanceEvents_RecordedByContact",
            table: "AttendanceEvents");

        migrationBuilder.DropColumn(
            name: "ParentsCheckIn",
            table: "Centres");

        migrationBuilder.DropColumn(
            name: "RecordedByContactId",
            table: "AttendanceEvents");
    }
}
