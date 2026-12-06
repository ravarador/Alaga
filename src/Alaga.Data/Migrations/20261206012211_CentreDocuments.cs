using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.6, task 2: centres' parent handbooks and program statements, by version, and
/// families' signatures. Both tables join the tenant policy (see RowLevelSecurity) and are never
/// changed or deleted.
/// </summary>
public partial class _20261206012211_CentreDocuments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CentreDocuments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Version = table.Column<int>(type: "int", nullable: false),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                Sha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PublishedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CentreDocuments", x => x.Id);
                table.UniqueConstraint("AK_CentreDocuments_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_CentreDocuments_Content", "DATALENGTH([Content]) > 0 AND DATALENGTH([Sha256]) = 32");
                table.CheckConstraint("CK_CentreDocuments_Version", "[Version] > 0");
                table.ForeignKey(
                    name: "FK_CentreDocuments_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CentreDocuments_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DocumentAcknowledgements",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SignedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                SignedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentAcknowledgements", x => x.Id);
                table.CheckConstraint("CK_DocumentAcknowledgements_Name", "LEN([SignedByName]) > 0");
                table.ForeignKey(
                    name: "FK_DocumentAcknowledgements_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentAcknowledgements_CentreDocuments_OrganisationId_DocumentId",
                    columns: x => new { x.OrganisationId, x.DocumentId },
                    principalTable: "CentreDocuments",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentAcknowledgements_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CentreDocuments_CentreId_Kind_Version",
            table: "CentreDocuments",
            columns: new[] { "CentreId", "Kind", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CentreDocuments_OrganisationId_CentreId",
            table: "CentreDocuments",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentAcknowledgements_DocumentId_UserId",
            table: "DocumentAcknowledgements",
            columns: new[] { "DocumentId", "UserId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DocumentAcknowledgements_OrganisationId_DocumentId",
            table: "DocumentAcknowledgements",
            columns: new[] { "OrganisationId", "DocumentId" });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentAcknowledgements_UserId",
            table: "DocumentAcknowledgements",
            column: "UserId");

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_CentreDocuments_Stays] ON [dbo].[CentreDocuments]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'A published document version can''t be changed or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentreDocuments],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentreDocuments] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[CentreDocuments] AFTER UPDATE;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_DocumentAcknowledgements_Stays] ON [dbo].[DocumentAcknowledgements]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'A signature can''t be changed or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[DocumentAcknowledgements],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[DocumentAcknowledgements] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[DocumentAcknowledgements] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[DocumentAcknowledgements],
                DROP BLOCK PREDICATE ON [dbo].[DocumentAcknowledgements] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[DocumentAcknowledgements] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_DocumentAcknowledgements_Stays];");

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[CentreDocuments],
                DROP BLOCK PREDICATE ON [dbo].[CentreDocuments] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[CentreDocuments] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_CentreDocuments_Stays];");


        migrationBuilder.DropTable(
            name: "DocumentAcknowledgements");

        migrationBuilder.DropTable(
            name: "CentreDocuments");
    }
}
