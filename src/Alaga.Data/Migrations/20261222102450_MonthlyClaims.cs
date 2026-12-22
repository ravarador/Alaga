using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Alberta plan, task 11: what a centre needs for the province's monthly claim beside its check-ins
/// and time clock. Educators' wages and hours added by hand, neither ever changed; and the claims
/// sent, with what they said. All three join the tenant policy. A centre that sends no claim can turn
/// its reminders off.
/// </summary>
public partial class _20261222102450_MonthlyClaims : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "ClaimRemindersOff",
            table: "Centres",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "ClaimHours",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Month = table.Column<DateOnly>(type: "date", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Minutes = table.Column<int>(type: "int", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TakenBackAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TakenBackByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ClaimHours", x => x.Id);
                table.CheckConstraint("CK_ClaimHours_Minutes", "[Minutes] <> 0 AND [Minutes] BETWEEN -44640 AND 44640");
                table.CheckConstraint("CK_ClaimHours_Month", "DAY([Month]) = 1");
                table.CheckConstraint("CK_ClaimHours_Reason", "LEN([Reason]) > 0");
                table.CheckConstraint("CK_ClaimHours_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_ClaimHours_TakenBack", "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
                table.CheckConstraint("CK_ClaimHours_Whose", "([Kind] = 'Attendance' AND [ChildId] IS NOT NULL AND [StaffMemberId] IS NULL) OR ([Kind] IN ('Childcare', 'Administrative', 'Vacation') AND [ChildId] IS NULL AND [StaffMemberId] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_ClaimHours_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ClaimHours_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ClaimHours_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ClaimHours_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MonthlyClaims",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Month = table.Column<DateOnly>(type: "date", nullable: false),
                SentOn = table.Column<DateOnly>(type: "date", nullable: false),
                Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Lines = table.Column<string>(type: "nvarchar(max)", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TakenBackAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TakenBackByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MonthlyClaims", x => x.Id);
                table.CheckConstraint("CK_MonthlyClaims_Month", "DAY([Month]) = 1");
                table.CheckConstraint("CK_MonthlyClaims_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_MonthlyClaims_SentOn", "[SentOn] > EOMONTH([Month])");
                table.CheckConstraint("CK_MonthlyClaims_TakenBack", "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
                table.ForeignKey(
                    name: "FK_MonthlyClaims_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MonthlyClaims_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StaffWages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                HourlyRate = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                IsSalaried = table.Column<bool>(type: "bit", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StaffWages", x => x.Id);
                table.CheckConstraint("CK_StaffWages_HourlyRate", "[HourlyRate] > 0 AND [HourlyRate] <= 200");
                table.CheckConstraint("CK_StaffWages_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_StaffWages_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffWages_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ClaimHours_CentreId_Month",
            table: "ClaimHours",
            columns: new[] { "CentreId", "Month" });

        migrationBuilder.CreateIndex(
            name: "IX_ClaimHours_OrganisationId_CentreId",
            table: "ClaimHours",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ClaimHours_OrganisationId_ChildId",
            table: "ClaimHours",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_ClaimHours_OrganisationId_StaffMemberId",
            table: "ClaimHours",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_ClaimHours_StaffMemberId_Month",
            table: "ClaimHours",
            columns: new[] { "StaffMemberId", "Month" });

        migrationBuilder.CreateIndex(
            name: "IX_MonthlyClaims_CentreId_Month",
            table: "MonthlyClaims",
            columns: new[] { "CentreId", "Month" });

        migrationBuilder.CreateIndex(
            name: "IX_MonthlyClaims_OrganisationId_CentreId",
            table: "MonthlyClaims",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffWages_OrganisationId_StaffMemberId",
            table: "StaffWages",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffWages_StaffMemberId_StartsOn",
            table: "StaffWages",
            columns: new[] { "StaffMemberId", "StartsOn" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_StaffWages_Stays] ON [dbo].[StaffWages]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A wage can''t be changed or deleted; record a new one.', 1;
            END;
            """);

        // The only change allowed is taking a row back, once: everything else must stay as it was.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ClaimHours_TakenBackOnce] ON [dbo].[ClaimHours]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'Hours are taken off a claim once: they can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [Month], [Kind], [ChildId], [StaffMemberId], [Minutes], [Reason], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [Month], [Kind], [ChildId], [StaffMemberId], [Minutes], [Reason], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'Hours added to a claim can''t be changed or deleted, only taken back.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_MonthlyClaims_TakenBackOnce] ON [dbo].[MonthlyClaims]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'A sent claim is taken back once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [Month], [SentOn], [Reference], [Lines], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [Month], [SentOn], [Reference], [Lines], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'A sent claim can''t be changed or deleted, only taken back.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffWages],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffWages] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffWages] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ClaimHours],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ClaimHours] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ClaimHours] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MonthlyClaims],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MonthlyClaims] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MonthlyClaims] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[StaffWages],
                DROP BLOCK PREDICATE ON [dbo].[StaffWages] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[StaffWages] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[ClaimHours],
                DROP BLOCK PREDICATE ON [dbo].[ClaimHours] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ClaimHours] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[MonthlyClaims],
                DROP BLOCK PREDICATE ON [dbo].[MonthlyClaims] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[MonthlyClaims] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_MonthlyClaims_TakenBackOnce];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ClaimHours_TakenBackOnce];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_StaffWages_Stays];");

        migrationBuilder.DropTable(
            name: "ClaimHours");

        migrationBuilder.DropTable(
            name: "MonthlyClaims");

        migrationBuilder.DropTable(
            name: "StaffWages");

        migrationBuilder.DropColumn(
            name: "ClaimRemindersOff",
            table: "Centres");
    }
}
