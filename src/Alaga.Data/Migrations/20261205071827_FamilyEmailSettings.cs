using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.5, task 3: a guardian's email settings, kept on their contact (all on until they
    /// turn one off), and the photo emails sent. PhotoEmailSends joins the tenant policy (see
    /// RowLevelSecurity); Contacts is in it already.
    /// </summary>
    public partial class FamilyEmailSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AnnouncementEmailsOff",
                table: "Contacts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MessageEmailsOff",
                table: "Contacts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "PhotoEmailsOff",
                table: "Contacts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ReportEmailsOff",
                table: "Contacts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "PhotoEmailSends",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpToUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PreviousSendId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PhotoCount = table.Column<int>(type: "int", nullable: false),
                    EmailCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoEmailSends", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PhotoEmailSends_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PhotoEmailSends_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PhotoEmailSends_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoEmailSends_ChildId_PreviousSendId",
                table: "PhotoEmailSends",
                columns: new[] { "ChildId", "PreviousSendId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PhotoEmailSends_ChildId_SentAtUtc",
                table: "PhotoEmailSends",
                columns: new[] { "ChildId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoEmailSends_OrganisationId_CentreId",
                table: "PhotoEmailSends",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoEmailSends_OrganisationId_ChildId",
                table: "PhotoEmailSends",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoEmailSends],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoEmailSends] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoEmailSends] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[PhotoEmailSends],
                    DROP BLOCK PREDICATE ON [dbo].[PhotoEmailSends] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[PhotoEmailSends] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "PhotoEmailSends");

            migrationBuilder.DropColumn(
                name: "AnnouncementEmailsOff",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "MessageEmailsOff",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "PhotoEmailsOff",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "ReportEmailsOff",
                table: "Contacts");
        }
    }
}
