using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <summary>
    /// Milestone 1.5, task 1: conversations between a family and the centre. Messages are
    /// append-only; both tables join the tenant policy (see RowLevelSecurity).
    /// </summary>
    public partial class FamilyMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MessageThreads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CentreReadAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessageThreads", x => x.Id);
                    table.UniqueConstraint("AK_MessageThreads_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                    table.ForeignKey(
                        name: "FK_MessageThreads_Centres_OrganisationId_CentreId",
                        columns: x => new { x.OrganisationId, x.CentreId },
                        principalTable: "Centres",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MessageThreads_Children_OrganisationId_ChildId",
                        columns: x => new { x.OrganisationId, x.ChildId },
                        principalTable: "Children",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MessageThreads_Organisations_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FromFamily = table.Column<bool>(type: "bit", nullable: false),
                    SenderUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SenderStaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SenderName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Messages", x => x.Id);
                    table.CheckConstraint("CK_Messages_Text", "LEN([Text]) > 0");
                    table.ForeignKey(
                        name: "FK_Messages_MessageThreads_OrganisationId_ThreadId",
                        columns: x => new { x.OrganisationId, x.ThreadId },
                        principalTable: "MessageThreads",
                        principalColumns: new[] { "OrganisationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_OrganisationId_ThreadId",
                table: "Messages",
                columns: new[] { "OrganisationId", "ThreadId" });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_ThreadId_SentAtUtc",
                table: "Messages",
                columns: new[] { "ThreadId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MessageThreads_ChildId",
                table: "MessageThreads",
                column: "ChildId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MessageThreads_OrganisationId_CentreId",
                table: "MessageThreads",
                columns: new[] { "OrganisationId", "CentreId" });

            migrationBuilder.CreateIndex(
                name: "IX_MessageThreads_OrganisationId_ChildId",
                table: "MessageThreads",
                columns: new[] { "OrganisationId", "ChildId" });

            // Messages are never changed or deleted once sent.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [dbo].[TR_Messages_AppendOnly] ON [dbo].[Messages]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51000, 'Messages are append-only: they can''t be changed or deleted once sent.', 1;
                END;
                """);

            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MessageThreads],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MessageThreads] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[MessageThreads] AFTER UPDATE,
                    ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Messages],
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Messages] AFTER INSERT,
                    ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Messages] AFTER UPDATE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER SECURITY POLICY [security].[TenantPolicy]
                    DROP FILTER PREDICATE ON [dbo].[MessageThreads],
                    DROP BLOCK PREDICATE ON [dbo].[MessageThreads] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[MessageThreads] AFTER UPDATE,
                    DROP FILTER PREDICATE ON [dbo].[Messages],
                    DROP BLOCK PREDICATE ON [dbo].[Messages] AFTER INSERT,
                    DROP BLOCK PREDICATE ON [dbo].[Messages] AFTER UPDATE;
                """);

            migrationBuilder.DropTable(
                name: "Messages");

            migrationBuilder.DropTable(
                name: "MessageThreads");
        }
    }
}
