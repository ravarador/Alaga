using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.5, task 5: an accepted offer points at the child made from it on the start date.
/// PlaceOffers is already in the tenant policy; the key keeps the child in the offer's organisation.
/// </summary>
public partial class _20261206001924_StartDate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ChildId",
            table: "PlaceOffers",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_PlaceOffers_ChildId",
            table: "PlaceOffers",
            column: "ChildId",
            unique: true,
            filter: "[ChildId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_PlaceOffers_OrganisationId_ChildId",
            table: "PlaceOffers",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.AddForeignKey(
            name: "FK_PlaceOffers_Children_OrganisationId_ChildId",
            table: "PlaceOffers",
            columns: new[] { "OrganisationId", "ChildId" },
            principalTable: "Children",
            principalColumns: new[] { "OrganisationId", "Id" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_PlaceOffers_Children_OrganisationId_ChildId",
            table: "PlaceOffers");

        migrationBuilder.DropIndex(
            name: "IX_PlaceOffers_ChildId",
            table: "PlaceOffers");

        migrationBuilder.DropIndex(
            name: "IX_PlaceOffers_OrganisationId_ChildId",
            table: "PlaceOffers");

        migrationBuilder.DropColumn(
            name: "ChildId",
            table: "PlaceOffers");
    }
}
