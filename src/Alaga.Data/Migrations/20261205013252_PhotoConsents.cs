using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.4, task 1: each family's answer about sharing photos of their child, kept as an
    /// append-only history. The new table joins the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class PhotoConsents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PhotoConsents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsGiven = table.Column<bool>(type: "bit", nullable: false),
                    GivenBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoConsents", x => x.Id);
                    table.CheckConstraint("CK_PhotoConsents_GivenBy", "LEN([GivenBy]) > 0");
                    table.ForeignKey(
                        name: "FK_PhotoConsents_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PhotoConsents_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoConsents_ChildId_RecordedAtUtc",
                table: "PhotoConsents",
                columns: new[] { "ChildId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoConsents_OrganisationId_ChildId",
                table: "PhotoConsents",
                columns: new[] { "OrganisationId", "ChildId" });

            // Answers are never changed or deleted: a new answer is a new row.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_PhotoConsents_AppendOnly] ON [dbo].[PhotoConsents]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, 'Photo consent answers are append-only: they can''t be changed or deleted. Record a new answer instead.', 1;
                END;
                """);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoConsents],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoConsents] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoConsents] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[PhotoConsents],
                    DROP BLOCK PREDICATE ON [dbo].[PhotoConsents] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[PhotoConsents] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "PhotoConsents");
        }
    }
}
