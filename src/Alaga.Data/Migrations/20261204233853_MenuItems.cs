using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.3, task 3: a centre's menu, one row per day and meal. The table joins the
    /// tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class MenuItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MenuItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Meal = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Food = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MenuItems", x => x.Id);
                    table.CheckConstraint("CK_MenuItems_Food", "LEN([Food]) > 0");
                    table.ForeignKey(
                        name: "FK_MenuItems_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MenuItems_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MenuItems_CentreId_Date_Meal",
                table: "MenuItems",
                columns: new[] { "CentreId", "Date", "Meal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MenuItems_OrganisationId_CentreId",
                table: "MenuItems",
                columns: new[] { "OrganisationId", "CentreId" });

            // The new table joins the tenant policy (see RowLevelSecurity), so the database itself
            // keeps each organisation's menus apart.
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MenuItems],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MenuItems] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MenuItems] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[MenuItems],
                    DROP BLOCK PREDICATE ON [dbo].[MenuItems] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[MenuItems] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "MenuItems");
        }
    }
}
