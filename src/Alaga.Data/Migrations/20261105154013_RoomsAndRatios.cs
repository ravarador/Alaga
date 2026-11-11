using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Alaga.Data.Migrations
{
    /// <inheritdoc />
    public partial class RoomsAndRatios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Province",
                table: "Centres",
                type: "nchar(2)",
                fixedLength: true,
                maxLength: 2,
                nullable: false,
                defaultValue: "ON");

            migrationBuilder.CreateTable(
                name: "Rooms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AgeGroup = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LicensedCapacity = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rooms", x => x.Id);
                    table.CheckConstraint("CK_Rooms_LicensedCapacity", "[LicensedCapacity] > 0");
                    table.ForeignKey(
                        name: "FK_Rooms_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Rooms_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RulePacks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Province = table.Column<string>(type: "nchar(2)", fixedLength: true, maxLength: 2, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Source = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RulePacks", x => x.Id);
                    table.CheckConstraint("CK_RulePacks_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                });

            migrationBuilder.CreateTable(
                name: "RatioRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RulePackId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgeGroup = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    MinAgeMonths = table.Column<int>(type: "int", nullable: false),
                    MaxAgeMonths = table.Column<int>(type: "int", nullable: false),
                    Staff = table.Column<int>(type: "int", nullable: false),
                    Children = table.Column<int>(type: "int", nullable: false),
                    MaxGroupSize = table.Column<int>(type: "int", nullable: false),
                    QualifiedStaff = table.Column<int>(type: "int", nullable: false),
                    NonQualifiedStaff = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RatioRules", x => x.Id);
                    table.CheckConstraint("CK_RatioRules_Ages", "[MaxAgeMonths] > [MinAgeMonths]");
                    table.CheckConstraint("CK_RatioRules_MaxGroupSize", "[MaxGroupSize] > 0");
                    table.CheckConstraint("CK_RatioRules_Ratio", "[Staff] > 0 AND [Children] > 0");
                    table.ForeignKey(
                        name: "FK_RatioRules_RulePacks_RulePackId",
                        column: x => x.RulePackId,
                        principalTable: "RulePacks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "RulePacks",
                columns: new[] { "Id", "EffectiveFrom", "EffectiveTo", "Name", "Province", "Source" },
                values: new object[] { new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"), new DateOnly(2015, 8, 31), null, "Ontario O. Reg. 137/15, Schedule 1", "ON", "https://www.ontario.ca/laws/regulation/150137" });

            migrationBuilder.InsertData(
                table: "RatioRules",
                columns: new[] { "Id", "AgeGroup", "Children", "MaxAgeMonths", "MaxGroupSize", "MinAgeMonths", "NonQualifiedStaff", "QualifiedStaff", "RulePackId", "Staff" },
                values: new object[,]
                {
                    { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000101"), "Infant", 10, 18, 10, 0, 3, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"), 3 },
                    { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000102"), "Toddler", 5, 30, 15, 18, 3, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"), 1 },
                    { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000103"), "Preschool", 8, 72, 24, 30, 3, 2, new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"), 1 },
                    { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000104"), "Kindergarten", 13, 84, 26, 44, 2, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"), 1 },
                    { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000105"), "PrimaryJuniorSchoolAge", 15, 156, 30, 68, 2, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"), 1 },
                    { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000106"), "JuniorSchoolAge", 20, 156, 20, 108, 1, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"), 1 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_RatioRules_RulePackId_AgeGroup",
                table: "RatioRules",
                columns: new[] { "RulePackId", "AgeGroup" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Rooms_CentreId_Name",
                table: "Rooms",
                columns: new[] { "CentreId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Rooms_OrganisationId_CentreId",
                table: "Rooms",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_RulePacks_Province_EffectiveFrom",
                table: "RulePacks",
                columns: new[] { "Province", "EffectiveFrom" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RatioRules");

            migrationBuilder.DropTable(
                name: "Rooms");

            migrationBuilder.DropTable(
                name: "RulePacks");

            migrationBuilder.DropColumn(
                name: "Province",
                table: "Centres");
        }
    }
}
