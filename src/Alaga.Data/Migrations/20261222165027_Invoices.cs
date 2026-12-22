using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Alberta plan, task 14: one-time charges and credits, and the invoices sent to families with the lines
/// they were sent with. The three tables join the tenant policy. A charge is only taken back, and not while
/// an invoice has it; an invoice is only emailed and cancelled; and the same fee, service or charge is never
/// on two invoices that stand. Beside them, what a centre's invoices say about how to pay.
/// </summary>
public partial class _20261222165027_Invoices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "HowToPay",
            table: "Centres",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ChildCharges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                FeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Note = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                ChargedOn = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                AgreedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AgreedOn = table.Column<DateOnly>(type: "date", nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TakenBackAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TakenBackByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChildCharges", x => x.Id);
                table.UniqueConstraint("AK_ChildCharges_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_ChildCharges_Amount", "([Kind] = 'Credit' AND [Amount] BETWEEN -5000 AND -0.01) OR ([Kind] <> 'Credit' AND [Amount] BETWEEN 0.01 AND 5000)");
                table.CheckConstraint("CK_ChildCharges_Note", "([Note] IS NULL AND [Kind] <> 'Credit') OR ([Note] IS NOT NULL AND LEN([Note]) > 0)");
                table.CheckConstraint("CK_ChildCharges_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_ChildCharges_Service", "([Kind] = 'Service' AND [FeeId] IS NOT NULL AND [AgreedOn] IS NOT NULL AND [AgreedByName] IS NOT NULL AND LEN([AgreedByName]) > 0) OR ([Kind] <> 'Service' AND [FeeId] IS NULL AND [AgreedOn] IS NULL AND [AgreedByName] IS NULL)");
                table.CheckConstraint("CK_ChildCharges_TakenBack", "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
                table.ForeignKey(
                    name: "FK_ChildCharges_CentreFees_OrganisationId_FeeId",
                    columns: x => new { x.OrganisationId, x.FeeId },
                    principalTable: "CentreFees",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildCharges_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildCharges_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChildCharges_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Invoices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<int>(type: "int", nullable: false),
                Month = table.Column<DateOnly>(type: "date", nullable: false),
                PayerContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PayerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CentreName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                HowToPay = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                Total = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                IssuedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                IssuedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                EmailedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EmailedTo = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CancelledByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CancelReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Invoices", x => x.Id);
                table.UniqueConstraint("AK_Invoices_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_Invoices_Cancelled", "([CancelledAtUtc] IS NULL AND [CancelledByName] IS NULL AND [CancelReason] IS NULL) OR ([CancelledAtUtc] IS NOT NULL AND [CancelledByName] IS NOT NULL AND LEN([CancelledByName]) > 0 AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0)");
                table.CheckConstraint("CK_Invoices_DueOn", "[DueOn] >= [IssuedOn]");
                table.CheckConstraint("CK_Invoices_Emailed", "([EmailedAtUtc] IS NULL AND [EmailedTo] IS NULL) OR ([EmailedAtUtc] IS NOT NULL AND [EmailedTo] IS NOT NULL AND LEN([EmailedTo]) > 0)");
                table.CheckConstraint("CK_Invoices_Month", "DAY([Month]) = 1");
                table.CheckConstraint("CK_Invoices_Names", "LEN([PayerName]) > 0 AND LEN([CentreName]) > 0 AND LEN([IssuedByName]) > 0");
                table.CheckConstraint("CK_Invoices_Number", "[Number] > 0");
                table.ForeignKey(
                    name: "FK_Invoices_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Invoices_Contacts_OrganisationId_PayerContactId",
                    columns: x => new { x.OrganisationId, x.PayerContactId },
                    principalTable: "Contacts",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Invoices_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "InvoiceLines",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Position = table.Column<int>(type: "int", nullable: false),
                ChildId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildName = table.Column<string>(type: "nvarchar(201)", maxLength: 201, nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Fee = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                Charge = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Note = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                ChargedOn = table.Column<DateOnly>(type: "date", nullable: true),
                Amount = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                ChargeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                BilledFor = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InvoiceLines", x => x.Id);
                table.CheckConstraint("CK_InvoiceLines_Charge", "([Kind] = 'Charge' AND [ChargeId] IS NOT NULL AND [Charge] IS NOT NULL AND [ChargedOn] IS NOT NULL) OR ([Kind] <> 'Charge' AND [ChargeId] IS NULL AND [Charge] IS NULL AND [ChargedOn] IS NULL)");
                table.CheckConstraint("CK_InvoiceLines_ChildName", "LEN([ChildName]) > 0");
                table.CheckConstraint("CK_InvoiceLines_Position", "[Position] > 0");
                table.ForeignKey(
                    name: "FK_InvoiceLines_ChildCharges_OrganisationId_ChargeId",
                    columns: x => new { x.OrganisationId, x.ChargeId },
                    principalTable: "ChildCharges",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InvoiceLines_Children_OrganisationId_ChildId",
                    columns: x => new { x.OrganisationId, x.ChildId },
                    principalTable: "Children",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InvoiceLines_Invoices_OrganisationId_InvoiceId",
                    columns: x => new { x.OrganisationId, x.InvoiceId },
                    principalTable: "Invoices",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InvoiceLines_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ChildCharges_CentreId_ChargedOn",
            table: "ChildCharges",
            columns: new[] { "CentreId", "ChargedOn" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildCharges_OrganisationId_CentreId",
            table: "ChildCharges",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildCharges_OrganisationId_ChildId",
            table: "ChildCharges",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_ChildCharges_OrganisationId_FeeId",
            table: "ChildCharges",
            columns: new[] { "OrganisationId", "FeeId" });

        migrationBuilder.CreateIndex(
            name: "IX_InvoiceLines_BilledFor",
            table: "InvoiceLines",
            column: "BilledFor",
            unique: true,
            filter: "[BilledFor] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_InvoiceLines_InvoiceId_Position",
            table: "InvoiceLines",
            columns: new[] { "InvoiceId", "Position" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_InvoiceLines_OrganisationId_ChargeId",
            table: "InvoiceLines",
            columns: new[] { "OrganisationId", "ChargeId" });

        migrationBuilder.CreateIndex(
            name: "IX_InvoiceLines_OrganisationId_ChildId",
            table: "InvoiceLines",
            columns: new[] { "OrganisationId", "ChildId" });

        migrationBuilder.CreateIndex(
            name: "IX_InvoiceLines_OrganisationId_InvoiceId",
            table: "InvoiceLines",
            columns: new[] { "OrganisationId", "InvoiceId" });

        migrationBuilder.CreateIndex(
            name: "IX_Invoices_CentreId_Month",
            table: "Invoices",
            columns: new[] { "CentreId", "Month" });

        migrationBuilder.CreateIndex(
            name: "IX_Invoices_CentreId_Number",
            table: "Invoices",
            columns: new[] { "CentreId", "Number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Invoices_OrganisationId_CentreId",
            table: "Invoices",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_Invoices_OrganisationId_PayerContactId",
            table: "Invoices",
            columns: new[] { "OrganisationId", "PayerContactId" });

        // The triggers on charges and on lines read each other's table with READCOMMITTEDLOCK, so that a charge
        // can't be taken back in one transaction while another puts it on an invoice.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_ChildCharges_TakenBackOnce] ON [dbo].[ChildCharges]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'A charge is taken back once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [ChildId], [Kind], [FeeId], [Note], [ChargedOn], [Amount], [AgreedByName], [AgreedOn], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [ChildId], [Kind], [FeeId], [Note], [ChargedOn], [Amount], [AgreedByName], [AgreedOn], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'A charge can''t be changed or deleted, only taken back.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted AS c
                    JOIN [dbo].[InvoiceLines] AS l WITH (READCOMMITTEDLOCK) ON l.[OrganisationId] = c.[OrganisationId] AND l.[ChargeId] = c.[Id]
                    WHERE l.[BilledFor] IS NOT NULL)
                    THROW 51000, 'A charge on an invoice can''t be taken back; cancel the invoice first.', 1;
            END;
            """);

        // The only changes allowed are that it was emailed, and to where, and its cancellation.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_Invoices_CancelledOnce] ON [dbo].[Invoices]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [CancelledAtUtc] IS NOT NULL)
                    THROW 51000, 'An invoice is cancelled once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [Number], [Month], [PayerContactId], [PayerName], [CentreName], [HowToPay], [IssuedOn], [DueOn], [Total], [IssuedAtUtc], [IssuedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [Number], [Month], [PayerContactId], [PayerName], [CentreName], [HowToPay], [IssuedOn], [DueOn], [Total], [IssuedAtUtc], [IssuedByName] FROM inserted)
                    THROW 51000, 'An invoice can''t be changed or deleted, only cancelled.', 1;
            END;
            """);

        // The only change allowed is that it bills nothing any more, once its invoice is cancelled.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_InvoiceLines_Stays] ON [dbo].[InvoiceLines]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (
                    SELECT 1 FROM inserted AS l
                    JOIN [dbo].[ChildCharges] AS c WITH (READCOMMITTEDLOCK) ON c.[OrganisationId] = l.[OrganisationId] AND c.[Id] = l.[ChargeId]
                    WHERE l.[BilledFor] IS NOT NULL AND c.[TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'A charge that was taken back can''t be on an invoice.', 1;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [InvoiceId], [Position], [ChildId], [ChildName], [Kind], [Fee], [Charge], [Name], [Note], [ChargedOn], [Amount], [ChargeId] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [InvoiceId], [Position], [ChildId], [ChildName], [Kind], [Fee], [Charge], [Name], [Note], [ChargedOn], [Amount], [ChargeId] FROM inserted)
                    THROW 51000, 'A line of an invoice can''t be changed or deleted.', 1;
                IF EXISTS (SELECT 1 FROM inserted WHERE [BilledFor] IS NOT NULL)
                    THROW 51000, 'What a line of an invoice bills can only be cleared.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildCharges],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildCharges] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[ChildCharges] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Invoices],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Invoices] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Invoices] AFTER UPDATE,
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[InvoiceLines],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[InvoiceLines] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[InvoiceLines] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[ChildCharges],
                DROP BLOCK PREDICATE ON [dbo].[ChildCharges] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[ChildCharges] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[Invoices],
                DROP BLOCK PREDICATE ON [dbo].[Invoices] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[Invoices] AFTER UPDATE,
                DROP FILTER PREDICATE ON [dbo].[InvoiceLines],
                DROP BLOCK PREDICATE ON [dbo].[InvoiceLines] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[InvoiceLines] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_InvoiceLines_Stays];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_Invoices_CancelledOnce];");
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_ChildCharges_TakenBackOnce];");

        migrationBuilder.DropTable(
            name: "InvoiceLines");

        migrationBuilder.DropTable(
            name: "ChildCharges");

        migrationBuilder.DropTable(
            name: "Invoices");

        migrationBuilder.DropColumn(
            name: "HowToPay",
            table: "Centres");
    }
}
