using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.4, task 2: photos taken at a centre and the children tagged in them. Both new
    /// tables join the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class ClassroomPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Photos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Caption = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    TakenAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedByStaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Photos", x => x.Id);
                    table.UniqueConstraint("AK_Photos_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                    table.ForeignKey(
                        name: "FK_Photos_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Photos_ClassroomTablets_CentreId_TabletId",
                        columns: x => new { x.CentreId, x.TabletId },
                        principalTable: "ClassroomTablets",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Photos_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Photos_Rooms_CentreId_RoomId",
                        columns: x => new { x.CentreId, x.RoomId },
                        principalTable: "Rooms",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Photos_Staff_OrganisationId_RecordedByStaffMemberId",
                        columns: x => new { x.OrganisationId, x.RecordedByStaffMemberId },
                        principalTable: "Staff",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PhotoTags",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoTags", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PhotoTags_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PhotoTags_Photos_OrganisationId_PhotoId",
                        columns: x => new { x.OrganisationId, x.PhotoId },
                        principalTable: "Photos",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_CentreId_RoomId",
                table: "Photos",
                columns: new[] { "CentreId", "RoomId" });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_CentreId_TabletId",
                table: "Photos",
                columns: new[] { "CentreId", "TabletId" });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_CentreId_TakenAtUtc",
                table: "Photos",
                columns: new[] { "CentreId", "TakenAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_OrganisationId_CentreId",
                table: "Photos",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_OrganisationId_RecordedByStaffMemberId",
                table: "Photos",
                columns: new[] { "OrganisationId", "RecordedByStaffMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoTags_ChildId",
                table: "PhotoTags",
                column: "ChildId");

            migrationBuilder.CreateIndex(
                name: "IX_PhotoTags_OrganisationId_ChildId",
                table: "PhotoTags",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoTags_OrganisationId_PhotoId",
                table: "PhotoTags",
                columns: new[] { "OrganisationId", "PhotoId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoTags_PhotoId_ChildId",
                table: "PhotoTags",
                columns: new[] { "PhotoId", "ChildId" },
                unique: true);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Photos],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Photos] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Photos] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoTags],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoTags] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoTags] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[Photos],
                    DROP BLOCK PREDICATE ON [dbo].[Photos] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[Photos] AFTER UPDATE,
                    DROP FILTER PREDICATE ON [dbo].[PhotoTags],
                    DROP BLOCK PREDICATE ON [dbo].[PhotoTags] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[PhotoTags] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "PhotoTags");

            migrationBuilder.DropTable(
                name: "Photos");
        }
    }
}
