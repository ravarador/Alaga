using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.6, task 2: a guardian's signature on an incident report, the email to the
    /// family, and the signed PDF. A signed report is never changed, and a PDF never changed or
    /// deleted; triggers enforce both. IncidentPdfs joins the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class IncidentSignatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FamilyEmailCount",
                table: "Incidents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FamilyEmailedAtUtc",
                table: "Incidents",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SignedAtUtc",
                table: "Incidents",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SignedByContactId",
                table: "Incidents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignedByName",
                table: "Incidents",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SignedByUserId",
                table: "Incidents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IncidentPdfs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentPdfs", x => x.Id);
                    table.CheckConstraint("CK_IncidentPdfs_Content", "DATALENGTH([Content]) > 0");
                    table.ForeignKey(
                        name: "FK_IncidentPdfs_Incidents_OrganisationId_IncidentId",
                        columns: x => new { x.OrganisationId, x.IncidentId },
                        principalTable: "Incidents",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IncidentPdfs_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Incidents_Signed",
                table: "Incidents",
                sql: "([SignedAtUtc] IS NULL AND [SignedByName] IS NULL) OR ([SignedAtUtc] IS NOT NULL AND LEN([SignedByName]) > 0)");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentPdfs_IncidentId",
                table: "IncidentPdfs",
                column: "IncidentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncidentPdfs_OrganisationId_IncidentId",
                table: "IncidentPdfs",
                columns: new[] { "OrganisationId", "IncidentId" });

            // A signed report is never changed or deleted: the PDF and the family hold that version.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_Incidents_SignedStays] ON [dbo].[Incidents]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted WHERE [SignedAtUtc] IS NOT NULL)
                        THROW 51000, 'A signed incident report can''t be changed or deleted.', 1;
                END;
                """);

            // The signed PDF is never changed or deleted.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_IncidentPdfs_AppendOnly] ON [dbo].[IncidentPdfs]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, 'Signed incident report PDFs are append-only: they can''t be changed or deleted.', 1;
                END;
                """);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IncidentPdfs],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IncidentPdfs] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IncidentPdfs] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[IncidentPdfs],
                    DROP BLOCK PREDICATE ON [dbo].[IncidentPdfs] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[IncidentPdfs] AFTER UPDATE;
                """);

            migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_IncidentPdfs_AppendOnly];");
            migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_Incidents_SignedStays];");

            migrationBuilder.DropTable(
                name: "IncidentPdfs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Incidents_Signed",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "FamilyEmailCount",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "FamilyEmailedAtUtc",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "SignedAtUtc",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "SignedByContactId",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "SignedByName",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "SignedByUserId",
                table: "Incidents");
        }
    }
}
