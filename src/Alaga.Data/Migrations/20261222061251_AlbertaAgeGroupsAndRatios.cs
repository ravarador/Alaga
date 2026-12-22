using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261222061251_AlbertaAgeGroupsAndRatios : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_RulePacks_TwoAdults",
            table: "RulePacks");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RatioRules_MaxGroupSize",
            table: "RatioRules");

        migrationBuilder.AlterColumn<int>(
            name: "TwoAdultsFromInfants",
            table: "RulePacks",
            type: "int",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "int");

        migrationBuilder.AlterColumn<int>(
            name: "MaxGroupSize",
            table: "RatioRules",
            type: "int",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "int");

        migrationBuilder.InsertData(
            table: "RulePacks",
            columns: new[] { "Id", "EffectiveFrom", "EffectiveTo", "FamilyMaxChildren", "FamilyMaxUnder24Months", "FamilyOneStaffMaxChildren", "FamilyOneStaffMaxUnder24Months", "FamilyThreeStaffAboveChildren", "FamilyThreeStaffUnderMonths", "Name", "Province", "Source", "TwoAdultsFromChildren", "TwoAdultsFromInfants" },
            values: new object[] { new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), new DateOnly(2021, 2, 1), null, null, null, null, null, null, null, "Alberta Early Learning and Child Care Regulation, ss. 27 to 28", "AB", "https://kings-printer.alberta.ca/documents/Regs/2008_143.pdf", 7, null });

        migrationBuilder.InsertData(
            table: "RatioRules",
            columns: new[] { "Id", "AgeGroup", "Children", "MaxAgeMonths", "MaxGroupSize", "MinAgeMonths", "MixedAgePercent", "QualifiedStaff", "QualifiedStaffOf", "ReducedChildren", "ReducedStaff", "RulePackId", "Staff" },
            values: new object[,]
            {
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000201"), "InfantUnder12Months", 3, 12, 6, 0, null, 1, 3, 6, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 },
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000202"), "Infant12To18Months", 4, 19, 8, 12, null, 1, 3, 8, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 },
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000203"), "DayCare19MonthsTo2Years", 6, 36, 12, 19, null, 1, 3, 12, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 },
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000204"), "DayCare3Years", 8, 48, 16, 36, null, 1, 3, 16, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 },
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000205"), "DayCare4YearsAndOlder", 10, 84, 20, 48, null, 1, 3, 20, 1, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 },
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000206"), "OutOfSchoolCare", 15, 156, 30, 48, null, 1, 4, null, null, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 },
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000207"), "PreschoolCareUnder3Years", 6, 36, null, 19, null, 1, 4, null, null, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 },
                { new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000208"), "PreschoolCare3YearsAndOlder", 12, 84, null, 36, null, 1, 4, null, null, new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"), 1 }
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_RulePacks_TwoAdults",
            table: "RulePacks",
            sql: "[TwoAdultsFromChildren] > 1 AND ([TwoAdultsFromInfants] IS NULL OR [TwoAdultsFromInfants] > 1)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RatioRules_MaxGroupSize",
            table: "RatioRules",
            sql: "[MaxGroupSize] IS NULL OR [MaxGroupSize] > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_RulePacks_TwoAdults",
            table: "RulePacks");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RatioRules_MaxGroupSize",
            table: "RatioRules");

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000201"));

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000202"));

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000203"));

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000204"));

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000205"));

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000206"));

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000207"));

        migrationBuilder.DeleteData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000208"));

        migrationBuilder.DeleteData(
            table: "RulePacks",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"));

        migrationBuilder.AlterColumn<int>(
            name: "TwoAdultsFromInfants",
            table: "RulePacks",
            type: "int",
            nullable: false,
            defaultValue: 0,
            oldClrType: typeof(int),
            oldType: "int",
            oldNullable: true);

        migrationBuilder.AlterColumn<int>(
            name: "MaxGroupSize",
            table: "RatioRules",
            type: "int",
            nullable: false,
            defaultValue: 0,
            oldClrType: typeof(int),
            oldType: "int",
            oldNullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_RulePacks_TwoAdults",
            table: "RulePacks",
            sql: "[TwoAdultsFromChildren] > 1 AND [TwoAdultsFromInfants] > 1");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RatioRules_MaxGroupSize",
            table: "RatioRules",
            sql: "[MaxGroupSize] > 0");
    }
}
