using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.5, task 6: the director's yearly analysis of a centre's serious occurrences, kept in
/// versions never changed or deleted, in the tenant policy.
/// </summary>
public partial class _20261206105553_SeriousOccurrenceAnalyses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SeriousOccurrenceAnalyses",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Year = table.Column<int>(type: "int", nullable: false),
                Patterns = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                Actions = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                PreparedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PreparedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeriousOccurrenceAnalyses", x => x.Id);
                table.CheckConstraint("CK_SeriousOccurrenceAnalyses_Actions", "LEN([Actions]) > 0");
                table.CheckConstraint("CK_SeriousOccurrenceAnalyses_Patterns", "LEN([Patterns]) > 0");
                table.CheckConstraint("CK_SeriousOccurrenceAnalyses_PreparedByName", "LEN([PreparedByName]) > 0");
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceAnalyses_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeriousOccurrenceAnalyses_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrenceAnalyses_CentreId_Year_PreparedAtUtc",
            table: "SeriousOccurrenceAnalyses",
            columns: new[] { "CentreId", "Year", "PreparedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_SeriousOccurrenceAnalyses_OrganisationId_CentreId",
            table: "SeriousOccurrenceAnalyses",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_SeriousOccurrenceAnalyses_Stays] ON [dbo].[SeriousOccurrenceAnalyses]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A serious occurrence analysis can''t be changed or deleted; save a new one.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceAnalyses],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceAnalyses] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SeriousOccurrenceAnalyses] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[SeriousOccurrenceAnalyses],
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrenceAnalyses] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[SeriousOccurrenceAnalyses] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_SeriousOccurrenceAnalyses_Stays];");

        migrationBuilder.DropTable(
            name: "SeriousOccurrenceAnalyses");
    }
}
