using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.5, task 3: places offered to children on the waitlist. The table joins the tenant
/// policy (see RowLevelSecurity).
/// </summary>
public partial class _20261205232757_PlaceOffers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "AK_Inquiries_CentreId_Id",
            table: "Inquiries",
            columns: new[] { "CentreId", "Id" });

        migrationBuilder.CreateTable(
            name: "PlaceOffers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                InquiryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                Days = table.Column<int>(type: "int", nullable: false),
                AnswerBy = table.Column<DateOnly>(type: "date", nullable: false),
                OfferedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                OfferedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AnswerLinkHash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                Answer = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                AnsweredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                WithdrawnAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                WithdrawnByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlaceOffers", x => x.Id);
                table.CheckConstraint("CK_PlaceOffers_Answer", "([Answer] IS NULL AND [AnsweredAtUtc] IS NULL) OR ([Answer] IN ('Accepted', 'Declined', 'DeclinedAndLeft') AND [AnsweredAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_PlaceOffers_AnswerBy", "[AnswerBy] <= [StartDate]");
                table.CheckConstraint("CK_PlaceOffers_Days", "[Days] > 0 AND [Days] <= 31");
                table.CheckConstraint("CK_PlaceOffers_Withdrawn", "([WithdrawnAtUtc] IS NULL AND [WithdrawnByName] IS NULL) OR ([WithdrawnAtUtc] IS NOT NULL AND [WithdrawnByName] IS NOT NULL AND [Answer] IS NULL)");
                table.ForeignKey(
                    name: "FK_PlaceOffers_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PlaceOffers_Inquiries_CentreId_InquiryId",
                    columns: x => new { x.CentreId, x.InquiryId },
                    principalTable: "Inquiries",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PlaceOffers_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PlaceOffers_Rooms_CentreId_RoomId",
                    columns: x => new { x.CentreId, x.RoomId },
                    principalTable: "Rooms",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PlaceOffers_AnswerLinkHash",
            table: "PlaceOffers",
            column: "AnswerLinkHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PlaceOffers_CentreId_InquiryId",
            table: "PlaceOffers",
            columns: new[] { "CentreId", "InquiryId" });

        migrationBuilder.CreateIndex(
            name: "IX_PlaceOffers_CentreId_RoomId",
            table: "PlaceOffers",
            columns: new[] { "CentreId", "RoomId" });

        migrationBuilder.CreateIndex(
            name: "IX_PlaceOffers_OrganisationId_CentreId",
            table: "PlaceOffers",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PlaceOffers],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PlaceOffers] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PlaceOffers] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[PlaceOffers],
                DROP BLOCK PREDICATE ON [dbo].[PlaceOffers] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[PlaceOffers] AFTER UPDATE;
            """);

        migrationBuilder.DropTable(
            name: "PlaceOffers");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_Inquiries_CentreId_Id",
            table: "Inquiries");
    }
}
