using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.3, task 4: a centre's daily report send time, and a row for each report sent.
    /// The new table joins the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class ReportSending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<TimeOnly>(
                name: "ReportSendTime",
                table: "Centres",
                type: "time",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ReportSends",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsScheduled = table.Column<bool>(type: "bit", nullable: false),
                    SentByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EntryCount = table.Column<int>(type: "int", nullable: false),
                    EmailCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportSends", x => x.Id);
                    table.CheckConstraint("CK_ReportSends_Who", "([IsScheduled] = 1 AND [SentByUserId] IS NULL) OR [IsScheduled] = 0");
                    table.ForeignKey(
                        name: "FK_ReportSends_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportSends_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportSends_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportSends_CentreId_Date",
                table: "ReportSends",
                columns: new[] { "CentreId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportSends_ChildId_Date",
                table: "ReportSends",
                columns: new[] { "ChildId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportSends_OrganisationId_CentreId",
                table: "ReportSends",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportSends_OrganisationId_ChildId",
                table: "ReportSends",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportSends],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportSends] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportSends] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[ReportSends],
                    DROP BLOCK PREDICATE ON [dbo].[ReportSends] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[ReportSends] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "ReportSends");

            migrationBuilder.DropColumn(
                name: "ReportSendTime",
                table: "Centres");
        }
    }
}
