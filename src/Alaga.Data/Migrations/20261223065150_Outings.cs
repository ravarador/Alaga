using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 5: outings, the rooms that go, and what each child's parent said. The new
/// tables join the tenant policy. What an outing says never changes, because parents signed it, and
/// neither does an answer.
/// </summary>
public partial class _20261223065150_Outings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Outings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Place = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Activity = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                Day = table.Column<DateOnly>(type: "date", nullable: true),
                LeavesAt = table.Column<TimeOnly>(type: "time", nullable: true),
                BackAt = table.Column<TimeOnly>(type: "time", nullable: true),
                HowOften = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Transportation = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Supervision = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Contact = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                ReplacesId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RemindedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EndedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EndedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Outings", x => x.Id);
                table.UniqueConstraint("AK_Outings_CentreId_Id", x => new { x.CentreId, x.Id });
                table.UniqueConstraint("AK_Outings_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_Outings_CreatedByName", "LEN([CreatedByName]) > 0");
                table.CheckConstraint("CK_Outings_Ended", "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedByName] IS NOT NULL AND LEN([EndedByName]) > 0)");
                table.CheckConstraint("CK_Outings_Shape", "([Kind] = 'OneDay' AND [Day] IS NOT NULL AND [LeavesAt] IS NOT NULL AND [BackAt] IS NOT NULL AND [BackAt] > [LeavesAt] AND [HowOften] IS NULL) OR ([Kind] = 'Regular' AND [Day] IS NULL AND [LeavesAt] IS NULL AND [BackAt] IS NULL AND [HowOften] IS NOT NULL AND LEN([HowOften]) > 0)");
                table.CheckConstraint("CK_Outings_Words", "LEN([Place]) > 0 AND LEN([Activity]) > 0 AND LEN([Transportation]) > 0 AND LEN([Supervision]) > 0 AND LEN([Contact]) > 0 AND ([Note] IS NULL OR LEN([Note]) > 0)");
                table.ForeignKey(
                    name: "FK_Outings_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Outings_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Outings_Outings_CentreId_ReplacesId",
                    columns: x => new { x.CentreId, x.ReplacesId },
                    principalTable: "Outings",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OutingConsents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OutingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MayGo = table.Column<bool>(type: "bit", nullable: false),
                SignedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                SignedByRelationship = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                SignedOn = table.Column<DateOnly>(type: "date", nullable: false),
                SignedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutingConsents", x => x.Id);
                table.CheckConstraint("CK_OutingConsents_RecordedBy", "([SignedByUserId] IS NOT NULL AND [RecordedByName] IS NULL AND [RecordedByUserId] IS NULL) OR ([SignedByUserId] IS NULL AND [RecordedByName] IS NOT NULL AND LEN([RecordedByName]) > 0)");
                table.CheckConstraint("CK_OutingConsents_Signed", "LEN([SignedByName]) > 0 AND ([SignedByRelationship] IS NULL OR LEN([SignedByRelationship]) > 0)");
                table.ForeignKey(
                    name: "FK_OutingConsents_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OutingConsents_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OutingConsents_Outings_OrganisationId_OutingId",
                    columns: x => new { x.OrganisationId, x.OutingId },
                    principalTable: "Outings",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OutingRooms",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OutingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutingRooms", x => x.Id);
                table.ForeignKey(
                    name: "FK_OutingRooms_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OutingRooms_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OutingRooms_Outings_CentreId_OutingId",
                    columns: x => new { x.CentreId, x.OutingId },
                    principalTable: "Outings",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OutingRooms_Rooms_CentreId_RoomId",
                    columns: x => new { x.CentreId, x.RoomId },
                    principalTable: "Rooms",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OutingConsents_OrganisationId_ChildId",
            table: "OutingConsents",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutingConsents_OrganisationId_OutingId",
            table: "OutingConsents",
            columns: new[] { "OrganisationId", "OutingId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutingConsents_OutingId_ChildId",
            table: "OutingConsents",
            columns: new[] { "OutingId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutingRooms_CentreId_OutingId",
            table: "OutingRooms",
            columns: new[] { "CentreId", "OutingId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutingRooms_CentreId_RoomId",
            table: "OutingRooms",
            columns: new[] { "CentreId", "RoomId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutingRooms_OrganisationId_CentreId",
            table: "OutingRooms",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutingRooms_OutingId_RoomId",
            table: "OutingRooms",
            columns: new[] { "OutingId", "RoomId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Outings_CentreId_Day",
            table: "Outings",
            columns: new[] { "CentreId", "Day" });

        migrationBuilder.CreateIndex(
            name: "IX_Outings_CentreId_ReplacesId",
            table: "Outings",
            columns: new[] { "CentreId", "ReplacesId" });

        migrationBuilder.CreateIndex(
            name: "IX_Outings_OrganisationId_CentreId",
            table: "Outings",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_Outings_ReplacesId",
            table: "Outings",
            column: "ReplacesId",
            unique: true,
            filter: "[ReplacesId] IS NOT NULL");

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_Outings_Stays] ON [dbo].[Outings]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [EndedAtUtc] IS NOT NULL)
                    THROW 51000, 'An outing that has ended can''t be changed.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [Kind], [Place], [Activity], [Day], [LeavesAt], [BackAt], [HowOften],
                        [Transportation], [Supervision], [Contact], [Note], [ReplacesId], [CreatedAtUtc], [CreatedByName], [CreatedByUserId] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [Kind], [Place], [Activity], [Day], [LeavesAt], [BackAt], [HowOften],
                        [Transportation], [Supervision], [Contact], [Note], [ReplacesId], [CreatedAtUtc], [CreatedByName], [CreatedByUserId] FROM inserted)
                    THROW 51000, 'Parents sign what an outing says, so it can''t be changed or deleted, only ended.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_OutingConsents_Stays] ON [dbo].[OutingConsents]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted)
                    THROW 51000, 'What a parent signed about an outing is never changed or deleted: a new answer is a new row.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Outings],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Outings] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Outings] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[OutingRooms],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[OutingRooms] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[OutingRooms] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[OutingConsents],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[OutingConsents] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[OutingConsents] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[OutingConsents],
                DROP BLOCK PREDICATE ON [dbo].[OutingConsents] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[OutingConsents] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[OutingRooms],
                DROP BLOCK PREDICATE ON [dbo].[OutingRooms] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[OutingRooms] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[Outings],
                DROP BLOCK PREDICATE ON [dbo].[Outings] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[Outings] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_OutingConsents_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_Outings_Stays];");

        migrationBuilder.DropTable(
            name: "OutingConsents");

        migrationBuilder.DropTable(
            name: "OutingRooms");

        migrationBuilder.DropTable(
            name: "Outings");
    }
}
