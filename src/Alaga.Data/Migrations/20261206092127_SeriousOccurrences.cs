using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.5, task 1: serious occurrences (O. Reg. 137/15, s. 38) and the steps taken about
/// each (the report to the ministry, the children's aid society, the families, the posting,
/// updates), never changed or deleted, in the tenant policy.
/// </summary>
public partial class _20261206092127_SeriousOccurrences : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SeriousOccurrences",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Category = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Subcategory = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                AwareAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                WhatHappened = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                ActionTaken = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                StartedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeriousOccurrences", x => x.Id);
                table.UniqueConstraint("AK_SeriousOccurrences_CentreId_Id", x => new { x.CentreId, x.Id });
                table.CheckConstraint("CK_SeriousOccurrences_Aware", "[AwareAtUtc] >= [OccurredAtUtc]");
                table.CheckConstraint("CK_SeriousOccurrences_StartedByName", "LEN([StartedByName]) > 0");
                table.CheckConstraint("CK_SeriousOccurrences_WhatHappened", "LEN([WhatHappened]) > 0");
                table.ForeignKey(
                    name: "FK_SeriousOccurrences_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeriousOccurrences_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SeriousOccurrenceSteps",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SeriousOccurrenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                DoneAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeriousOccurrenceSteps", x => x.Id);
                table.CheckConstraint("CK_SeriousOccurrenceSteps_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceSteps_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceSteps_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceSteps_SeriousOccurrences_CentreId_SeriousOccurrenceId",
                    columns: x => new { x.CentreId, x.SeriousOccurrenceId },
                    principalTable: "SeriousOccurrences",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrences_CentreId_AwareAtUtc",
            table: "SeriousOccurrences",
            columns: new[] { "CentreId", "AwareAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrences_OrganisationId_CentreId",
            table: "SeriousOccurrences",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrenceSteps_CentreId_SeriousOccurrenceId",
            table: "SeriousOccurrenceSteps",
            columns: new[] { "CentreId", "SeriousOccurrenceId" });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrenceSteps_OrganisationId_CentreId",
            table: "SeriousOccurrenceSteps",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrenceSteps_SeriousOccurrenceId_Kind",
            table: "SeriousOccurrenceSteps",
            columns: new[] { "SeriousOccurrenceId", "Kind" },
            unique: true,
            filter: "[Kind] <> 'Update'");

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_SeriousOccurrences_Stays] ON [dbo].[SeriousOccurrences]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A serious occurrence can''t be changed or deleted; add an update.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_SeriousOccurrenceSteps_Stays] ON [dbo].[SeriousOccurrenceSteps]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A serious occurrence step can''t be changed or deleted; add an update.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrences],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrences] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrences] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceSteps],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceSteps] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceSteps] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[SeriousOccurrences],
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrences] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrences] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[SeriousOccurrenceSteps],
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrenceSteps] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrenceSteps] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_SeriousOccurrenceSteps_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_SeriousOccurrences_Stays];");

        migrationBuilder.DropTable(
            name: "SeriousOccurrenceSteps");

        migrationBuilder.DropTable(
            name: "SeriousOccurrences");
    }
}
