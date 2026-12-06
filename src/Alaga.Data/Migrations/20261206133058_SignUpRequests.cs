using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261206133058_SignUpRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SignUpRequests",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                OwnerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                LinkHash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UsedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CreatedOrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignUpRequests", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SignUpRequests_Email",
            table: "SignUpRequests",
            column: "Email");

        migrationBuilder.CreateIndex(
            name: "IX_SignUpRequests_LinkHash",
            table: "SignUpRequests",
            column: "LinkHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SignUpRequests_RequestedAtUtc",
            table: "SignUpRequests",
            column: "RequestedAtUtc");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SignUpRequests");
    }
}
