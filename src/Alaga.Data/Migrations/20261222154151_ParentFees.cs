using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Alberta plan, tasks 12 and 13: what a centre charges for care and for optional services, each price
/// from a month; and how each child is billed: who pays and which fee, the services the family chose, and
/// their subsidy. The five tables join the tenant policy, and nothing in them is changed in place, so an
/// earlier month keeps what applied to it. Beside them, the province's own limits on what a centre with its
/// grant may charge.
/// </summary>
public partial class _20261222154151_ParentFees : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "HasNoGrant",
            table: "Centres",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "CentreFees",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                IsEachTime = table.Column<bool>(type: "bit", nullable: false),
                LastMonth = table.Column<DateOnly>(type: "date", nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CentreFees", x => x.Id);
                table.UniqueConstraint("AK_CentreFees_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_CentreFees_IsEachTime", "[IsEachTime] = 0 OR [Kind] NOT IN ('FullTime', 'PartTime', 'UnderFiftyHours', 'OutOfSchool', 'Preschool')");
                table.CheckConstraint("CK_CentreFees_LastMonth", "[LastMonth] IS NULL OR DAY([LastMonth]) = 1");
                table.CheckConstraint("CK_CentreFees_Name", "([Kind] IN ('FullTime', 'PartTime', 'UnderFiftyHours') AND [Name] IS NULL) OR ([Kind] NOT IN ('FullTime', 'PartTime', 'UnderFiftyHours') AND [Name] IS NOT NULL AND LEN([Name]) > 0)");
                table.CheckConstraint("CK_CentreFees_RecordedByName", "LEN([RecordedByName]) > 0");
                table.ForeignKey(
                    name: "FK_CentreFees_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CentreFees_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ChildSubsidies",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FirstMonth = table.Column<DateOnly>(type: "date", nullable: false),
                LastMonth = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TakenBackAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TakenBackByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChildSubsidies", x => x.Id);
                table.CheckConstraint("CK_ChildSubsidies_Amount", "[Amount] > 0 AND [Amount] <= 5000");
                table.CheckConstraint("CK_ChildSubsidies_Months", "DAY([FirstMonth]) = 1 AND DAY([LastMonth]) = 1 AND [LastMonth] >= [FirstMonth]");
                table.CheckConstraint("CK_ChildSubsidies_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_ChildSubsidies_TakenBack", "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
                table.ForeignKey(
                    name: "FK_ChildSubsidies_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildSubsidies_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ParentFeeRules",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Province = table.Column<string>(type: "nchar(2)", fixedLength: true, maxLength: 2, nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                FullTimeLimit = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                PartTimeLimit = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                PreschoolReduction = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                Source = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ParentFeeRules", x => x.Id);
                table.CheckConstraint("CK_ParentFeeRules_Amounts", "[PartTimeLimit] > 0 AND [FullTimeLimit] >= [PartTimeLimit] AND [PreschoolReduction] >= 0");
                table.CheckConstraint("CK_ParentFeeRules_EffectiveDates", "DAY([EffectiveFrom]) = 1 AND ([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom])");
            });

        migrationBuilder.CreateTable(
            name: "ChildBillings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                PayerContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                FeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                OwnAmount = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: true),
                NoInvoice = table.Column<bool>(type: "bit", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                LastDay = table.Column<DateOnly>(type: "date", nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChildBillings", x => x.Id);
                table.CheckConstraint("CK_ChildBillings_OwnAmount", "[OwnAmount] IS NULL OR [OwnAmount] BETWEEN 0 AND 5000");
                table.CheckConstraint("CK_ChildBillings_Reason", "([OwnAmount] IS NULL AND [NoInvoice] = 0) OR ([Reason] IS NOT NULL AND LEN([Reason]) > 0)");
                table.CheckConstraint("CK_ChildBillings_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_ChildBillings_StartsOn", "DAY([StartsOn]) = 1");
                table.ForeignKey(
                    name: "FK_ChildBillings_CentreFees_OrganisationId_FeeId",
                    columns: x => new { x.OrganisationId, x.FeeId },
                    principalTable: "CentreFees",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildBillings_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildBillings_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildBillings_Contacts_OrganisationId_PayerContactId",
                    columns: x => new { x.OrganisationId, x.PayerContactId },
                    principalTable: "Contacts",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildBillings_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FeePrices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FeePrices", x => x.Id);
                table.CheckConstraint("CK_FeePrices_Amount", "[Amount] BETWEEN 0 AND 5000");
                table.CheckConstraint("CK_FeePrices_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_FeePrices_StartsOn", "DAY([StartsOn]) = 1");
                table.ForeignKey(
                    name: "FK_FeePrices_CentreFees_OrganisationId_FeeId",
                    columns: x => new { x.OrganisationId, x.FeeId },
                    principalTable: "CentreFees",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FeePrices_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ServiceChoices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FirstMonth = table.Column<DateOnly>(type: "date", nullable: false),
                LastMonth = table.Column<DateOnly>(type: "date", nullable: true),
                AgreedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AgreedOn = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                StoppedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                StoppedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ServiceChoices", x => x.Id);
                table.CheckConstraint("CK_ServiceChoices_Months", "DAY([FirstMonth]) = 1 AND ([LastMonth] IS NULL OR DAY([LastMonth]) = 1)");
                table.CheckConstraint("CK_ServiceChoices_Names", "LEN([AgreedByName]) > 0 AND LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_ServiceChoices_Stopped", "([StoppedAtUtc] IS NULL AND [StoppedByName] IS NULL AND [LastMonth] IS NULL) OR ([StoppedAtUtc] IS NOT NULL AND [LastMonth] IS NOT NULL AND LEN([StoppedByName]) > 0)");
                table.ForeignKey(
                    name: "FK_ServiceChoices_CentreFees_OrganisationId_FeeId",
                    columns: x => new { x.OrganisationId, x.FeeId },
                    principalTable: "CentreFees",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ServiceChoices_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ServiceChoices_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.InsertData(
            table: "ParentFeeRules",
            columns: new[] { "Id", "EffectiveFrom", "EffectiveTo", "FullTimeLimit", "PartTimeLimit", "PreschoolReduction", "Province", "Source" },
            values: new object[] { new Guid("7a1c3f0e-5b2d-4e61-9f0a-202604010000"), new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), 326.25m, 230m, 100m, "AB", "https://open.alberta.ca/publications/alberta-child-care-affordability-grant-funding-guide" });

        migrationBuilder.CreateIndex(
            name: "IX_CentreFees_CentreId_Kind",
            table: "CentreFees",
            columns: new[] { "CentreId", "Kind" },
            unique: true,
            filter: "[Name] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_CentreFees_OrganisationId_CentreId",
            table: "CentreFees",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildBillings_ChildId_StartsOn",
            table: "ChildBillings",
            columns: new[] { "ChildId", "StartsOn" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildBillings_OrganisationId_CentreId",
            table: "ChildBillings",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildBillings_OrganisationId_ChildId",
            table: "ChildBillings",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildBillings_OrganisationId_FeeId",
            table: "ChildBillings",
            columns: new[] { "OrganisationId", "FeeId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildBillings_OrganisationId_PayerContactId",
            table: "ChildBillings",
            columns: new[] { "OrganisationId", "PayerContactId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildSubsidies_ChildId",
            table: "ChildSubsidies",
            column: "ChildId");

        migrationBuilder.CreateIndex(
            name: "IX_ChildSubsidies_OrganisationId_ChildId",
            table: "ChildSubsidies",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_FeePrices_FeeId_StartsOn",
            table: "FeePrices",
            columns: new[] { "FeeId", "StartsOn" });

        migrationBuilder.CreateIndex(
            name: "IX_FeePrices_OrganisationId_FeeId",
            table: "FeePrices",
            columns: new[] { "OrganisationId", "FeeId" });

        migrationBuilder.CreateIndex(
            name: "IX_ParentFeeRules_Province_EffectiveFrom",
            table: "ParentFeeRules",
            columns: new[] { "Province", "EffectiveFrom" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ServiceChoices_ChildId_FeeId",
            table: "ServiceChoices",
            columns: new[] { "ChildId", "FeeId" },
            unique: true,
            filter: "[StoppedAtUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ServiceChoices_OrganisationId_ChildId",
            table: "ServiceChoices",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_ServiceChoices_OrganisationId_FeeId",
            table: "ServiceChoices",
            columns: new[] { "OrganisationId", "FeeId" });

        // The only change allowed is the last month it is charged.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_CentreFees_OnlyEnds] ON [dbo].[CentreFees]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [Kind], [Name], [IsEachTime], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [Kind], [Name], [IsEachTime], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'A line of the price list can''t be changed or deleted, only ended.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_FeePrices_Stays] ON [dbo].[FeePrices]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'A price can''t be changed or deleted; record a new one.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ChildBillings_Stays] ON [dbo].[ChildBillings]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                THROW 51000, 'How a child is billed can''t be changed or deleted; record it again from a month.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ServiceChoices_StoppedOnce] ON [dbo].[ServiceChoices]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [StoppedAtUtc] IS NOT NULL)
                    THROW 51000, 'An optional service is stopped once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [ChildId], [FeeId], [FirstMonth], [AgreedByName], [AgreedOn], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [ChildId], [FeeId], [FirstMonth], [AgreedByName], [AgreedOn], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'An optional service a family chose can''t be changed or deleted, only stopped.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ChildSubsidies_TakenBackOnce] ON [dbo].[ChildSubsidies]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'A subsidy is taken back once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [ChildId], [FirstMonth], [LastMonth], [Amount], [Reference], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [ChildId], [FirstMonth], [LastMonth], [Amount], [Reference], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'A subsidy can''t be changed or deleted, only taken back.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentreFees],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentreFees] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentreFees] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[FeePrices],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[FeePrices] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[FeePrices] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildBillings],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildBillings] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildBillings] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ServiceChoices],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ServiceChoices] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ServiceChoices] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildSubsidies],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildSubsidies] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildSubsidies] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[CentreFees],
                DROP BLOCK PREDICATE ON [dbo].[CentreFees] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[CentreFees] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[FeePrices],
                DROP BLOCK PREDICATE ON [dbo].[FeePrices] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[FeePrices] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[ChildBillings],
                DROP BLOCK PREDICATE ON [dbo].[ChildBillings] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ChildBillings] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[ServiceChoices],
                DROP BLOCK PREDICATE ON [dbo].[ServiceChoices] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ServiceChoices] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[ChildSubsidies],
                DROP BLOCK PREDICATE ON [dbo].[ChildSubsidies] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ChildSubsidies] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ChildSubsidies_TakenBackOnce];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ServiceChoices_StoppedOnce];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ChildBillings_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_FeePrices_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_CentreFees_OnlyEnds];");

        migrationBuilder.DropTable(
            name: "ChildBillings");

        migrationBuilder.DropTable(
            name: "ChildSubsidies");

        migrationBuilder.DropTable(
            name: "FeePrices");

        migrationBuilder.DropTable(
            name: "ParentFeeRules");

        migrationBuilder.DropTable(
            name: "ServiceChoices");

        migrationBuilder.DropTable(
            name: "CentreFees");

        migrationBuilder.DropColumn(
            name: "HasNoGrant",
            table: "Centres");
    }
}
