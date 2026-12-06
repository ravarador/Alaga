using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.5, task 3: emergency roll calls and who was present when each started. A roll call
/// ends once and a person is marked accounted for once; neither is deleted. In the tenant policy.
/// </summary>
public partial class _20261206101136_EmergencyRollCalls : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EmergencyRollCalls",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                StartedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                EndedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EndedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmergencyRollCalls", x => x.Id);
                table.UniqueConstraint("AK_EmergencyRollCalls_CentreId_Id", x => new { x.CentreId, x.Id });
                table.CheckConstraint("CK_EmergencyRollCalls_Ended", "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND LEN([EndedByName]) > 0)");
                table.CheckConstraint("CK_EmergencyRollCalls_Reason", "LEN([Reason]) > 0");
                table.CheckConstraint("CK_EmergencyRollCalls_StartedByName", "LEN([StartedByName]) > 0");
                table.ForeignKey(
                    name: "FK_EmergencyRollCalls_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EmergencyRollCalls_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "EmergencyRollCallEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RollCallId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                PersonId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(201)", maxLength: 201, nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RoomName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AccountedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                AccountedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmergencyRollCallEntries", x => x.Id);
                table.CheckConstraint("CK_EmergencyRollCallEntries_Accounted", "([AccountedAtUtc] IS NULL AND [AccountedByName] IS NULL) OR ([AccountedAtUtc] IS NOT NULL AND LEN([AccountedByName]) > 0)");
                table.CheckConstraint("CK_EmergencyRollCallEntries_Name", "LEN([Name]) > 0");
                table.ForeignKey(
                    name: "FK_EmergencyRollCallEntries_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EmergencyRollCallEntries_EmergencyRollCalls_CentreId_RollCallId",
                    columns: x => new { x.CentreId, x.RollCallId },
                    principalTable: "EmergencyRollCalls",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EmergencyRollCallEntries_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EmergencyRollCallEntries_CentreId_RollCallId",
            table: "EmergencyRollCallEntries",
            columns: new[] { "CentreId", "RollCallId" });

        migrationBuilder.CreateIndex(
            name: "IX_EmergencyRollCallEntries_OrganisationId_CentreId",
            table: "EmergencyRollCallEntries",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_EmergencyRollCallEntries_RollCallId_Kind_PersonId",
            table: "EmergencyRollCallEntries",
            columns: new[] { "RollCallId", "Kind", "PersonId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmergencyRollCalls_CentreId_StartedAtUtc",
            table: "EmergencyRollCalls",
            columns: new[] { "CentreId", "StartedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_EmergencyRollCalls_OrganisationId_CentreId",
            table: "EmergencyRollCalls",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_EmergencyRollCalls_EndedOnce] ON [dbo].[EmergencyRollCalls]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF NOT EXISTS (SELECT 1 FROM inserted)
                    THROW 51000, 'An emergency roll call can''t be deleted.', 1;
                IF EXISTS (SELECT 1 FROM deleted WHERE [EndedAtUtc] IS NOT NULL)
                    THROW 51000, 'An emergency roll call that has ended can''t be changed.', 1;
                IF EXISTS (
                    SELECT 1 FROM deleted d JOIN inserted i ON i.[Id] = d.[Id]
                    WHERE i.[OrganisationId] <> d.[OrganisationId] OR i.[CentreId] <> d.[CentreId] OR i.[Reason] <> d.[Reason]
                        OR i.[StartedAtUtc] <> d.[StartedAtUtc] OR i.[StartedByName] <> d.[StartedByName])
                    THROW 51000, 'An emergency roll call only ends; nothing else about it changes.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_EmergencyRollCallEntries_AccountedOnce] ON [dbo].[EmergencyRollCallEntries]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF NOT EXISTS (SELECT 1 FROM inserted)
                    THROW 51000, 'A person on an emergency roll call can''t be deleted.', 1;
                IF EXISTS (SELECT 1 FROM deleted WHERE [AccountedAtUtc] IS NOT NULL)
                    THROW 51000, 'Someone accounted for on an emergency roll call stays accounted for.', 1;
                IF EXISTS (
                    SELECT 1 FROM deleted d JOIN inserted i ON i.[Id] = d.[Id]
                    WHERE i.[OrganisationId] <> d.[OrganisationId] OR i.[CentreId] <> d.[CentreId] OR i.[RollCallId] <> d.[RollCallId]
                        OR i.[Kind] <> d.[Kind] OR i.[PersonId] <> d.[PersonId] OR i.[Name] <> d.[Name]
                        OR ISNULL(CONVERT(nvarchar(36), i.[RoomId]), N'') <> ISNULL(CONVERT(nvarchar(36), d.[RoomId]), N'')
                        OR ISNULL(i.[RoomName], N'') <> ISNULL(d.[RoomName], N''))
                    THROW 51000, 'A person on an emergency roll call is only marked accounted for; nothing else changes.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EmergencyRollCalls],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EmergencyRollCalls] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EmergencyRollCalls] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EmergencyRollCallEntries],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EmergencyRollCallEntries] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[EmergencyRollCallEntries] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[EmergencyRollCalls],
                DROP BLOCK PREDICATE ON [dbo].[EmergencyRollCalls] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[EmergencyRollCalls] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[EmergencyRollCallEntries],
                DROP BLOCK PREDICATE ON [dbo].[EmergencyRollCallEntries] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[EmergencyRollCallEntries] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_EmergencyRollCallEntries_AccountedOnce];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_EmergencyRollCalls_EndedOnce];");

        migrationBuilder.DropTable(
            name: "EmergencyRollCallEntries");

        migrationBuilder.DropTable(
            name: "EmergencyRollCalls");
    }
}
