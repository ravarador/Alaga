using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Alberta plan, tasks 18 and 19, for children who go to school: a parent's permission to leave with
/// nobody from the pickup list, where a child went who left that way, and a second visit a day in the
/// usual week. The new table joins the tenant policy, and its rows are never changed or deleted.
/// </summary>
public partial class _20261223020823_SchoolAgeCare : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<TimeOnly>(
            name: "FridayLeavesAgain",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "FridayReturns",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "MondayLeavesAgain",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "MondayReturns",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "SaturdayLeavesAgain",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "SaturdayReturns",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "SundayLeavesAgain",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "SundayReturns",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "ThursdayLeavesAgain",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "ThursdayReturns",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "TuesdayLeavesAgain",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "TuesdayReturns",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "WednesdayLeavesAgain",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "WednesdayReturns",
            table: "ChildSchedules",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LeftFor",
            table: "AttendanceEvents",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "LeavingPermissions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                LeavesFor = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                IsGiven = table.Column<bool>(type: "bit", nullable: false),
                LeavesAt = table.Column<TimeOnly>(type: "time", nullable: true),
                How = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                GivenBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LeavingPermissions", x => x.Id);
                table.CheckConstraint("CK_LeavingPermissions_GivenBy", "LEN([GivenBy]) > 0");
                table.CheckConstraint("CK_LeavingPermissions_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_LeavingPermissions_Shape", "([IsGiven] = 1 AND [LeavesAt] IS NOT NULL AND ([How] IS NULL OR LEN([How]) > 0)) OR ([IsGiven] = 0 AND [LeavesAt] IS NULL AND [How] IS NULL)");
                table.ForeignKey(
                    name: "FK_LeavingPermissions_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LeavingPermissions_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LeavingPermissions_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_ChildSchedules_FridayAgain",
            table: "ChildSchedules",
            sql: "([FridayReturns] IS NULL AND [FridayLeavesAgain] IS NULL) OR ([FridayLeaves] IS NOT NULL AND [FridayReturns] IS NOT NULL AND [FridayLeavesAgain] IS NOT NULL AND [FridayLeaves] < [FridayReturns] AND [FridayReturns] < [FridayLeavesAgain])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ChildSchedules_MondayAgain",
            table: "ChildSchedules",
            sql: "([MondayReturns] IS NULL AND [MondayLeavesAgain] IS NULL) OR ([MondayLeaves] IS NOT NULL AND [MondayReturns] IS NOT NULL AND [MondayLeavesAgain] IS NOT NULL AND [MondayLeaves] < [MondayReturns] AND [MondayReturns] < [MondayLeavesAgain])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ChildSchedules_SaturdayAgain",
            table: "ChildSchedules",
            sql: "([SaturdayReturns] IS NULL AND [SaturdayLeavesAgain] IS NULL) OR ([SaturdayLeaves] IS NOT NULL AND [SaturdayReturns] IS NOT NULL AND [SaturdayLeavesAgain] IS NOT NULL AND [SaturdayLeaves] < [SaturdayReturns] AND [SaturdayReturns] < [SaturdayLeavesAgain])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ChildSchedules_SundayAgain",
            table: "ChildSchedules",
            sql: "([SundayReturns] IS NULL AND [SundayLeavesAgain] IS NULL) OR ([SundayLeaves] IS NOT NULL AND [SundayReturns] IS NOT NULL AND [SundayLeavesAgain] IS NOT NULL AND [SundayLeaves] < [SundayReturns] AND [SundayReturns] < [SundayLeavesAgain])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ChildSchedules_ThursdayAgain",
            table: "ChildSchedules",
            sql: "([ThursdayReturns] IS NULL AND [ThursdayLeavesAgain] IS NULL) OR ([ThursdayLeaves] IS NOT NULL AND [ThursdayReturns] IS NOT NULL AND [ThursdayLeavesAgain] IS NOT NULL AND [ThursdayLeaves] < [ThursdayReturns] AND [ThursdayReturns] < [ThursdayLeavesAgain])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ChildSchedules_TuesdayAgain",
            table: "ChildSchedules",
            sql: "([TuesdayReturns] IS NULL AND [TuesdayLeavesAgain] IS NULL) OR ([TuesdayLeaves] IS NOT NULL AND [TuesdayReturns] IS NOT NULL AND [TuesdayLeavesAgain] IS NOT NULL AND [TuesdayLeaves] < [TuesdayReturns] AND [TuesdayReturns] < [TuesdayLeavesAgain])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ChildSchedules_WednesdayAgain",
            table: "ChildSchedules",
            sql: "([WednesdayReturns] IS NULL AND [WednesdayLeavesAgain] IS NULL) OR ([WednesdayLeaves] IS NOT NULL AND [WednesdayReturns] IS NOT NULL AND [WednesdayLeavesAgain] IS NOT NULL AND [WednesdayLeaves] < [WednesdayReturns] AND [WednesdayReturns] < [WednesdayLeavesAgain])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_AttendanceEvents_LeftFor",
            table: "AttendanceEvents",
            sql: "[LeftFor] IS NULL OR ([Kind] = 'ChildCheckedOut' AND [PickedUpByContactId] IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_LeavingPermissions_CentreId_ChildId_RecordedAtUtc",
            table: "LeavingPermissions",
            columns: new[] { "CentreId", "ChildId", "RecordedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_LeavingPermissions_OrganisationId_CentreId",
            table: "LeavingPermissions",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_LeavingPermissions_OrganisationId_ChildId",
            table: "LeavingPermissions",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_LeavingPermissions_Stays] ON [dbo].[LeavingPermissions]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A parent''s permission can''t be changed or deleted; record a new one, or that it has ended.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[LeavingPermissions],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[LeavingPermissions] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[LeavingPermissions] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[LeavingPermissions],
                DROP BLOCK PREDICATE ON [dbo].[LeavingPermissions] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[LeavingPermissions] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_LeavingPermissions_Stays];");

        migrationBuilder.DropTable(
            name: "LeavingPermissions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ChildSchedules_FridayAgain",
            table: "ChildSchedules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ChildSchedules_MondayAgain",
            table: "ChildSchedules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ChildSchedules_SaturdayAgain",
            table: "ChildSchedules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ChildSchedules_SundayAgain",
            table: "ChildSchedules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ChildSchedules_ThursdayAgain",
            table: "ChildSchedules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ChildSchedules_TuesdayAgain",
            table: "ChildSchedules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ChildSchedules_WednesdayAgain",
            table: "ChildSchedules");

        migrationBuilder.DropCheckConstraint(
            name: "CK_AttendanceEvents_LeftFor",
            table: "AttendanceEvents");

        migrationBuilder.DropColumn(
            name: "FridayLeavesAgain",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "FridayReturns",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "MondayLeavesAgain",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "MondayReturns",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "SaturdayLeavesAgain",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "SaturdayReturns",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "SundayLeavesAgain",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "SundayReturns",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "ThursdayLeavesAgain",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "ThursdayReturns",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "TuesdayLeavesAgain",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "TuesdayReturns",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "WednesdayLeavesAgain",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "WednesdayReturns",
            table: "ChildSchedules");

        migrationBuilder.DropColumn(
            name: "LeftFor",
            table: "AttendanceEvents");
    }
}
