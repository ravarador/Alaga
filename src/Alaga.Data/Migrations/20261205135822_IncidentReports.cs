using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.6, task 1: incident reports, logged on the tablet and corrected by a director
    /// until the family signs. Incidents joins the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class IncidentReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Incidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    WhatHappened = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Injury = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    FirstAid = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    WhoWasTold = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedByStaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CorrectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CorrectedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Incidents", x => x.Id);
                    table.UniqueConstraint("AK_Incidents_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                    table.CheckConstraint("CK_Incidents_FirstAid", "[Injury] IS NULL OR [FirstAid] IS NOT NULL");
                    table.CheckConstraint("CK_Incidents_Location", "LEN([Location]) > 0");
                    table.CheckConstraint("CK_Incidents_WhatHappened", "LEN([WhatHappened]) > 0");
                    table.ForeignKey(
                        name: "FK_Incidents_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Incidents_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Incidents_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_CentreId_OccurredAtUtc",
                table: "Incidents",
                columns: new[] { "CentreId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_ChildId_OccurredAtUtc",
                table: "Incidents",
                columns: new[] { "ChildId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_OrganisationId_CentreId",
                table: "Incidents",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_OrganisationId_ChildId",
                table: "Incidents",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Incidents],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Incidents] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Incidents] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[Incidents],
                    DROP BLOCK PREDICATE ON [dbo].[Incidents] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[Incidents] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "Incidents");
        }
    }
}
