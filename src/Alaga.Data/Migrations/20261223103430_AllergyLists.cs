using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 10: when a centre put up its list of allergies and food restrictions. The table
/// joins the tenant policy (see RowLevelSecurity); a row is never changed or deleted.
/// </summary>
public partial class _20261223103430_AllergyLists : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AllergyListPostings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PostedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PostedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Children = table.Column<int>(type: "int", nullable: false),
                Fingerprint = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AllergyListPostings", x => x.Id);
                table.CheckConstraint("CK_AllergyListPostings_Children", "[Children] >= 0");
                table.ForeignKey(
                    name: "FK_AllergyListPostings_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AllergyListPostings_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AllergyListPostings_CentreId_PostedAtUtc",
            table: "AllergyListPostings",
            columns: new[] { "CentreId", "PostedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_AllergyListPostings_OrganisationId_CentreId",
            table: "AllergyListPostings",
            columns: new[] { "OrganisationId", "CentreId" });

        // They show when the list on the wall was replaced, and by whom.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_AllergyListPostings_Stays] ON [dbo].[AllergyListPostings]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'When an allergy list was put up can''t be changed or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AllergyListPostings],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AllergyListPostings] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AllergyListPostings] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[AllergyListPostings],
                DROP BLOCK PREDICATE ON [dbo].[AllergyListPostings] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[AllergyListPostings] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_AllergyListPostings_Stays];");

        migrationBuilder.DropTable(
            name: "AllergyListPostings");
    }
}
