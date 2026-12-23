using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 2: what families say about a day (away, late, or who picks their child up), the
/// times nobody answered, and which such word a child was released on. The new table joins the tenant
/// policy, and its rows are only ever taken back, once.
/// </summary>
public partial class _20261223035125_AttendanceNotices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PickedUpByNoticeId",
            table: "AttendanceEvents",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AttendanceNotices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                FirstDay = table.Column<DateOnly>(type: "date", nullable: false),
                LastDay = table.Column<DateOnly>(type: "date", nullable: false),
                At = table.Column<TimeOnly>(type: "time", nullable: true),
                Reason = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                PersonName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PersonRelationship = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                PersonPhone = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                ToldBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Heard = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                TabletId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RecordedByStaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                TakenBackAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TakenBackByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                TakenBackFrom = table.Column<DateOnly>(type: "date", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AttendanceNotices", x => x.Id);
                table.UniqueConstraint("AK_AttendanceNotices_ChildId_Id", x => new { x.ChildId, x.Id });
                table.CheckConstraint("CK_AttendanceNotices_Days", "[LastDay] = [FirstDay] OR ([Kind] = 'Away' AND [LastDay] > [FirstDay])");
                table.CheckConstraint("CK_AttendanceNotices_Note", "[Note] IS NULL OR LEN([Note]) > 0");
                table.CheckConstraint("CK_AttendanceNotices_Person", "([PersonName] IS NULL AND [PersonRelationship] IS NULL AND [PersonPhone] IS NULL) OR ([PersonName] IS NOT NULL AND LEN([PersonName]) > 0 AND [PersonRelationship] IS NOT NULL AND LEN([PersonRelationship]) > 0 AND ([PersonPhone] IS NULL OR LEN([PersonPhone]) > 0))");
                table.CheckConstraint("CK_AttendanceNotices_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_AttendanceNotices_Shape", "([Kind] = 'Away' AND [Reason] IS NOT NULL AND [At] IS NULL AND [PersonName] IS NULL) OR ([Kind] = 'Late' AND [Reason] IS NULL AND [At] IS NOT NULL AND [PersonName] IS NULL) OR ([Kind] = 'Pickup' AND [Reason] IS NULL AND ([At] IS NOT NULL OR [PersonName] IS NOT NULL)) OR ([Kind] = 'NoAnswer' AND [Reason] IS NULL AND [At] IS NOT NULL AND [PersonName] IS NULL)");
                table.CheckConstraint("CK_AttendanceNotices_TakenBack", "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL AND [TakenBackFrom] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0 AND [TakenBackFrom] IS NOT NULL AND [TakenBackFrom] >= [FirstDay] AND [TakenBackFrom] <= [LastDay])");
                table.CheckConstraint("CK_AttendanceNotices_ToldBy", "([Kind] = 'NoAnswer' AND [ToldBy] IS NULL AND [Heard] IS NULL) OR ([Kind] <> 'NoAnswer' AND [ToldBy] IS NOT NULL AND LEN([ToldBy]) > 0 AND [Heard] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_AttendanceNotices_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AttendanceNotices_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AttendanceNotices_ClassroomTablets_CentreId_TabletId",
                    columns: x => new { x.CentreId, x.TabletId },
                    principalTable: "ClassroomTablets",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AttendanceNotices_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AttendanceNotices_Staff_OrganisationId_RecordedByStaffMemberId",
                    columns: x => new { x.OrganisationId, x.RecordedByStaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AttendanceEvents_ChildId_PickedUpByNoticeId",
            table: "AttendanceEvents",
            columns: new[] { "ChildId", "PickedUpByNoticeId" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_AttendanceEvents_PickedUpByNotice",
            table: "AttendanceEvents",
            sql: "[PickedUpByNoticeId] IS NULL OR ([Kind] = 'ChildCheckedOut' AND [PickedUpByContactId] IS NULL AND [LeftFor] IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_AttendanceNotices_CentreId_LastDay_FirstDay",
            table: "AttendanceNotices",
            columns: new[] { "CentreId", "LastDay", "FirstDay" });

        migrationBuilder.CreateIndex(
            name: "IX_AttendanceNotices_CentreId_TabletId",
            table: "AttendanceNotices",
            columns: new[] { "CentreId", "TabletId" });

        migrationBuilder.CreateIndex(
            name: "IX_AttendanceNotices_OrganisationId_CentreId",
            table: "AttendanceNotices",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_AttendanceNotices_OrganisationId_ChildId",
            table: "AttendanceNotices",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_AttendanceNotices_OrganisationId_RecordedByStaffMemberId",
            table: "AttendanceNotices",
            columns: new[] { "OrganisationId", "RecordedByStaffMemberId" });

        migrationBuilder.AddForeignKey(
            name: "FK_AttendanceEvents_AttendanceNotices_ChildId_PickedUpByNoticeId",
            table: "AttendanceEvents",
            columns: new[] { "ChildId", "PickedUpByNoticeId" },
            principalTable: "AttendanceNotices",
            principalColumns: new[] { "ChildId", "Id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_AttendanceNotices_TakenBackOnce] ON [dbo].[AttendanceNotices]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'What a family said is taken back once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [ChildId], [Kind], [FirstDay], [LastDay], [At], [Reason], [PersonName], [PersonRelationship], [PersonPhone],
                        [Note], [ToldBy], [Heard], [RecordedAtUtc], [RecordedByName], [RecordedByUserId], [TabletId], [RecordedByStaffMemberId] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [ChildId], [Kind], [FirstDay], [LastDay], [At], [Reason], [PersonName], [PersonRelationship], [PersonPhone],
                        [Note], [ToldBy], [Heard], [RecordedAtUtc], [RecordedByName], [RecordedByUserId], [TabletId], [RecordedByStaffMemberId] FROM inserted)
                    THROW 51000, 'What a family said can''t be changed or deleted, only taken back.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AttendanceNotices],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AttendanceNotices] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[AttendanceNotices] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[AttendanceNotices],
                DROP BLOCK PREDICATE ON [dbo].[AttendanceNotices] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[AttendanceNotices] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_AttendanceNotices_TakenBackOnce];");

        migrationBuilder.DropForeignKey(
            name: "FK_AttendanceEvents_AttendanceNotices_ChildId_PickedUpByNoticeId",
            table: "AttendanceEvents");

        migrationBuilder.DropTable(
            name: "AttendanceNotices");

        migrationBuilder.DropIndex(
            name: "IX_AttendanceEvents_ChildId_PickedUpByNoticeId",
            table: "AttendanceEvents");

        migrationBuilder.DropCheckConstraint(
            name: "CK_AttendanceEvents_PickedUpByNotice",
            table: "AttendanceEvents");

        migrationBuilder.DropColumn(
            name: "PickedUpByNoticeId",
            table: "AttendanceEvents");
    }
}
