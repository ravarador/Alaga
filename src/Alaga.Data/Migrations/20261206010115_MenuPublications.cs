using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.6, task 1: a centre's menu for a month, published to its families. The table joins
/// the tenant policy (see RowLevelSecurity); a publication is never changed or deleted.
/// </summary>
public partial class _20261206010115_MenuPublications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MenuPublications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Month = table.Column<DateOnly>(type: "date", nullable: false),
                PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PublishedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MenuPublications", x => x.Id);
                table.CheckConstraint("CK_MenuPublications_Month", "DAY([Month]) = 1");
                table.ForeignKey(
                    name: "FK_MenuPublications_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MenuPublications_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MenuPublications_CentreId_Month",
            table: "MenuPublications",
            columns: new[] { "CentreId", "Month" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MenuPublications_OrganisationId_CentreId",
            table: "MenuPublications",
            columns: new[] { "OrganisationId", "CentreId" });

        // A month published to families stays published, with who did it and when.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_MenuPublications_Stays] ON [dbo].[MenuPublications]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'A published menu month can''t be changed or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MenuPublications],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MenuPublications] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MenuPublications] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[MenuPublications],
                DROP BLOCK PREDICATE ON [dbo].[MenuPublications] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[MenuPublications] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_MenuPublications_Stays];");

        migrationBuilder.DropTable(
            name: "MenuPublications");
    }
}
