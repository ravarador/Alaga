using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261222074246_AlbertaStaffRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_StaffCredentials_ExpiresOn",
            table: "StaffCredentials");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PlannedActivities_Foundations",
            table: "PlannedActivities");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Observations_Foundations",
            table: "Observations");

        migrationBuilder.AddColumn<bool>(
            name: "StandsInForSupervisor",
            table: "Staff",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateOnly>(
            name: "TurnsEighteenOn",
            table: "Staff",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "OnDutyRules",
            table: "RulePacks",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "QualifiedEndsAt",
            table: "RatioRules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "QualifiedStartsAt",
            table: "RatioRules",
            type: "time",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000101"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000102"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000103"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000104"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000105"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000106"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000201"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { new TimeOnly(16, 30, 0), new TimeOnly(8, 30, 0) });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000202"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { new TimeOnly(16, 30, 0), new TimeOnly(8, 30, 0) });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000203"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { new TimeOnly(16, 30, 0), new TimeOnly(8, 30, 0) });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000204"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { new TimeOnly(16, 30, 0), new TimeOnly(8, 30, 0) });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000205"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { new TimeOnly(16, 30, 0), new TimeOnly(8, 30, 0) });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000206"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000207"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RatioRules",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-000000000208"),
            columns: new[] { "QualifiedEndsAt", "QualifiedStartsAt" },
            values: new object[] { null, null });

        migrationBuilder.UpdateData(
            table: "RulePacks",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-201508310000"),
            column: "OnDutyRules",
            value: false);

        migrationBuilder.UpdateData(
            table: "RulePacks",
            keyColumn: "Id",
            keyValue: new Guid("7a1c3f0e-5b2d-4e61-9f0a-202102010000"),
            column: "OnDutyRules",
            value: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_StaffCredentials_ExpiresOn",
            table: "StaffCredentials",
            sql: "([Kind] IN ('EceRegistration', 'FirstAid') AND [ExpiresOn] IS NOT NULL AND [ExpiresOn] > [IssuedOn]) OR ([Kind] IN ('VulnerableSectorCheck', 'OffenceDeclaration') AND [ExpiresOn] IS NULL) OR ([Kind] = 'EceCertificate' AND ([ExpiresOn] IS NULL OR [ExpiresOn] > [IssuedOn]))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_RatioRules_QualifiedHours",
            table: "RatioRules",
            sql: "([QualifiedStartsAt] IS NULL AND [QualifiedEndsAt] IS NULL) OR ([QualifiedStartsAt] IS NOT NULL AND [QualifiedEndsAt] IS NOT NULL AND [QualifiedStartsAt] < [QualifiedEndsAt])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PlannedActivities_Foundations",
            table: "PlannedActivities",
            sql: "[Foundations] BETWEEN 0 AND 127");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Observations_Foundations",
            table: "Observations",
            sql: "[Foundations] BETWEEN 0 AND 127");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_StaffCredentials_ExpiresOn",
            table: "StaffCredentials");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RatioRules_QualifiedHours",
            table: "RatioRules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PlannedActivities_Foundations",
            table: "PlannedActivities");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Observations_Foundations",
            table: "Observations");

        migrationBuilder.DropColumn(
            name: "StandsInForSupervisor",
            table: "Staff");

        migrationBuilder.DropColumn(
            name: "TurnsEighteenOn",
            table: "Staff");

        migrationBuilder.DropColumn(
            name: "OnDutyRules",
            table: "RulePacks");

        migrationBuilder.DropColumn(
            name: "QualifiedEndsAt",
            table: "RatioRules");

        migrationBuilder.DropColumn(
            name: "QualifiedStartsAt",
            table: "RatioRules");

        migrationBuilder.AddCheckConstraint(
            name: "CK_StaffCredentials_ExpiresOn",
            table: "StaffCredentials",
            sql: "([Kind] IN ('EceRegistration', 'FirstAid') AND [ExpiresOn] IS NOT NULL AND [ExpiresOn] > [IssuedOn]) OR ([Kind] IN ('VulnerableSectorCheck', 'OffenceDeclaration') AND [ExpiresOn] IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PlannedActivities_Foundations",
            table: "PlannedActivities",
            sql: "[Foundations] BETWEEN 0 AND 15");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Observations_Foundations",
            table: "Observations",
            sql: "[Foundations] BETWEEN 1 AND 15");
    }
}
