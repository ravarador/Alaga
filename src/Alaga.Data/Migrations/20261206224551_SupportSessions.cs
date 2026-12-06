using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261206224551_SupportSessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SupportSessions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SupportUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SupportName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                OpenedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                EndsAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                EndedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EndedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupportSessions", x => x.Id);
                table.CheckConstraint("CK_SupportSessions_Ended", "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND LEN([EndedByName]) > 0)");
                table.CheckConstraint("CK_SupportSessions_EndsAfterOpening", "[EndsAtUtc] > [OpenedAtUtc]");
                table.CheckConstraint("CK_SupportSessions_Reason", "LEN([Reason]) > 0");
                table.CheckConstraint("CK_SupportSessions_SupportName", "LEN([SupportName]) > 0");
                table.ForeignKey(
                    name: "FK_SupportSessions_AspNetUsers_SupportUserId",
                    column: x => x.SupportUserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SupportSessions_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SupportSessions_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SupportStaff",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AddedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupportStaff", x => x.UserId);
                table.ForeignKey(
                    name: "FK_SupportStaff_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SupportSessions_OpenedAtUtc",
            table: "SupportSessions",
            column: "OpenedAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_SupportSessions_OrganisationId_CentreId",
            table: "SupportSessions",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_SupportSessions_OrganisationId_EndsAtUtc",
            table: "SupportSessions",
            columns: new[] { "OrganisationId", "EndsAtUtc" },
            filter: "[EndedAtUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_SupportSessions_SupportUserId_EndsAtUtc",
            table: "SupportSessions",
            columns: new[] { "SupportUserId", "EndsAtUtc" },
            filter: "[EndedAtUtc] IS NULL");

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_SupportSessions_Stays] ON [dbo].[SupportSessions]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF NOT EXISTS (SELECT 1 FROM inserted)
                    THROW 51000, 'A support session can''t be deleted.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted i JOIN deleted d ON d.[Id] = i.[Id]
                    WHERE d.[EndedAtUtc] IS NOT NULL
                       OR i.[OrganisationId] <> d.[OrganisationId] OR i.[CentreId] <> d.[CentreId]
                       OR i.[SupportUserId] <> d.[SupportUserId] OR i.[SupportName] <> d.[SupportName]
                       OR i.[Reason] <> d.[Reason] OR i.[OpenedAtUtc] <> d.[OpenedAtUtc] OR i.[EndsAtUtc] <> d.[EndsAtUtc])
                    THROW 51000, 'A support session is only ended, once.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SupportSessions],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SupportSessions] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[SupportSessions] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[SupportSessions],
                DROP BLOCK PREDICATE ON [dbo].[SupportSessions] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[SupportSessions] AFTER UPDATE;
            """);

        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_SupportSessions_Stays];");

        migrationBuilder.DropTable(
            name: "SupportSessions");

        migrationBuilder.DropTable(
            name: "SupportStaff");
    }
}
