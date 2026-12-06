using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.5, task 5: the hazard register (O. Reg. 137/15, s. 24.3, from January 1, 2027):
/// hazards and what happened next, never changed or deleted, in the tenant policy.
/// </summary>
public partial class _20261206104043_Hazards : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Hazards",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                Steps = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                IsCommon = table.Column<bool>(type: "bit", nullable: false),
                FoundOn = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Hazards", x => x.Id);
                table.UniqueConstraint("AK_Hazards_CentreId_Id", x => new { x.CentreId, x.Id });
                table.CheckConstraint("CK_Hazards_Description", "LEN([Description]) > 0");
                table.CheckConstraint("CK_Hazards_Location", "LEN([Location]) > 0");
                table.CheckConstraint("CK_Hazards_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_Hazards_Steps", "LEN([Steps]) > 0");
                table.ForeignKey(
                    name: "FK_Hazards_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Hazards_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "HazardSteps",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                HazardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Note = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_HazardSteps", x => x.Id);
                table.CheckConstraint("CK_HazardSteps_Note", "LEN([Note]) > 0");
                table.CheckConstraint("CK_HazardSteps_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_HazardSteps_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_HazardSteps_Hazards_CentreId_HazardId",
                    columns: x => new { x.CentreId, x.HazardId },
                    principalTable: "Hazards",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_HazardSteps_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Hazards_OrganisationId_CentreId",
            table: "Hazards",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_HazardSteps_CentreId_HazardId",
            table: "HazardSteps",
            columns: new[] { "CentreId", "HazardId" });

        migrationBuilder.CreateIndex(
            name: "IX_HazardSteps_HazardId_Kind",
            table: "HazardSteps",
            columns: new[] { "HazardId", "Kind" },
            unique: true,
            filter: "[Kind] <> 'Update'");

        migrationBuilder.CreateIndex(
            name: "IX_HazardSteps_OrganisationId_CentreId",
            table: "HazardSteps",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_Hazards_Stays] ON [dbo].[Hazards]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A hazard can''t be changed or deleted; add an update.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_HazardSteps_Stays] ON [dbo].[HazardSteps]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A step on a hazard can''t be changed or deleted; add an update.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Hazards],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Hazards] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Hazards] AFTER UPDATE;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[HazardSteps],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[HazardSteps] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[HazardSteps] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[HazardSteps],
                DROP BLOCK PREDICATE ON [dbo].[HazardSteps] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[HazardSteps] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_HazardSteps_Stays];");

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[Hazards],
                DROP BLOCK PREDICATE ON [dbo].[Hazards] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[Hazards] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_Hazards_Stays];");

        migrationBuilder.DropTable(
            name: "HazardSteps");

        migrationBuilder.DropTable(
            name: "Hazards");
    }
}
