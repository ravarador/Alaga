using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261222084002_InquiryProgram : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Program",
            table: "Inquiries",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Inquiries_Program",
            table: "Inquiries",
            sql: "[Program] IN ('DayCare', 'OutOfSchoolCare', 'PreschoolCare')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Inquiries_Program",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "Program",
            table: "Inquiries");
    }
}
