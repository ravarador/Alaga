using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 4.3, task 3: children's moves to another centre on a chosen day, kept as a history
/// in the tenant policy. A move is never deleted, and is only made or cancelled once.
/// </summary>
public partial class _20261206153120_ChildMoves : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ChildMoves",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FromCentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ToCentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ToRoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MovesOn = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                MovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CancelledByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChildMoves", x => x.Id);
                table.CheckConstraint("CK_ChildMoves_AnotherCentre", "[FromCentreId] <> [ToCentreId]");
                table.CheckConstraint("CK_ChildMoves_MadeOrCancelled", "([MovedAtUtc] IS NULL OR [CancelledAtUtc] IS NULL) AND (([CancelledAtUtc] IS NULL AND [CancelledByName] IS NULL) OR ([CancelledAtUtc] IS NOT NULL AND LEN([CancelledByName]) > 0))");
                table.CheckConstraint("CK_ChildMoves_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_ChildMoves_Centres_OrganisationId_FromCentreId",
                    columns: x => new { x.OrganisationId, x.FromCentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildMoves_Centres_OrganisationId_ToCentreId",
                    columns: x => new { x.OrganisationId, x.ToCentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildMoves_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildMoves_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildMoves_Rooms_ToCentreId_ToRoomId",
                    columns: x => new { x.ToCentreId, x.ToRoomId },
                    principalTable: "Rooms",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ChildMoves_MovesOn",
            table: "ChildMoves",
            column: "MovesOn",
            filter: "[MovedAtUtc] IS NULL AND [CancelledAtUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ChildMoves_OnePending",
            table: "ChildMoves",
            column: "ChildId",
            unique: true,
            filter: "[MovedAtUtc] IS NULL AND [CancelledAtUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ChildMoves_OrganisationId_ChildId",
            table: "ChildMoves",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildMoves_OrganisationId_FromCentreId",
            table: "ChildMoves",
            columns: new[] { "OrganisationId", "FromCentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildMoves_OrganisationId_ToCentreId",
            table: "ChildMoves",
            columns: new[] { "OrganisationId", "ToCentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildMoves_ToCentreId_ToRoomId",
            table: "ChildMoves",
            columns: new[] { "ToCentreId", "ToRoomId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ChildMoves_Stays] ON [dbo].[ChildMoves]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF NOT EXISTS (SELECT 1 FROM inserted)
                    THROW 51000, 'A move to another centre can''t be deleted.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted i JOIN deleted d ON d.[Id] = i.[Id]
                    WHERE d.[MovedAtUtc] IS NOT NULL OR d.[CancelledAtUtc] IS NOT NULL
                       OR i.[OrganisationId] <> d.[OrganisationId] OR i.[ChildId] <> d.[ChildId]
                       OR i.[FromCentreId] <> d.[FromCentreId] OR i.[ToCentreId] <> d.[ToCentreId] OR i.[ToRoomId] <> d.[ToRoomId]
                       OR i.[MovesOn] <> d.[MovesOn] OR i.[RecordedAtUtc] <> d.[RecordedAtUtc] OR i.[RecordedByName] <> d.[RecordedByName])
                    THROW 51000, 'A move to another centre is only made or cancelled, once.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildMoves],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildMoves] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildMoves] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[ChildMoves],
                DROP BLOCK PREDICATE ON [dbo].[ChildMoves] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ChildMoves] AFTER UPDATE;
            """);

        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ChildMoves_Stays];");

        migrationBuilder.DropTable(
            name: "ChildMoves");
    }
}
