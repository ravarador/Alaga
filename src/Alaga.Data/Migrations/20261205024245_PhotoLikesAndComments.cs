using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.4, task 4: likes and comments on photos. Both tables join the tenant policy (see
    /// RowLevelSecurity).
    /// </summary>
    public partial class PhotoLikesAndComments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PhotoComments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CommentedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoComments", x => x.Id);
                    table.CheckConstraint("CK_PhotoComments_Text", "LEN([Text]) > 0");
                    table.ForeignKey(
                        name: "FK_PhotoComments_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PhotoComments_Photos_OrganisationId_PhotoId",
                        columns: x => new { x.OrganisationId, x.PhotoId },
                        principalTable: "Photos",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PhotoLikes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LikedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoLikes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PhotoLikes_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PhotoLikes_Photos_OrganisationId_PhotoId",
                        columns: x => new { x.OrganisationId, x.PhotoId },
                        principalTable: "Photos",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoComments_OrganisationId_ChildId",
                table: "PhotoComments",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoComments_OrganisationId_PhotoId",
                table: "PhotoComments",
                columns: new[] { "OrganisationId", "PhotoId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoComments_PhotoId_CommentedAtUtc",
                table: "PhotoComments",
                columns: new[] { "PhotoId", "CommentedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoLikes_OrganisationId_ChildId",
                table: "PhotoLikes",
                columns: new[] { "OrganisationId", "ChildId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoLikes_OrganisationId_PhotoId",
                table: "PhotoLikes",
                columns: new[] { "OrganisationId", "PhotoId" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoLikes_PhotoId_ChildId_UserId",
                table: "PhotoLikes",
                columns: new[] { "PhotoId", "ChildId", "UserId" },
                unique: true);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoLikes],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoLikes] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoLikes] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoComments],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoComments] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[PhotoComments] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[PhotoLikes],
                    DROP BLOCK PREDICATE ON [dbo].[PhotoLikes] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[PhotoLikes] AFTER UPDATE,
                    DROP FILTER PREDICATE ON [dbo].[PhotoComments],
                    DROP BLOCK PREDICATE ON [dbo].[PhotoComments] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[PhotoComments] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "PhotoComments");

            migrationBuilder.DropTable(
                name: "PhotoLikes");
        }
    }
}
