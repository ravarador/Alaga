using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Alberta plan, task 9: the incidents an Alberta centre must report (Alta. Reg. 143/2008,
/// Schedule 1, s. 7) and the steps taken about each (the report, the parents, the police, the
/// safety plan, updates), never changed or deleted, in the tenant policy.
/// </summary>
public partial class _20261222091705_ReportableIncidents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReportableIncidents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                PoliceInvolved = table.Column<bool>(type: "bit", nullable: false),
                DisruptedCare = table.Column<bool>(type: "bit", nullable: false),
                OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                AwareAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                WhatHappened = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                ActionTaken = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                StartedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportableIncidents", x => x.Id);
                table.UniqueConstraint("AK_ReportableIncidents_CentreId_Id", x => new { x.CentreId, x.Id });
                table.CheckConstraint("CK_ReportableIncidents_ActionTaken", "LEN([ActionTaken]) > 0");
                table.CheckConstraint("CK_ReportableIncidents_Aware", "[AwareAtUtc] >= [OccurredAtUtc]");
                table.CheckConstraint("CK_ReportableIncidents_StartedByName", "LEN([StartedByName]) > 0");
                table.CheckConstraint("CK_ReportableIncidents_WhatHappened", "LEN([WhatHappened]) > 0");
                table.ForeignKey(
                    name: "FK_ReportableIncidents_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReportableIncidents_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ReportableIncidentSteps",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ReportableIncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                NotNeeded = table.Column<bool>(type: "bit", nullable: false),
                DoneAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportableIncidentSteps", x => x.Id);
                table.CheckConstraint("CK_ReportableIncidentSteps_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_ReportableIncidentSteps_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReportableIncidentSteps_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReportableIncidentSteps_ReportableIncidents_CentreId_ReportableIncidentId",
                    columns: x => new { x.CentreId, x.ReportableIncidentId },
                    principalTable: "ReportableIncidents",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReportableIncidents_CentreId_AwareAtUtc",
            table: "ReportableIncidents",
            columns: new[] { "CentreId", "AwareAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ReportableIncidents_OrganisationId_CentreId",
            table: "ReportableIncidents",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ReportableIncidentSteps_CentreId_ReportableIncidentId",
            table: "ReportableIncidentSteps",
            columns: new[] { "CentreId", "ReportableIncidentId" });

        migrationBuilder.CreateIndex(
            name: "IX_ReportableIncidentSteps_OrganisationId_CentreId",
            table: "ReportableIncidentSteps",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ReportableIncidentSteps_ReportableIncidentId_Kind_NotNeeded",
            table: "ReportableIncidentSteps",
            columns: new[] { "ReportableIncidentId", "Kind", "NotNeeded" },
            unique: true,
            filter: "[Kind] <> 'Update'");

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ReportableIncidents_Stays] ON [dbo].[ReportableIncidents]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A reportable incident can''t be changed or deleted; add an update.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ReportableIncidentSteps_Stays] ON [dbo].[ReportableIncidentSteps]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A reportable incident step can''t be changed or deleted; add an update.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportableIncidents],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportableIncidents] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportableIncidents] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportableIncidentSteps],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportableIncidentSteps] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportableIncidentSteps] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[ReportableIncidents],
                DROP BLOCK PREDICATE ON [dbo].[ReportableIncidents] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ReportableIncidents] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[ReportableIncidentSteps],
                DROP BLOCK PREDICATE ON [dbo].[ReportableIncidentSteps] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ReportableIncidentSteps] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ReportableIncidentSteps_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ReportableIncidents_Stays];");

        migrationBuilder.DropTable(
            name: "ReportableIncidentSteps");

        migrationBuilder.DropTable(
            name: "ReportableIncidents");
    }
}
