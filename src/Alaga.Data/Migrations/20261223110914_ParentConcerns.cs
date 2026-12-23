using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 11: the log of parents' concerns, and within how many business days a centre
/// answers one. Both tables join the tenant policy (see RowLevelSecurity); a row in either is never changed
/// or deleted.
/// </summary>
public partial class _20261223110914_ParentConcerns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ConcernAnswerDays",
            table: "Centres",
            type: "int",
            nullable: false,
            defaultValue: 2);

        migrationBuilder.CreateTable(
            name: "ParentConcerns",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RaisedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Way = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                RaisedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                OwnerOnly = table.Column<bool>(type: "bit", nullable: false),
                AnswerDueOn = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ParentConcerns", x => x.Id);
                table.UniqueConstraint("AK_ParentConcerns_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_ParentConcerns_RecordedBy", "([Way] = 'InAlaga' AND [ContactId] IS NOT NULL AND [RecordedByName] IS NULL AND [RecordedByUserId] IS NULL) OR ([Way] <> 'InAlaga' AND [RecordedByName] IS NOT NULL AND LEN([RecordedByName]) > 0)");
                table.CheckConstraint("CK_ParentConcerns_Words", "LEN([RaisedByName]) > 0 AND LEN([Text]) > 0");
                table.ForeignKey(
                    name: "FK_ParentConcerns_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ParentConcerns_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ParentConcerns_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ParentConcernEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ConcernId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                Way = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                HappenedOn = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ParentConcernEntries", x => x.Id);
                table.CheckConstraint("CK_ParentConcernEntries_ByName", "LEN([ByName]) > 0");
                table.CheckConstraint("CK_ParentConcernEntries_Shape", "([Kind] IN ('Step', 'Reply') AND [Text] IS NOT NULL AND LEN([Text]) > 0 AND [Way] IS NULL) OR ([Kind] = 'Answer' AND [Text] IS NOT NULL AND LEN([Text]) > 0 AND [Way] IS NOT NULL) OR ([Kind] = 'Closed' AND ([Text] IS NULL OR LEN([Text]) > 0) AND [Way] IS NULL) OR ([Kind] IN ('Reopened', 'TakenBack') AND [Text] IS NULL AND [Way] IS NULL)");
                table.ForeignKey(
                    name: "FK_ParentConcernEntries_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ParentConcernEntries_ParentConcerns_OrganisationId_ConcernId",
                    columns: x => new { x.OrganisationId, x.ConcernId },
                    principalTable: "ParentConcerns",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Centres_ConcernAnswerDays",
            table: "Centres",
            sql: "[ConcernAnswerDays] >= 1 AND [ConcernAnswerDays] <= 10");

        migrationBuilder.CreateIndex(
            name: "IX_ParentConcernEntries_ConcernId_RecordedAtUtc",
            table: "ParentConcernEntries",
            columns: new[] { "ConcernId", "RecordedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ParentConcernEntries_OrganisationId_ConcernId",
            table: "ParentConcernEntries",
            columns: new[] { "OrganisationId", "ConcernId" });

        migrationBuilder.CreateIndex(
            name: "IX_ParentConcerns_CentreId_RaisedAtUtc",
            table: "ParentConcerns",
            columns: new[] { "CentreId", "RaisedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ParentConcerns_ContactId",
            table: "ParentConcerns",
            column: "ContactId");

        migrationBuilder.CreateIndex(
            name: "IX_ParentConcerns_OrganisationId_CentreId",
            table: "ParentConcerns",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ParentConcerns_OrganisationId_ChildId",
            table: "ParentConcerns",
            columns: new[] { "OrganisationId", "ChildId" });

        // What a parent raised, and what the centre did and answered, stay as they were written.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ParentConcerns_Stays] ON [dbo].[ParentConcerns]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'A parent''s concern can''t be changed or deleted.', 1;
            END;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ParentConcernEntries_Stays] ON [dbo].[ParentConcernEntries]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'What came of a parent''s concern can''t be changed or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ParentConcerns],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ParentConcerns] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ParentConcerns] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ParentConcernEntries],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ParentConcernEntries] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ParentConcernEntries] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[ParentConcerns],
                DROP BLOCK PREDICATE ON [dbo].[ParentConcerns] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ParentConcerns] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[ParentConcernEntries],
                DROP BLOCK PREDICATE ON [dbo].[ParentConcernEntries] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ParentConcernEntries] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ParentConcernEntries_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ParentConcerns_Stays];");

        migrationBuilder.DropTable(
            name: "ParentConcernEntries");

        migrationBuilder.DropTable(
            name: "ParentConcerns");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Centres_ConcernAnswerDays",
            table: "Centres");

        migrationBuilder.DropColumn(
            name: "ConcernAnswerDays",
            table: "Centres");
    }
}
