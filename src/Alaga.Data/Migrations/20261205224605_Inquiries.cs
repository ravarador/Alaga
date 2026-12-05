using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.5, task 1: inquiries from the public form. The table joins the tenant policy (see
/// RowLevelSecurity).
/// </summary>
public partial class _20261205224605_Inquiries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Inquiries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CentreId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ChildFirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ChildLastName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ChildDateOfBirth = table.Column<DateOnly>(type: "date", nullable: false),
                WantedStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                Days = table.Column<int>(type: "int", nullable: false),
                ParentName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ParentEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                ParentPhone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Inquiries", x => x.Id);
                table.UniqueConstraint("AK_Inquiries_OrganisationId_Id", x => new { x.OrganisationId, x.Id });
                table.CheckConstraint("CK_Inquiries_ChildName", "LEN([ChildFirstName]) > 0 AND LEN([ChildLastName]) > 0");
                table.CheckConstraint("CK_Inquiries_Days", "[Days] > 0 AND [Days] <= 31");
                table.CheckConstraint("CK_Inquiries_Parent", "LEN([ParentName]) > 0 AND LEN([ParentEmail]) > 0");
                table.ForeignKey(
                    name: "FK_Inquiries_Centres_OrganisationId_CentreId",
                    columns: x => new { x.OrganisationId, x.CentreId },
                    principalTable: "Centres",
                    principalColumns: new[] { "OrganisationId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Inquiries_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Inquiries_CentreId_ReceivedAtUtc",
            table: "Inquiries",
            columns: new[] { "CentreId", "ReceivedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Inquiries_OrganisationId_CentreId",
            table: "Inquiries",
            columns: new[] { "OrganisationId", "CentreId" });

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Inquiries],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Inquiries] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[Inquiries] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[Inquiries],
                DROP BLOCK PREDICATE ON [dbo].[Inquiries] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[Inquiries] AFTER UPDATE;
            """);

        migrationBuilder.DropTable(
            name: "Inquiries");
    }
}
