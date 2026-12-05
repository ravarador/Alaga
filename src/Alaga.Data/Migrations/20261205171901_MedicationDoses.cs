using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.6, task 5: each dose of a medication given to a child, against the guardian's
    /// authorization. Append-only, which a trigger enforces; the table joins the tenant policy (see
    /// RowLevelSecurity).
    /// </summary>
    public partial class MedicationDoses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MedicationDoses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GivenAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedByStaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicationDoses", x => x.Id);
                    table.CheckConstraint("CK_MedicationDoses_RecordedBy", "LEN([RecordedByName]) > 0");
                    table.ForeignKey(
                        name: "FK_MedicationDoses_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicationDoses_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicationDoses_MedicationAuthorizations_OrganisationId_AuthorizationId",
                        columns: x => new { x.OrganisationId, x.AuthorizationId },
                        principalTable: "MedicationAuthorizations",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicationDoses_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MedicationDoses_AuthorizationId_GivenAtUtc",
                table: "MedicationDoses",
                columns: new[] { "AuthorizationId", "GivenAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicationDoses_CentreId_GivenAtUtc",
                table: "MedicationDoses",
                columns: new[] { "CentreId", "GivenAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicationDoses_OrganisationId_AuthorizationId",
                table: "MedicationDoses",
                columns: new[] { "OrganisationId", "AuthorizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicationDoses_OrganisationId_CentreId",
                table: "MedicationDoses",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicationDoses_OrganisationId_ChildId",
                table: "MedicationDoses",
                columns: new[] { "OrganisationId", "ChildId" });

            // A dose given is never changed or deleted.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_MedicationDoses_AppendOnly] ON [dbo].[MedicationDoses]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, 'Medication doses are append-only: they can''t be changed or deleted.', 1;
                END;
                """);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MedicationDoses],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MedicationDoses] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MedicationDoses] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[MedicationDoses],
                    DROP BLOCK PREDICATE ON [dbo].[MedicationDoses] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[MedicationDoses] AFTER UPDATE;
                """);
            migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_MedicationDoses_AppendOnly];");

            migrationBuilder.DropTable(
                name: "MedicationDoses");
        }
    }
}
