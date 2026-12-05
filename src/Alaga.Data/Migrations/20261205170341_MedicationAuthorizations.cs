using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.6, task 4: a guardian's written authorization to give their child a medication
    /// (O. Reg. 137/15, s. 40(1)(d)). It is never changed or deleted; it can only be ended, once,
    /// which a trigger enforces. The table joins the tenant policy (see RowLevelSecurity). Also
    /// fixes CK_Incidents_Signed (task 2), which let a signature time with no name through: LEN of a
    /// null name is unknown, and a check passes an unknown result.
    /// </summary>
    public partial class MedicationAuthorizations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Incidents_Signed",
                table: "Incidents");

            migrationBuilder.CreateTable(
                name: "MedicationAuthorizations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Medication = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Amount = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Times = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Instructions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    AuthorizedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AuthorizedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AuthorizedByRelationship = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    AuthorizedByContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AuthorizedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EndedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    EndedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicationAuthorizations", x => x.Id);
                    table.UniqueConstraint("AK_MedicationAuthorizations_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                    table.CheckConstraint("CK_MedicationAuthorizations_Amount", "LEN([Amount]) > 0");
                    table.CheckConstraint("CK_MedicationAuthorizations_Dates", "[EndsOn] >= [StartsOn]");
                    table.CheckConstraint("CK_MedicationAuthorizations_Ended", "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedByName] IS NOT NULL AND LEN([EndedByName]) > 0)");
                    table.CheckConstraint("CK_MedicationAuthorizations_Medication", "LEN([Medication]) > 0");
                    table.CheckConstraint("CK_MedicationAuthorizations_Signed", "LEN([AuthorizedByName]) > 0");
                    table.CheckConstraint("CK_MedicationAuthorizations_Times", "LEN([Times]) >= 5");
                    table.ForeignKey(
                        name: "FK_MedicationAuthorizations_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicationAuthorizations_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicationAuthorizations_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Incidents_Signed",
                table: "Incidents",
                sql: "([SignedAtUtc] IS NULL AND [SignedByName] IS NULL) OR ([SignedAtUtc] IS NOT NULL AND [SignedByName] IS NOT NULL AND LEN([SignedByName]) > 0)");

            migrationBuilder.CreateIndex(
                name: "IX_MedicationAuthorizations_ChildId_StartsOn",
                table: "MedicationAuthorizations",
                columns: new[] { "ChildId", "StartsOn" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicationAuthorizations_OrganisationId_CentreId",
                table: "MedicationAuthorizations",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicationAuthorizations_OrganisationId_ChildId",
                table: "MedicationAuthorizations",
                columns: new[] { "OrganisationId", "ChildId" });

            // What the guardian authorized is never changed, and nothing is deleted: the only change
            // is ending it, once. Text is compared as bytes, so a change of letter case counts too.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_MedicationAuthorizations_Kept] ON [dbo].[MedicationAuthorizations]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted) AND EXISTS (SELECT 1 FROM deleted)
                        THROW 51000, 'A medication authorization can''t be deleted. End it instead.', 1;
                    IF EXISTS (SELECT 1 FROM deleted WHERE [EndedAtUtc] IS NOT NULL)
                        THROW 51000, 'An ended medication authorization can''t be changed.', 1;
                    IF EXISTS (
                        SELECT [Id], [OrganisationId], [CentreId], [ChildId],
                            CAST([Medication] AS varbinary(400)), CAST([Amount] AS varbinary(200)), CAST([Times] AS varbinary(48)),
                            CAST([Instructions] AS varbinary(2000)), [StartsOn], [EndsOn], [AuthorizedAtUtc],
                            CAST([AuthorizedByName] AS varbinary(400)), CAST([AuthorizedByRelationship] AS varbinary(400)),
                            [AuthorizedByContactId], [AuthorizedByUserId]
                        FROM deleted
                        EXCEPT
                        SELECT [Id], [OrganisationId], [CentreId], [ChildId],
                            CAST([Medication] AS varbinary(400)), CAST([Amount] AS varbinary(200)), CAST([Times] AS varbinary(48)),
                            CAST([Instructions] AS varbinary(2000)), [StartsOn], [EndsOn], [AuthorizedAtUtc],
                            CAST([AuthorizedByName] AS varbinary(400)), CAST([AuthorizedByRelationship] AS varbinary(400)),
                            [AuthorizedByContactId], [AuthorizedByUserId]
                        FROM inserted)
                        THROW 51000, 'A medication authorization can''t be changed, only ended. Ask the family for a new one.', 1;
                END;
                """);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MedicationAuthorizations],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MedicationAuthorizations] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MedicationAuthorizations] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[MedicationAuthorizations],
                    DROP BLOCK PREDICATE ON [dbo].[MedicationAuthorizations] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[MedicationAuthorizations] AFTER UPDATE;
                """);
            migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_MedicationAuthorizations_Kept];");

            migrationBuilder.DropTable(
                name: "MedicationAuthorizations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Incidents_Signed",
                table: "Incidents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Incidents_Signed",
                table: "Incidents",
                sql: "([SignedAtUtc] IS NULL AND [SignedByName] IS NULL) OR ([SignedAtUtc] IS NOT NULL AND LEN([SignedByName]) > 0)");
        }
    }
}
