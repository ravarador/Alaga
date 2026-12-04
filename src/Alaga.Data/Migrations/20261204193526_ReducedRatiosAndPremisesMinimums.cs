using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.2, task 2: the ratio guard's rule-pack data (ratio-spec R5, R6, R8, R9). Adds
    /// each age group's lowest reduced ratio and mixed-age share, and the pack's minimum adults on
    /// the premises and family age group values, and fills them for the 2015 Ontario pack from the
    /// Ministry's licensing manual, Part 3 (UNVERIFIED against the regulation text; see
    /// docs/STATUS.md). These are new columns: no value the pack already held changes.
    /// </summary>
    public partial class ReducedRatiosAndPremisesMinimums : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FamilyMaxChildren",
                table: "RulePacks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FamilyMaxUnder24Months",
                table: "RulePacks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FamilyOneStaffMaxChildren",
                table: "RulePacks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FamilyOneStaffMaxUnder24Months",
                table: "RulePacks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FamilyThreeStaffAboveChildren",
                table: "RulePacks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FamilyThreeStaffUnderMonths",
                table: "RulePacks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TwoAdultsFromChildren",
                table: "RulePacks",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TwoAdultsFromInfants",
                table: "RulePacks",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MixedAgePercent",
                table: "RatioRules",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReducedChildren",
                table: "RatioRules",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReducedStaff",
                table: "RatioRules",
                type: "int",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "RatioRules",
                keyColumn: "Id",
                keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000101"),
                columns: new[] { "MixedAgePercent", "ReducedChildren", "ReducedStaff" },
                values: new object[] { null, null, null });

            migrationBuilder.UpdateData(
                table: "RatioRules",
                keyColumn: "Id",
                keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000102"),
                columns: new[] { "MixedAgePercent", "ReducedChildren", "ReducedStaff" },
                values: new object[] { 20, 8, 1 });

            migrationBuilder.UpdateData(
                table: "RatioRules",
                keyColumn: "Id",
                keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000103"),
                columns: new[] { "MixedAgePercent", "ReducedChildren", "ReducedStaff" },
                values: new object[] { 20, 12, 1 });

            migrationBuilder.UpdateData(
                table: "RatioRules",
                keyColumn: "Id",
                keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000104"),
                columns: new[] { "MixedAgePercent", "ReducedChildren", "ReducedStaff" },
                values: new object[] { 25, 20, 1 });

            migrationBuilder.UpdateData(
                table: "RatioRules",
                keyColumn: "Id",
                keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000105"),
                columns: new[] { "MixedAgePercent", "ReducedChildren", "ReducedStaff" },
                values: new object[] { 25, 23, 1 });

            migrationBuilder.UpdateData(
                table: "RatioRules",
                keyColumn: "Id",
                keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000106"),
                columns: new[] { "MixedAgePercent", "ReducedChildren", "ReducedStaff" },
                values: new object[] { 25, null, null });

            migrationBuilder.UpdateData(
                table: "RulePacks",
                keyColumn: "Id",
                keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"),
                columns: new[] { "FamilyMaxChildren", "FamilyMaxUnder24Months", "FamilyOneStaffMaxChildren", "FamilyOneStaffMaxUnder24Months", "FamilyThreeStaffAboveChildren", "FamilyThreeStaffUnderMonths", "TwoAdultsFromChildren", "TwoAdultsFromInfants" },
                values: new object[] { 15, 6, 6, 3, 10, 12, 6, 4 });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RulePacks_Family",
                table: "RulePacks",
                sql: "([FamilyMaxChildren] IS NULL AND [FamilyMaxUnder24Months] IS NULL AND [FamilyOneStaffMaxChildren] IS NULL AND [FamilyOneStaffMaxUnder24Months] IS NULL AND [FamilyThreeStaffAboveChildren] IS NULL AND [FamilyThreeStaffUnderMonths] IS NULL) OR ([FamilyMaxChildren] IS NOT NULL AND [FamilyMaxUnder24Months] IS NOT NULL AND [FamilyOneStaffMaxChildren] IS NOT NULL AND [FamilyOneStaffMaxUnder24Months] IS NOT NULL AND [FamilyThreeStaffAboveChildren] IS NOT NULL AND [FamilyThreeStaffUnderMonths] IS NOT NULL AND [FamilyMaxChildren] > 0 AND [FamilyMaxUnder24Months] > 0 AND [FamilyOneStaffMaxChildren] > 0 AND [FamilyOneStaffMaxUnder24Months] > 0 AND [FamilyThreeStaffAboveChildren] > 0 AND [FamilyThreeStaffUnderMonths] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RulePacks_TwoAdults",
                table: "RulePacks",
                sql: "[TwoAdultsFromChildren] > 1 AND [TwoAdultsFromInfants] > 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RatioRules_MixedAge",
                table: "RatioRules",
                sql: "[MixedAgePercent] IS NULL OR [MixedAgePercent] BETWEEN 1 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RatioRules_Reduced",
                table: "RatioRules",
                sql: "([ReducedStaff] IS NULL AND [ReducedChildren] IS NULL) OR ([ReducedStaff] IS NOT NULL AND [ReducedChildren] IS NOT NULL AND [ReducedStaff] > 0 AND [ReducedChildren] > 0 AND [ReducedChildren] * [Staff] >= [Children] * [ReducedStaff])");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RulePacks_Family",
                table: "RulePacks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RulePacks_TwoAdults",
                table: "RulePacks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RatioRules_MixedAge",
                table: "RatioRules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RatioRules_Reduced",
                table: "RatioRules");

            migrationBuilder.DropColumn(
                name: "FamilyMaxChildren",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "FamilyMaxUnder24Months",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "FamilyOneStaffMaxChildren",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "FamilyOneStaffMaxUnder24Months",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "FamilyThreeStaffAboveChildren",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "FamilyThreeStaffUnderMonths",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "TwoAdultsFromChildren",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "TwoAdultsFromInfants",
                table: "RulePacks");

            migrationBuilder.DropColumn(
                name: "MixedAgePercent",
                table: "RatioRules");

            migrationBuilder.DropColumn(
                name: "ReducedChildren",
                table: "RatioRules");

            migrationBuilder.DropColumn(
                name: "ReducedStaff",
                table: "RatioRules");
        }
    }
}
