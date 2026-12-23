using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Gaps in the plan, task 4: the devices on which parents turned notifications on, which join the tenant
/// policy; what each parent wants to be told of there, everything for whoever was here before; and the
/// site's own key for sending, which belongs to no organisation.
/// </summary>
public partial class _20261223061004_FamilyNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AnnouncementNotificationsOff",
            table: "Contacts",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "MessageNotificationsOff",
            table: "Contacts",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "PhotoNotificationsOff",
            table: "Contacts",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "ReportNotificationsOff",
            table: "Contacts",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "NotificationDevices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrganisationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Site = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                Address = table.Column<byte[]>(type: "varbinary(1000)", maxLength: 1000, nullable: false),
                PublicKey = table.Column<byte[]>(type: "binary(65)", fixedLength: true, maxLength: 65, nullable: false),
                Secret = table.Column<byte[]>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false),
                TurnedOnAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationDevices", x => x.Id);
                table.CheckConstraint("CK_NotificationDevices_Name", "LEN([Name]) > 0");
                table.ForeignKey(
                    name: "FK_NotificationDevices_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_NotificationDevices_Organisations_OrganisationId",
                    column: x => x.OrganisationId,
                    principalTable: "Organisations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "WebPushKeys",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                ProtectedPrivateKey = table.Column<byte[]>(type: "varbinary(2000)", maxLength: 2000, nullable: false),
                MadeAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WebPushKeys", x => x.Id);
                table.CheckConstraint("CK_WebPushKeys_SingleRow", "[Id] = 1");
            });

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDevices_OrganisationId_Address",
            table: "NotificationDevices",
            columns: new[] { "OrganisationId", "Address" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDevices_OrganisationId_UserId",
            table: "NotificationDevices",
            columns: new[] { "OrganisationId", "UserId" });

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDevices_UserId",
            table: "NotificationDevices",
            column: "UserId");

        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                ADD FILTER PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[NotificationDevices],
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[NotificationDevices] AFTER INSERT,
                ADD BLOCK PREDICATE [security].[fn_TenantAccess]([OrganisationId]) ON [dbo].[NotificationDevices] AFTER UPDATE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER SECURITY POLICY [security].[TenantPolicy]
                DROP FILTER PREDICATE ON [dbo].[NotificationDevices],
                DROP BLOCK PREDICATE ON [dbo].[NotificationDevices] AFTER INSERT,
                DROP BLOCK PREDICATE ON [dbo].[NotificationDevices] AFTER UPDATE;
            """);

        migrationBuilder.DropTable(
            name: "NotificationDevices");

        migrationBuilder.DropTable(
            name: "WebPushKeys");

        migrationBuilder.DropColumn(
            name: "AnnouncementNotificationsOff",
            table: "Contacts");

        migrationBuilder.DropColumn(
            name: "MessageNotificationsOff",
            table: "Contacts");

        migrationBuilder.DropColumn(
            name: "PhotoNotificationsOff",
            table: "Contacts");

        migrationBuilder.DropColumn(
            name: "ReportNotificationsOff",
            table: "Contacts");
    }
}
