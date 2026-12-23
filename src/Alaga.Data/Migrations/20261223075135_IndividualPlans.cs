using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 6: individualized plans, the parents' agreement to them, and which staff read
/// them. The new tables join the tenant policy. What a plan says never changes, because a parent agreed
/// to it and staff read it; neither does an agreement or a reading.
/// </summary>
public partial class _20261223075135_IndividualPlans : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IndividualPlans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SevereAllergy = table.Column<bool>(type: "bit", nullable: false),
                MedicalNeed = table.Column<bool>(type: "bit", nullable: false),
                Condition = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                Signs = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Steps = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Medication = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                CarriedBy = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                Prevention = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Devices = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Supports = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Away = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Consulted = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                MedicationExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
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
                table.PrimaryKey("PK_IndividualPlans", x => x.Id);
                table.UniqueConstraint("AK_IndividualPlans_ChildId_Id", x => new { x.ChildId, x.Id });
                table.UniqueConstraint("AK_IndividualPlans_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_IndividualPlans_CreatedByName", "LEN([CreatedByName]) > 0");
                table.CheckConstraint("CK_IndividualPlans_Ended", "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedByName] IS NOT NULL AND LEN([EndedByName]) > 0)");
                table.CheckConstraint("CK_IndividualPlans_Expires", "[MedicationExpiresOn] IS NULL OR [Medication] IS NOT NULL");
                table.CheckConstraint("CK_IndividualPlans_For", "[SevereAllergy] = 1 OR [MedicalNeed] = 1");
                table.CheckConstraint("CK_IndividualPlans_Words", "LEN([Condition]) > 0 AND LEN([Signs]) > 0 AND LEN([Steps]) > 0 AND ([Medication] IS NULL OR LEN([Medication]) > 0) AND ([CarriedBy] IS NULL OR LEN([CarriedBy]) > 0) AND ([Prevention] IS NULL OR LEN([Prevention]) > 0) AND ([Devices] IS NULL OR LEN([Devices]) > 0) AND ([Supports] IS NULL OR LEN([Supports]) > 0) AND ([Away] IS NULL OR LEN([Away]) > 0) AND ([Consulted] IS NULL OR LEN([Consulted]) > 0) AND ([Note] IS NULL OR LEN([Note]) > 0)");
                table.ForeignKey(
                    name: "FK_IndividualPlans_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndividualPlans_IndividualPlans_ChildId_ReplacesId",
                    columns: x => new { x.ChildId, x.ReplacesId },
                    principalTable: "IndividualPlans",
                    principalColumns: new[] { "ChildId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndividualPlans_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndividualPlanAgreements",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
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
                table.PrimaryKey("PK_IndividualPlanAgreements", x => x.Id);
                table.CheckConstraint("CK_IndividualPlanAgreements_RecordedBy", "([SignedByUserId] IS NOT NULL AND [RecordedByName] IS NULL AND [RecordedByUserId] IS NULL) OR ([SignedByUserId] IS NULL AND [RecordedByName] IS NOT NULL AND LEN([RecordedByName]) > 0)");
                table.CheckConstraint("CK_IndividualPlanAgreements_Signed", "LEN([SignedByName]) > 0 AND ([SignedByRelationship] IS NULL OR LEN([SignedByRelationship]) > 0)");
                table.ForeignKey(
                    name: "FK_IndividualPlanAgreements_IndividualPlans_OrganisationId_PlanId",
                    columns: x => new { x.OrganisationId, x.PlanId },
                    principalTable: "IndividualPlans",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndividualPlanAgreements_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndividualPlanReadings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ReadAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndividualPlanReadings", x => x.Id);
                table.CheckConstraint("CK_IndividualPlanReadings_RecordedByName", "[RecordedByName] IS NULL OR LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_IndividualPlanReadings_IndividualPlans_OrganisationId_PlanId",
                    columns: x => new { x.OrganisationId, x.PlanId },
                    principalTable: "IndividualPlans",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndividualPlanReadings_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndividualPlanReadings_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlanAgreements_OrganisationId_PlanId",
            table: "IndividualPlanAgreements",
            columns: new[] { "OrganisationId", "PlanId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlanReadings_OrganisationId_PlanId",
            table: "IndividualPlanReadings",
            columns: new[] { "OrganisationId", "PlanId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlanReadings_OrganisationId_StaffMemberId",
            table: "IndividualPlanReadings",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlanReadings_PlanId_StaffMemberId",
            table: "IndividualPlanReadings",
            columns: new[] { "PlanId", "StaffMemberId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlans_ChildId_ReplacesId",
            table: "IndividualPlans",
            columns: new[] { "ChildId", "ReplacesId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlans_OneAtATime",
            table: "IndividualPlans",
            column: "ChildId",
            unique: true,
            filter: "[EndedAtUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlans_OrganisationId_ChildId",
            table: "IndividualPlans",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndividualPlans_ReplacesId",
            table: "IndividualPlans",
            column: "ReplacesId",
            unique: true,
            filter: "[ReplacesId] IS NOT NULL");

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_IndividualPlans_Stays] ON [dbo].[IndividualPlans]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [EndedAtUtc] IS NOT NULL)
                    THROW 51000, 'An individualized plan that has ended can''t be changed.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [ChildId], [SevereAllergy], [MedicalNeed], [Condition], [Signs], [Steps], [Medication], [CarriedBy],
                        [Prevention], [Devices], [Supports], [Away], [Consulted], [Note], [ReplacesId], [CreatedAtUtc], [CreatedByName], [CreatedByUserId] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [ChildId], [SevereAllergy], [MedicalNeed], [Condition], [Signs], [Steps], [Medication], [CarriedBy],
                        [Prevention], [Devices], [Supports], [Away], [Consulted], [Note], [ReplacesId], [CreatedAtUtc], [CreatedByName], [CreatedByUserId] FROM inserted)
                    THROW 51000, 'A parent agrees to what an individualized plan says and staff read it, so it can''t be changed or deleted, only ended.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_IndividualPlanAgreements_Stays] ON [dbo].[IndividualPlanAgreements]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted)
                    THROW 51000, 'A parent''s agreement to a plan is never changed or deleted: agreeing again is a new row.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_IndividualPlanReadings_Stays] ON [dbo].[IndividualPlanReadings]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted)
                    THROW 51000, 'That a staff member read a plan is never changed or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlans],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlans] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlans] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlanAgreements],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlanAgreements] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlanAgreements] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlanReadings],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlanReadings] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[IndividualPlanReadings] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[IndividualPlanReadings],
                DROP BLOCK PREDICATE ON [dbo].[IndividualPlanReadings] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[IndividualPlanReadings] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[IndividualPlanAgreements],
                DROP BLOCK PREDICATE ON [dbo].[IndividualPlanAgreements] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[IndividualPlanAgreements] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[IndividualPlans],
                DROP BLOCK PREDICATE ON [dbo].[IndividualPlans] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[IndividualPlans] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_IndividualPlanReadings_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_IndividualPlanAgreements_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_IndividualPlans_Stays];");

        migrationBuilder.DropTable(
            name: "IndividualPlanAgreements");

        migrationBuilder.DropTable(
            name: "IndividualPlanReadings");

        migrationBuilder.DropTable(
            name: "IndividualPlans");
    }
}
