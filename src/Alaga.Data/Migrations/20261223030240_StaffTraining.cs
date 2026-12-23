using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 1: which policies a centre's staff are trained on, and who was trained on which
/// and when. The three tables join the tenant policy. A training is only ever taken back, once; what a
/// centre said about a policy, and who was in a training, are never changed or deleted.
/// </summary>
public partial class _20261223030240_StaffTraining : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CentrePolicies",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PolicyKey = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                IsUsed = table.Column<bool>(type: "bit", nullable: false),
                ChangedOn = table.Column<DateOnly>(type: "date", nullable: true),
                TrainedSince = table.Column<DateOnly>(type: "date", nullable: true),
                RepeatMonths = table.Column<int>(type: "int", nullable: true),
                Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CentrePolicies", x => x.Id);
                table.CheckConstraint("CK_CentrePolicies_Note", "[Note] IS NULL OR LEN([Note]) > 0");
                table.CheckConstraint("CK_CentrePolicies_PolicyKey", "LEN([PolicyKey]) > 0 AND CHARINDEX(' ', [PolicyKey]) = 0");
                table.CheckConstraint("CK_CentrePolicies_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_CentrePolicies_RepeatMonths", "[RepeatMonths] IS NULL OR [RepeatMonths] BETWEEN 1 AND 60");
                table.CheckConstraint("CK_CentrePolicies_Title", "[Title] IS NULL OR LEN([Title]) > 0");
                table.CheckConstraint("CK_CentrePolicies_Unused", "[IsUsed] = 1 OR ([ChangedOn] IS NULL AND [TrainedSince] IS NULL AND [RepeatMonths] IS NULL)");
                table.ForeignKey(
                    name: "FK_CentrePolicies_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CentrePolicies_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StaffTrainings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                HeldOn = table.Column<DateOnly>(type: "date", nullable: false),
                How = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Policies = table.Column<string>(type: "nvarchar(3000)", maxLength: 3000, nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TakenBackAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TakenBackByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StaffTrainings", x => x.Id);
                table.UniqueConstraint("AK_StaffTrainings_CentreId_Id", x => new { x.CentreId, x.Id });
                table.CheckConstraint("CK_StaffTrainings_How", "[How] IS NULL OR LEN([How]) > 0");
                table.CheckConstraint("CK_StaffTrainings_Policies", "LEN([Policies]) > 0");
                table.CheckConstraint("CK_StaffTrainings_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_StaffTrainings_TakenBack", "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
                table.ForeignKey(
                    name: "FK_StaffTrainings_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffTrainings_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StaffTrainingPeople",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TrainingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StaffTrainingPeople", x => x.Id);
                table.ForeignKey(
                    name: "FK_StaffTrainingPeople_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffTrainingPeople_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffTrainingPeople_StaffTrainings_CentreId_TrainingId",
                    columns: x => new { x.CentreId, x.TrainingId },
                    principalTable: "StaffTrainings",
                    principalColumns: new[] { "CentreId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StaffTrainingPeople_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CentrePolicies_CentreId_PolicyKey_RecordedAtUtc",
            table: "CentrePolicies",
            columns: new[] { "CentreId", "PolicyKey", "RecordedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_CentrePolicies_OrganisationId_CentreId",
            table: "CentrePolicies",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffTrainingPeople_CentreId_TrainingId",
            table: "StaffTrainingPeople",
            columns: new[] { "CentreId", "TrainingId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffTrainingPeople_OrganisationId_CentreId",
            table: "StaffTrainingPeople",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffTrainingPeople_OrganisationId_StaffMemberId",
            table: "StaffTrainingPeople",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffTrainingPeople_TrainingId_StaffMemberId",
            table: "StaffTrainingPeople",
            columns: new[] { "TrainingId", "StaffMemberId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StaffTrainings_CentreId_HeldOn",
            table: "StaffTrainings",
            columns: new[] { "CentreId", "HeldOn" });

        migrationBuilder.CreateIndex(
            name: "IX_StaffTrainings_OrganisationId_CentreId",
            table: "StaffTrainings",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_CentrePolicies_Stays] ON [dbo].[CentrePolicies]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'What a centre said about a policy can''t be changed or deleted; record what it says now.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_StaffTrainings_TakenBackOnce] ON [dbo].[StaffTrainings]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'A training is taken back once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [HeldOn], [How], [Policies], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [HeldOn], [How], [Policies], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'A training can''t be changed or deleted, only taken back.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_StaffTrainingPeople_Stays] ON [dbo].[StaffTrainingPeople]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'Who was in a training can''t be changed or deleted; take the training back and record it again.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentrePolicies],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentrePolicies] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentrePolicies] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffTrainings],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffTrainings] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffTrainings] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffTrainingPeople],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffTrainingPeople] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[StaffTrainingPeople] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[CentrePolicies],
                DROP BLOCK PREDICATE ON [dbo].[CentrePolicies] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[CentrePolicies] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[StaffTrainings],
                DROP BLOCK PREDICATE ON [dbo].[StaffTrainings] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[StaffTrainings] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[StaffTrainingPeople],
                DROP BLOCK PREDICATE ON [dbo].[StaffTrainingPeople] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[StaffTrainingPeople] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_StaffTrainingPeople_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_StaffTrainings_TakenBackOnce];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_CentrePolicies_Stays];");

        migrationBuilder.DropTable(
            name: "CentrePolicies");

        migrationBuilder.DropTable(
            name: "StaffTrainingPeople");

        migrationBuilder.DropTable(
            name: "StaffTrainings");
    }
}
