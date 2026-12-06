using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 3.4, task 6: the director's corrections to the time clock (a missed punch added, or a
/// wrong one voided, with a reason), kept beside the punches and never changed or deleted, in the
/// tenant policy.
/// </summary>
public partial class _20261206084654_TimePunchCorrections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TimePunchCorrections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StaffMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                VoidsPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                AtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                CorrectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CorrectedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TimePunchCorrections", x => x.Id);
                table.CheckConstraint("CK_TimePunchCorrections_CorrectedByName", "LEN([CorrectedByName]) > 0");
                table.CheckConstraint("CK_TimePunchCorrections_Reason", "LEN([Reason]) > 0");
                table.CheckConstraint("CK_TimePunchCorrections_What", "([VoidsPunchId] IS NOT NULL AND [Kind] IS NULL AND [AtUtc] IS NULL) OR ([VoidsPunchId] IS NULL AND [Kind] IS NOT NULL AND [AtUtc] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_TimePunchCorrections_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TimePunchCorrections_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TimePunchCorrections_Staff_OrganisationId_StaffMemberId",
                    columns: x => new { x.OrganisationId, x.StaffMemberId },
                    principalTable: "Staff",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TimePunchCorrections_OrganisationId_CentreId",
            table: "TimePunchCorrections",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.CreateIndex(
            name: "IX_TimePunchCorrections_OrganisationId_StaffMemberId",
            table: "TimePunchCorrections",
            columns: new[] { "OrganisationId", "StaffMemberId" });

        migrationBuilder.CreateIndex(
            name: "IX_TimePunchCorrections_StaffMemberId",
            table: "TimePunchCorrections",
            column: "StaffMemberId");

        migrationBuilder.Sql(
            """
            CREATE TRIGGER [dbo].[TR_TimePunchCorrections_Stays] ON [dbo].[TimePunchCorrections]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'A time clock correction can''t be changed or deleted; add another.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TimePunchCorrections],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TimePunchCorrections] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[TimePunchCorrections] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[TimePunchCorrections],
                DROP BLOCK PREDICATE ON [dbo].[TimePunchCorrections] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[TimePunchCorrections] AFTER UPDATE;
            """);
        migrationBuilder.Sql("DROP TRIGGER [dbo].[TR_TimePunchCorrections_Stays];");

        migrationBuilder.DropTable(
            name: "TimePunchCorrections");
    }
}
