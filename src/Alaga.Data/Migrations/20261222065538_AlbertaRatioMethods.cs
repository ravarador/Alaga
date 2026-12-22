using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261222065538_AlbertaRatioMethods : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AdultsMustBeStaff",
            table: "RulePacks",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "InfantsApartEndsAt",
            table: "RulePacks",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "InfantsApartFrom",
            table: "RulePacks",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "InfantsApartStartsAt",
            table: "RulePacks",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReducedRatios",
            table: "RulePacks",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "SupervisorAllDayBelow",
            table: "RulePacks",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "SupervisorHalfDayBelow",
            table: "RulePacks",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "MixedAges",
            table: "RatioRules",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<bool>(
            name: "ParentVolunteersCount",
            table: "RatioRules",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "SupervisorAlwaysCounts",
            table: "RatioRules",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000101"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "OwnWithApproval", true, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000102"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "OwnWithApproval", true, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000103"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "OwnWithApproval", true, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000104"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "OwnWithApproval", true, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000105"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "OwnWithApproval", true, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000106"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "OwnWithApproval", true, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000201"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Majority", false, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000202"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Majority", false, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000203"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Majority", false, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000204"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Majority", false, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000205"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Majority", false, false });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000206"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Majority", false, true });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000207"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Youngest", true, true });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000208"),
            columns: new[] { "MixedAges", "ParentVolunteersCount", "SupervisorAlwaysCounts" },
            values: new object[] { "Youngest", true, true });

        migrationBuilder.UpdateData(
            table: "RulePacks",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"),
            columns: new[] { "AdultsMustBeStaff", "InfantsApartEndsAt", "InfantsApartFrom", "InfantsApartStartsAt", "ReducedRatios", "SupervisorAllDayBelow", "SupervisorHalfDayBelow" },
            values: new object[] { false, null, null, null, "ArrivalDepartureAndRest", 5, 7 });

        migrationBuilder.UpdateData(
            table: "RulePacks",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"),
            columns: new[] { "AdultsMustBeStaff", "InfantsApartEndsAt", "InfantsApartFrom", "InfantsApartStartsAt", "ReducedRatios", "SupervisorAllDayBelow", "SupervisorHalfDayBelow" },
            values: new object[] { true, new TimeOnly(16, 30, 0), 3, new TimeOnly(8, 30, 0), "RestOnly", 7, 7 });

        migrationBuilder.AddCheckConstraint(
            name: "CK_RulePacks_InfantsApart",
            table: "RulePacks",
            sql: "([InfantsApartFrom] IS NULL AND [InfantsApartStartsAt] IS NULL AND [InfantsApartEndsAt] IS NULL) OR ([InfantsApartFrom] IS NOT NULL AND [InfantsApartStartsAt] IS NOT NULL AND [InfantsApartEndsAt] IS NOT NULL AND [InfantsApartFrom] > 0 AND [InfantsApartEndsAt] > [InfantsApartStartsAt])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RulePacks_Supervisor",
            table: "RulePacks",
            sql: "[SupervisorAllDayBelow] > 0 AND [SupervisorHalfDayBelow] >= [SupervisorAllDayBelow]");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_RulePacks_InfantsApart",
            table: "RulePacks");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RulePacks_Supervisor",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "AdultsMustBeStaff",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "InfantsApartEndsAt",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "InfantsApartFrom",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "InfantsApartStartsAt",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "ReducedRatios",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "SupervisorAllDayBelow",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "SupervisorHalfDayBelow",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "MixedAges",
            table: "RatioRules");

        migrationBuilder.DropColumn(
            name: "ParentVolunteersCount",
            table: "RatioRules");

        migrationBuilder.DropColumn(
            name: "SupervisorAlwaysCounts",
            table: "RatioRules");
    }
}
