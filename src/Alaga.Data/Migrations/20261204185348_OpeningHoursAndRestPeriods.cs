using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <inheritdoc />
    public partial class OpeningHoursAndRestPeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RestPeriodMinutes",
                table: "Rooms",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "RestPeriodStartsAt",
                table: "Rooms",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ClosesAt",
                table: "Centres",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsOpen24Hours",
                table: "Centres",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "OpensAt",
                table: "Centres",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TimeZoneId",
                table: "Centres",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "America/Toronto");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RestPeriodMinutes",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "RestPeriodStartsAt",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "ClosesAt",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "IsOpen24Hours",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "OpensAt",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "TimeZoneId",
                table: "Centres");
        }
    }
}
