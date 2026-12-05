using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261205220307_TabletPushIds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PushId",
            table: "ClassroomTablets",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "PushIdUpdatedAtUtc",
            table: "ClassroomTablets",
            type: "datetimeoffset",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PushId",
            table: "ClassroomTablets");

        migrationBuilder.DropColumn(
            name: "PushIdUpdatedAtUtc",
            table: "ClassroomTablets");
    }
}
