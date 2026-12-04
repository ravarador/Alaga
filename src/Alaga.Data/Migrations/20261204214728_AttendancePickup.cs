using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.2, task 7: a check-out records the contact the child was released to. The
    /// foreign key includes the organisation, so it can't name another organisation's contact; the
    /// table stays append-only (its trigger is unchanged) and keeps its row-level security policy.
    /// </summary>
    public partial class AttendancePickup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PickedUpByContactId",
                table: "AttendanceEvents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceEvents_OrganisationId_PickedUpByContactId",
                table: "AttendanceEvents",
                columns: new[] { "OrganisationId", "PickedUpByContactId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_AttendanceEvents_PickedUpBy",
                table: "AttendanceEvents",
                sql: "[PickedUpByContactId] IS NULL OR [Kind] = 'ChildCheckedOut'");

            migrationBuilder.AddForeignKey(
                name: "FK_AttendanceEvents_Contacts_OrganisationId_PickedUpByContactId",
                table: "AttendanceEvents",
                columns: new[] { "OrganisationId", "PickedUpByContactId" },
                principalTable: "Contacts",
                principalColumns: new[] { "OrganisationId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AttendanceEvents_Contacts_OrganisationId_PickedUpByContactId",
                table: "AttendanceEvents");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceEvents_OrganisationId_PickedUpByContactId",
                table: "AttendanceEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AttendanceEvents_PickedUpBy",
                table: "AttendanceEvents");

            migrationBuilder.DropColumn(
                name: "PickedUpByContactId",
                table: "AttendanceEvents");
        }
    }
}
