using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.5, task 4: the enrollment forms a family fills in and signs after accepting a place.
/// The table joins the tenant policy (see RowLevelSecurity); signed forms stay as signed.
/// </summary>
public partial class _20261205235247_EnrollmentForms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "AK_PlaceOffers_CentreId_Id",
            table: "PlaceOffers",
            columns: new[] { "CentreId", "Id" });

        migrationBuilder.CreateTable(
            name: "EnrollmentForms",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PlaceOfferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildFirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ChildLastName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ChildPreferredName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                ChildDateOfBirth = table.Column<DateOnly>(type: "date", nullable: false),
                Allergies = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AllergyIsSevere = table.Column<bool>(type: "bit", nullable: false),
                MedicalNeeds = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                DietaryNeeds = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                HealthNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                PeopleJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                PhotosAllowed = table.Column<bool>(type: "bit", nullable: true),
                SkinProductsAllowed = table.Column<bool>(type: "bit", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                SavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                SignedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                SignedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                SignedPdf = table.Column<byte[]>(type: "varbinary(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EnrollmentForms", x => x.Id);
                table.CheckConstraint("CK_EnrollmentForms_Child", "LEN([ChildFirstName]) > 0 AND LEN([ChildLastName]) > 0");
                table.CheckConstraint("CK_EnrollmentForms_Signed", "([SignedAtUtc] IS NULL AND [SignedByName] IS NULL AND [SignedPdf] IS NULL) OR ([SignedAtUtc] IS NOT NULL AND LEN([SignedByName]) > 0 AND [SignedPdf] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_EnrollmentForms_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EnrollmentForms_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EnrollmentForms_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EnrollmentForms_PlaceOffers_CentreId_PlaceOfferId",
                    columns: x => new { x.CentreId, x.PlaceOfferId },
                    principalTable: "PlaceOffers",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EnrollmentForms_CentreId_PlaceOfferId",
            table: "EnrollmentForms",
            columns: new[] { "CentreId", "PlaceOfferId" });

        migrationBuilder.CreateIndex(
            name: "IX_EnrollmentForms_OrganisationId_CentreId",
            table: "EnrollmentForms",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_EnrollmentForms_PlaceOfferId",
            table: "EnrollmentForms",
            column: "PlaceOfferId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EnrollmentForms_UserId",
            table: "EnrollmentForms",
            column: "UserId");

        // Signed forms are the family's record: they are never changed or deleted.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_EnrollmentForms_SignedStays] ON [dbo].[EnrollmentForms]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted WHERE [SignedAtUtc] IS NOT NULL)
                    THROW 51000, 'Signed enrollment forms can''t be changed or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EnrollmentForms],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EnrollmentForms] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EnrollmentForms] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[EnrollmentForms],
                DROP BLOCK PREDICATE ON [dbo].[EnrollmentForms] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[EnrollmentForms] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_EnrollmentForms_SignedStays];");

        migrationBuilder.DropTable(
            name: "EnrollmentForms");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_PlaceOffers_CentreId_Id",
            table: "PlaceOffers");
    }
}
