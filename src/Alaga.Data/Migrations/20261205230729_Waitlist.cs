using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <summary>
/// Milestone 2.5, task 2: the ranked waitlist. Inquiries get a priority, a way off the list, and
/// the hash of the family's position link; centres get their written waitlist policy (O. Reg.
/// 137/15, s. 75.1(2)). No new table, so the tenant policy is unchanged.
/// </summary>
public partial class _20261205230729_Waitlist : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ClosedAtUtc",
            table: "Inquiries",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ClosedByName",
            table: "Inquiries",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ClosedReason",
            table: "Inquiries",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<byte[]>(
            name: "PositionLinkHash",
            table: "Inquiries",
            type: "varbinary(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Priority",
            table: "Inquiries",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            // Inquiries made before the waitlist have no priority.
            defaultValue: "None");

        migrationBuilder.AddColumn<string>(
            name: "WaitlistPolicy",
            table: "Centres",
            type: "nvarchar(4000)",
            maxLength: 4000,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Inquiries_PositionLinkHash",
            table: "Inquiries",
            column: "PositionLinkHash",
            unique: true,
            filter: "[PositionLinkHash] IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Inquiries_Closed",
            table: "Inquiries",
            sql: "([ClosedAtUtc] IS NULL AND [ClosedReason] IS NULL AND [ClosedByName] IS NULL) OR ([ClosedAtUtc] IS NOT NULL AND LEN([ClosedReason]) > 0 AND [ClosedByName] IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Inquiries_Priority",
            table: "Inquiries",
            sql: "[Priority] IN ('None', 'Sibling', 'StaffChild', 'Other')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Inquiries_PositionLinkHash",
            table: "Inquiries");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Inquiries_Closed",
            table: "Inquiries");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Inquiries_Priority",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "ClosedAtUtc",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "ClosedByName",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "ClosedReason",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "PositionLinkHash",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "Priority",
            table: "Inquiries");

        migrationBuilder.DropColumn(
            name: "WaitlistPolicy",
            table: "Centres");
    }
}
