using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.5, task 2: the summaries of serious occurrences for posting at the centre
/// (O. Reg. 137/15, s. 38(1)(c)), never changed or deleted, in the tenant policy.
/// </summary>
public partial class _20261206095212_SeriousOccurrenceNotices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SeriousOccurrenceNotices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SeriousOccurrenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Summary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                ActionTaken = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                PreparedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PreparedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeriousOccurrenceNotices", x => x.Id);
                table.CheckConstraint("CK_SeriousOccurrenceNotices_ActionTaken", "LEN([ActionTaken]) > 0");
                table.CheckConstraint("CK_SeriousOccurrenceNotices_PreparedByName", "LEN([PreparedByName]) > 0");
                table.CheckConstraint("CK_SeriousOccurrenceNotices_Summary", "LEN([Summary]) > 0");
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceNotices_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceNotices_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceNotices_SeriousOccurrences_CentreId_SeriousOccurrenceId",
                    columns: x => new { x.CentreId, x.SeriousOccurrenceId },
                    principalTable: "SeriousOccurrences",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrenceNotices_CentreId_SeriousOccurrenceId",
            table: "SeriousOccurrenceNotices",
            columns: new[] { "CentreId", "SeriousOccurrenceId" });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrenceNotices_OrganisationId_CentreId",
            table: "SeriousOccurrenceNotices",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_SeriousOccurrenceNotices_Stays] ON [dbo].[SeriousOccurrenceNotices]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A posting notice can''t be changed or deleted; prepare a new one.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceNotices],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceNotices] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceNotices] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[SeriousOccurrenceNotices],
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrenceNotices] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrenceNotices] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_SeriousOccurrenceNotices_Stays];");

        migrationBuilder.DropTable(
            name: "SeriousOccurrenceNotices");
    }
}
