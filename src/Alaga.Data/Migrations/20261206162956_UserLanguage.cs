using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261206162956_UserLanguage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Language",
            table: "AspNetUsers",
            type: "nvarchar(2)",
            maxLength: 2,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_AspNetUsers_Language",
            table: "AspNetUsers",
            sql: "[Language] IN ('en', 'fr')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_AspNetUsers_Language",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "Language",
            table: "AspNetUsers");
    }
}
