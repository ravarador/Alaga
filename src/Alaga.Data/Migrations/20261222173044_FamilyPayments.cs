using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Alberta plan, task 15: what families paid a centre, and what they were given back. The table joins the
/// tenant policy. A payment is only ever taken back, once, and the same one can't be recorded twice.
/// </summary>
public partial class _20261222173044_FamilyPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FamilyPayments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PayerContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Amount = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RecordedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TakenBackAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TakenBackByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FamilyPayments", x => x.Id);
                table.CheckConstraint("CK_FamilyPayments_Amount", "[Amount] <> 0 AND [Amount] BETWEEN -50000 AND 50000");
                table.CheckConstraint("CK_FamilyPayments_RecordedByName", "LEN([RecordedByName]) > 0");
                table.CheckConstraint("CK_FamilyPayments_Reference", "[Reference] IS NULL OR LEN([Reference]) > 0");
                table.CheckConstraint("CK_FamilyPayments_TakenBack", "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
                table.ForeignKey(
                    name: "FK_FamilyPayments_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyPayments_Contacts_OrganisationId_PayerContactId",
                    columns: x => new { x.OrganisationId, x.PayerContactId },
                    principalTable: "Contacts",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyPayments_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FamilyPayments_Once",
            table: "FamilyPayments",
            columns: new[] { "CentreId", "PayerContactId", "PaidOn", "Method", "Amount", "Reference" },
            unique: true,
            filter: "[TakenBackAtUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyPayments_OrganisationId_CentreId",
            table: "FamilyPayments",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_FamilyPayments_OrganisationId_PayerContactId",
            table: "FamilyPayments",
            columns: new[] { "OrganisationId", "PayerContactId" });

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_FamilyPayments_TakenBackOnce] ON [dbo].[FamilyPayments]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF EXISTS (SELECT 1 FROM deleted WHERE [TakenBackAtUtc] IS NOT NULL)
                    THROW 51000, 'A payment is taken back once: it can''t be changed after.', 1;
                IF EXISTS (
                    SELECT [Id], [OrganisationId], [CentreId], [PayerContactId], [PaidOn], [Method], [Amount], [Reference], [RecordedAtUtc], [RecordedByName] FROM deleted
                    EXCEPT
                    SELECT [Id], [OrganisationId], [CentreId], [PayerContactId], [PaidOn], [Method], [Amount], [Reference], [RecordedAtUtc], [RecordedByName] FROM inserted)
                    THROW 51000, 'A payment can''t be changed or deleted, only taken back.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[FamilyPayments],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[FamilyPayments] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[FamilyPayments] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[FamilyPayments],
                DROP BLOCK PREDICATE ON [dbo].[FamilyPayments] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[FamilyPayments] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_FamilyPayments_TakenBackOnce];");

        migrationBuilder.DropTable(
            name: "FamilyPayments");
    }
}
