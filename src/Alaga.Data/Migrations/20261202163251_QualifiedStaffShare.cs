using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 0.3, task 4 (audit H2): Schedule 1's qualified-staff column is a share of all
    /// staff ("1 of 3"), not a qualified-to-unqualified ratio ("1:3"). The stored numbers were
    /// already right; only the second column's meaning was wrong, so this renames it and the
    /// 2015 rule pack's values stay as they are.
    /// </summary>
    public partial class QualifiedStaffShare : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "NonQualifiedStaff",
                table: "RatioRules",
                newName: "QualifiedStaffOf");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "QualifiedStaffOf",
                table: "RatioRules",
                newName: "NonQualifiedStaff");
        }
    }
}
