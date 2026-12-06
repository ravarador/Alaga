using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.1, task 1: observations of children, tagged to the four foundations, with the
/// children in each; both tables in the tenant policy.
/// </summary>
public partial class _20261206021350_Observations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Observations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ObservedOn = table.Column<DateOnly>(type: "date", nullable: false),
                Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Foundations = table.Column<int>(type: "int", nullable: false),
                PhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                SharedWithFamily = table.Column<bool>(type: "bit", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Observations", x => x.Id);
                table.UniqueConstraint("AK_Observations_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_Observations_Foundations", "[Foundations] BETWEEN 1 AND 15");
                table.CheckConstraint("CK_Observations_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_Observations_Text", "LEN([Text]) > 0");
                table.ForeignKey(
                    name: "FK_Observations_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Observations_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Observations_Photos_PhotoId",
                    column: x => x.PhotoId,
                    principalTable: "Photos",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "ObservationChildren",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ObservationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ObservationChildren", x => x.Id);
                table.ForeignKey(
                    name: "FK_ObservationChildren_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ObservationChildren_Observations_OrganisationId_ObservationId",
                    columns: x => new { x.OrganisationId, x.ObservationId },
                    principalTable: "Observations",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ObservationChildren_ChildId",
            table: "ObservationChildren",
            column: "ChildId");

        migrationBuilder.CreateIndex(
            name: "IX_ObservationChildren_ObservationId_ChildId",
            table: "ObservationChildren",
            columns: new[] { "ObservationId", "ChildId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ObservationChildren_OrganisationId_ChildId",
            table: "ObservationChildren",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_ObservationChildren_OrganisationId_ObservationId",
            table: "ObservationChildren",
            columns: new[] { "OrganisationId", "ObservationId" });

        migrationBuilder.CreateIndex(
            name: "IX_Observations_CentreId_ObservedOn",
            table: "Observations",
            columns: new[] { "CentreId", "ObservedOn" });

        migrationBuilder.CreateIndex(
            name: "IX_Observations_OrganisationId_CentreId",
            table: "Observations",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_Observations_PhotoId",
            table: "Observations",
            column: "PhotoId");

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Observations],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Observations] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Observations] AFTER UPDATE;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ObservationChildren],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ObservationChildren] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ObservationChildren] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[ObservationChildren],
                DROP BLOCK PREDICATE ON [dbo].[ObservationChildren] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ObservationChildren] AFTER UPDATE;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[Observations],
                DROP BLOCK PREDICATE ON [dbo].[Observations] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[Observations] AFTER UPDATE;
            """);

        migrationBuilder.DropTable(
            name: "ObservationChildren");

        migrationBuilder.DropTable(
            name: "Observations");
    }
}
