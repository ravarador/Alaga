using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.5, task 4: the drill log, a record of each drill and of each fire alarm and fire
/// protection equipment test (O. Reg. 137/15, s. 68(1)(e)), never changed or deleted, in the
/// tenant policy.
/// </summary>
public partial class _20261206102430_SafetyDrills : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SafetyDrills",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                HeldAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                DurationSeconds = table.Column<int>(type: "int", nullable: true),
                ChildrenCount = table.Column<int>(type: "int", nullable: true),
                StaffCount = table.Column<int>(type: "int", nullable: true),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SafetyDrills", x => x.Id);
                table.CheckConstraint("CK_SafetyDrills_Counts", "([DurationSeconds] IS NULL OR [DurationSeconds] >= 0) AND ([ChildrenCount] IS NULL OR [ChildrenCount] >= 0) AND ([StaffCount] IS NULL OR [StaffCount] >= 0)");
                table.CheckConstraint("CK_SafetyDrills_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_SafetyDrills_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SafetyDrills_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SafetyDrills_CentreId_HeldAtUtc",
            table: "SafetyDrills",
            columns: new[] { "CentreId", "HeldAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_SafetyDrills_OrganisationId_CentreId",
            table: "SafetyDrills",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_SafetyDrills_Stays] ON [dbo].[SafetyDrills]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A drill record can''t be changed or deleted; add a note on a new one.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SafetyDrills],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SafetyDrills] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SafetyDrills] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[SafetyDrills],
                DROP BLOCK PREDICATE ON [dbo].[SafetyDrills] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[SafetyDrills] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_SafetyDrills_Stays];");

        migrationBuilder.DropTable(
            name: "SafetyDrills");
    }
}
