using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.6, task 3: children's immunization records and exemptions (O. Reg. 137/15, s. 35),
/// kept as a history that can't be changed or deleted, in the tenant policy.
/// </summary>
public partial class _20261206014901_ImmunizationRecords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ImmunizationRecords",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                NextDueOn = table.Column<DateOnly>(type: "date", nullable: true),
                Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ImmunizationRecords", x => x.Id);
                table.CheckConstraint("CK_ImmunizationRecords_NextDueOn", "[NextDueOn] IS NULL OR ([Status] = 'Record' AND [NextDueOn] > [ReceivedOn])");
                table.CheckConstraint("CK_ImmunizationRecords_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_ImmunizationRecords_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ImmunizationRecords_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ImmunizationRecords_ChildId_RecordedAtUtc",
            table: "ImmunizationRecords",
            columns: new[] { "ChildId", "RecordedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ImmunizationRecords_OrganisationId_ChildId",
            table: "ImmunizationRecords",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ImmunizationRecords_Stays] ON [dbo].[ImmunizationRecords]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'An immunization record can''t be changed or deleted; record a new one.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ImmunizationRecords],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ImmunizationRecords] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ImmunizationRecords] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[ImmunizationRecords],
                DROP BLOCK PREDICATE ON [dbo].[ImmunizationRecords] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ImmunizationRecords] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ImmunizationRecords_Stays];");

        migrationBuilder.DropTable(
            name: "ImmunizationRecords");
    }
}
