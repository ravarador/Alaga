using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.3, task 1: daily report entries. Append-only, like attendance events: a
    /// correction is a new entry that replaces the old one, which must be the same child's (the
    /// foreign key on ChildId and ReplacesEntryId). The table joins the tenant policy (see
    /// RowLevelSecurity).
    /// </summary>
    public partial class ReportEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReportEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ReplacesEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Meal = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Eaten = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    AmountMl = table.Column<int>(type: "int", nullable: true),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Bathroom = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Mood = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    TemperatureC = table.Column<decimal>(type: "decimal(4,1)", precision: 4, scale: 1, nullable: true),
                    Supply = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedByStaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportEntries", x => x.Id);
                    table.UniqueConstraint("AK_ReportEntries_ChildId_Id", x => new { x.ChildId, x.Id });
                    table.CheckConstraint("CK_ReportEntries_Shape", "([Kind] = 'Meal' AND [Meal] IS NOT NULL AND [Eaten] IS NOT NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Drink' AND [AmountMl] IS NOT NULL AND [AmountMl] BETWEEN 1 AND 2000 AND [Meal] IS NULL AND [Eaten] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Nap' AND [StartedAtUtc] IS NOT NULL AND ([EndedAtUtc] IS NULL OR [EndedAtUtc] > [StartedAtUtc]) AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Diaper' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Dry', 'Wet', 'BowelMovement', 'WetAndBowelMovement') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Toilet' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Wet', 'BowelMovement', 'WetAndBowelMovement', 'Tried', 'Accident') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Mood' AND [Mood] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Activity' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Health' AND ([TemperatureC] IS NOT NULL OR [Text] IS NOT NULL) AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Note' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'SupplyAlert' AND [Supply] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL) OR ([Kind] = 'Removed' AND [ReplacesEntryId] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL)");
                    table.ForeignKey(
                        name: "FK_ReportEntries_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportEntries_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportEntries_ClassroomTablets_CentreId_TabletId",
                        columns: x => new { x.CentreId, x.TabletId },
                        principalTable: "ClassroomTablets",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportEntries_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportEntries_ReportEntries_ChildId_ReplacesEntryId",
                        columns: x => new { x.ChildId, x.ReplacesEntryId },
                        principalTable: "ReportEntries",
                        principalColumns: new[] { "ChildId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportEntries_Staff_OrganisationId_RecordedByStaffMemberId",
                        columns: x => new { x.OrganisationId, x.RecordedByStaffMemberId },
                        principalTable: "Staff",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_CentreId_OccurredAtUtc",
                table: "ReportEntries",
                columns: new[] { "CentreId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_CentreId_TabletId",
                table: "ReportEntries",
                columns: new[] { "CentreId", "TabletId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_ChildId_OccurredAtUtc",
                table: "ReportEntries",
                columns: new[] { "ChildId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_ChildId_ReplacesEntryId",
                table: "ReportEntries",
                columns: new[] { "ChildId", "ReplacesEntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_OrganisationId_CentreId",
                table: "ReportEntries",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_OrganisationId_ChildId",
                table: "ReportEntries",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportEntries_OrganisationId_RecordedByStaffMemberId",
                table: "ReportEntries",
                columns: new[] { "OrganisationId", "RecordedByStaffMemberId" });

            // Entries are never changed or deleted: a correction is a new entry.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_ReportEntries_AppendOnly] ON [dbo].[ReportEntries]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, 'Daily report entries are append-only: they can''t be changed or deleted. Record a correction instead.', 1;
                END;
                """);

            // The new table joins the tenant policy (see RowLevelSecurity), so the database itself
            // keeps each organisation's reports apart.
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportEntries],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportEntries] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ReportEntries] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[ReportEntries],
                    DROP BLOCK PREDICATE ON [dbo].[ReportEntries] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[ReportEntries] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "ReportEntries");
        }
    }
}
