using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.3, task 5: a row for each supply alert sent to a family as soon as it was
    /// recorded. The new table joins the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class SupplyAlertSends : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupplyAlertSends",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReportEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmailCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplyAlertSends", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplyAlertSends_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplyAlertSends_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplyAlertSends_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplyAlertSends_ReportEntries_ChildId_ReportEntryId",
                        columns: x => new { x.ChildId, x.ReportEntryId },
                        principalTable: "ReportEntries",
                        principalColumns: new[] { "ChildId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplyAlertSends_ChildId_ReportEntryId",
                table: "SupplyAlertSends",
                columns: new[] { "ChildId", "ReportEntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplyAlertSends_ChildId_SentAtUtc",
                table: "SupplyAlertSends",
                columns: new[] { "ChildId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplyAlertSends_OrganisationId_CentreId",
                table: "SupplyAlertSends",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplyAlertSends_OrganisationId_ChildId",
                table: "SupplyAlertSends",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplyAlertSends_ReportEntryId",
                table: "SupplyAlertSends",
                column: "ReportEntryId",
                unique: true);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SupplyAlertSends],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SupplyAlertSends] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SupplyAlertSends] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[SupplyAlertSends],
                    DROP BLOCK PREDICATE ON [dbo].[SupplyAlertSends] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[SupplyAlertSends] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "SupplyAlertSends");
        }
    }
}
