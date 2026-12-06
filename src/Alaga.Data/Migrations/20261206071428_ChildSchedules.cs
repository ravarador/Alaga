using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.4, task 1: children's usual weeks (the days they come and the local times they
/// arrive and leave), kept as a history that can't be changed or deleted, in the tenant policy.
/// </summary>
public partial class _20261206071428_ChildSchedules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ChildSchedules",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                MondayArrives = table.Column<TimeOnly>(type: "time", nullable: true),
                MondayLeaves = table.Column<TimeOnly>(type: "time", nullable: true),
                TuesdayArrives = table.Column<TimeOnly>(type: "time", nullable: true),
                TuesdayLeaves = table.Column<TimeOnly>(type: "time", nullable: true),
                WednesdayArrives = table.Column<TimeOnly>(type: "time", nullable: true),
                WednesdayLeaves = table.Column<TimeOnly>(type: "time", nullable: true),
                ThursdayArrives = table.Column<TimeOnly>(type: "time", nullable: true),
                ThursdayLeaves = table.Column<TimeOnly>(type: "time", nullable: true),
                FridayArrives = table.Column<TimeOnly>(type: "time", nullable: true),
                FridayLeaves = table.Column<TimeOnly>(type: "time", nullable: true),
                SaturdayArrives = table.Column<TimeOnly>(type: "time", nullable: true),
                SaturdayLeaves = table.Column<TimeOnly>(type: "time", nullable: true),
                SundayArrives = table.Column<TimeOnly>(type: "time", nullable: true),
                SundayLeaves = table.Column<TimeOnly>(type: "time", nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChildSchedules", x => x.Id);
                table.CheckConstraint("CK_ChildSchedules_Friday", "([FridayArrives] IS NULL AND [FridayLeaves] IS NULL) OR ([FridayArrives] IS NOT NULL AND [FridayLeaves] IS NOT NULL AND [FridayArrives] < [FridayLeaves])");
                table.CheckConstraint("CK_ChildSchedules_Monday", "([MondayArrives] IS NULL AND [MondayLeaves] IS NULL) OR ([MondayArrives] IS NOT NULL AND [MondayLeaves] IS NOT NULL AND [MondayArrives] < [MondayLeaves])");
                table.CheckConstraint("CK_ChildSchedules_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_ChildSchedules_Saturday", "([SaturdayArrives] IS NULL AND [SaturdayLeaves] IS NULL) OR ([SaturdayArrives] IS NOT NULL AND [SaturdayLeaves] IS NOT NULL AND [SaturdayArrives] < [SaturdayLeaves])");
                table.CheckConstraint("CK_ChildSchedules_Sunday", "([SundayArrives] IS NULL AND [SundayLeaves] IS NULL) OR ([SundayArrives] IS NOT NULL AND [SundayLeaves] IS NOT NULL AND [SundayArrives] < [SundayLeaves])");
                table.CheckConstraint("CK_ChildSchedules_Thursday", "([ThursdayArrives] IS NULL AND [ThursdayLeaves] IS NULL) OR ([ThursdayArrives] IS NOT NULL AND [ThursdayLeaves] IS NOT NULL AND [ThursdayArrives] < [ThursdayLeaves])");
                table.CheckConstraint("CK_ChildSchedules_Tuesday", "([TuesdayArrives] IS NULL AND [TuesdayLeaves] IS NULL) OR ([TuesdayArrives] IS NOT NULL AND [TuesdayLeaves] IS NOT NULL AND [TuesdayArrives] < [TuesdayLeaves])");
                table.CheckConstraint("CK_ChildSchedules_Wednesday", "([WednesdayArrives] IS NULL AND [WednesdayLeaves] IS NULL) OR ([WednesdayArrives] IS NOT NULL AND [WednesdayLeaves] IS NOT NULL AND [WednesdayArrives] < [WednesdayLeaves])");
                table.ForeignKey(
                    name: "FK_ChildSchedules_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildSchedules_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ChildSchedules_ChildId_StartsOn",
            table: "ChildSchedules",
            columns: new[] { "ChildId", "StartsOn" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildSchedules_OrganisationId_ChildId",
            table: "ChildSchedules",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ChildSchedules_Stays] ON [dbo].[ChildSchedules]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'A usual week can''t be changed or deleted; record a new one.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildSchedules],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildSchedules] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildSchedules] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[ChildSchedules],
                DROP BLOCK PREDICATE ON [dbo].[ChildSchedules] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ChildSchedules] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ChildSchedules_Stays];");

        migrationBuilder.DropTable(
            name: "ChildSchedules");
    }
}
