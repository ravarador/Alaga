using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261206173416_InquiryLanguage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Language",
            table: "Inquiries",
            type: "nvarchar(2)",
            maxLength: 2,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Inquiries_Language",
            table: "Inquiries",
            sql: "[Language] IN ('en', 'fr')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Inquiries_Language",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "Language",
            table: "Inquiries");
    }
}
