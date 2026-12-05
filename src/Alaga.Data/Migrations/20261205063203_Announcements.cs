using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.5, task 2: announcements from a centre to its families, and the children each
    /// one reached. Both tables join the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class Announcements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Announcements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    SendAtLocal = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    TimeZoneId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CancelledByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    EmailCount = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Announcements", x => x.Id);
                    table.UniqueConstraint("AK_Announcements_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                    table.CheckConstraint("CK_Announcements_SentOrCancelled", "[SentAtUtc] IS NULL OR [CancelledAtUtc] IS NULL");
                    table.CheckConstraint("CK_Announcements_Text", "LEN([Text]) > 0");
                    table.CheckConstraint("CK_Announcements_Title", "LEN([Title]) > 0");
                    table.ForeignKey(
                        name: "FK_Announcements_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Announcements_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Announcements_Rooms_CentreId_RoomId",
                        columns: x => new { x.CentreId, x.RoomId },
                        principalTable: "Rooms",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AnnouncementRecipients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AnnouncementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnnouncementRecipients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnnouncementRecipients_Announcements_OrganisationId_AnnouncementId",
                        columns: x => new { x.OrganisationId, x.AnnouncementId },
                        principalTable: "Announcements",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AnnouncementRecipients_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnnouncementRecipients_AnnouncementId_ChildId",
                table: "AnnouncementRecipients",
                columns: new[] { "AnnouncementId", "ChildId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnnouncementRecipients_ChildId",
                table: "AnnouncementRecipients",
                column: "ChildId");

            migrationBuilder.CreateIndex(
                name: "IX_AnnouncementRecipients_OrganisationId_AnnouncementId",
                table: "AnnouncementRecipients",
                columns: new[] { "OrganisationId", "AnnouncementId" });

            migrationBuilder.CreateIndex(
                name: "IX_AnnouncementRecipients_OrganisationId_ChildId",
                table: "AnnouncementRecipients",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.CreateIndex(
                name: "IX_Announcements_CentreId_CreatedAtUtc",
                table: "Announcements",
                columns: new[] { "CentreId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Announcements_CentreId_RoomId",
                table: "Announcements",
                columns: new[] { "CentreId", "RoomId" });

            migrationBuilder.CreateIndex(
                name: "IX_Announcements_OrganisationId_CentreId",
                table: "Announcements",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_Announcements_SentAtUtc_CancelledAtUtc",
                table: "Announcements",
                columns: new[] { "SentAtUtc", "CancelledAtUtc" });

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Announcements],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Announcements] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Announcements] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AnnouncementRecipients],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AnnouncementRecipients] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AnnouncementRecipients] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[Announcements],
                    DROP BLOCK PREDICATE ON [dbo].[Announcements] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[Announcements] AFTER UPDATE,
                    DROP FILTER PREDICATE ON [dbo].[AnnouncementRecipients],
                    DROP BLOCK PREDICATE ON [dbo].[AnnouncementRecipients] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[AnnouncementRecipients] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "AnnouncementRecipients");

            migrationBuilder.DropTable(
                name: "Announcements");
        }
    }
}
