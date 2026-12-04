using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.2, task 8: where the demo clock of a development or staging site stands. One row
    /// at most, belonging to no organisation, so it isn't tenant data and has no row-level security
    /// policy. Production has the empty table and never reads it.
    /// </summary>
    public partial class DemoClock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DemoClock",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    SetAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ShowedUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SetBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DemoClock", x => x.Id);
                    table.CheckConstraint("CK_DemoClock_SingleRow", "[Id] = 1");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DemoClock");
        }
    }
}
