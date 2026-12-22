using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations;

/// <inheritdoc />
public partial class _20261222025638_ParentContactsAndSleepCheckCorrections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ReportEntries_Shape",
            table: "ReportEntries");

        migrationBuilder.DropIndex(
            name: "IX_Contacts_OrganisationId_UserId",
            table: "Contacts");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ReportEntries_Shape",
            table: "ReportEntries",
            sql: "([Kind] = 'Meal' AND [Meal] IS NOT NULL AND [Eaten] IS NOT NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Drink' AND [AmountMl] IS NOT NULL AND [AmountMl] BETWEEN 1 AND 2000 AND [Meal] IS NULL AND [Eaten] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Nap' AND [StartedAtUtc] IS NOT NULL AND ([EndedAtUtc] IS NULL OR [EndedAtUtc] > [StartedAtUtc]) AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Diaper' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Dry', 'Wet', 'BowelMovement', 'WetAndBowelMovement') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Toilet' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Wet', 'BowelMovement', 'WetAndBowelMovement', 'Tried', 'Accident') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Mood' AND [Mood] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Activity' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Health' AND ([TemperatureC] IS NOT NULL OR [Text] IS NOT NULL) AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Note' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'SupplyAlert' AND [Supply] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Removed' AND [ReplacesEntryId] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'SleepCheck' AND ([Text] IS NULL OR [ReplacesEntryId] IS NOT NULL) AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_Contacts_OrganisationId_UserId",
            table: "Contacts",
            columns: new[] { "OrganisationId", "UserId" },
            filter: "[UserId] IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ReportEntries_Shape",
            table: "ReportEntries");

        migrationBuilder.DropIndex(
            name: "IX_Contacts_OrganisationId_UserId",
            table: "Contacts");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ReportEntries_Shape",
            table: "ReportEntries",
            sql: "([Kind] = 'Meal' AND [Meal] IS NOT NULL AND [Eaten] IS NOT NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Drink' AND [AmountMl] IS NOT NULL AND [AmountMl] BETWEEN 1 AND 2000 AND [Meal] IS NULL AND [Eaten] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Nap' AND [StartedAtUtc] IS NOT NULL AND ([EndedAtUtc] IS NULL OR [EndedAtUtc] > [StartedAtUtc]) AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Diaper' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Dry', 'Wet', 'BowelMovement', 'WetAndBowelMovement') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Toilet' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Wet', 'BowelMovement', 'WetAndBowelMovement', 'Tried', 'Accident') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Mood' AND [Mood] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Activity' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Health' AND ([TemperatureC] IS NOT NULL OR [Text] IS NOT NULL) AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Note' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'SupplyAlert' AND [Supply] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Removed' AND [ReplacesEntryId] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'SleepCheck' AND 1 = 1 AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_Contacts_OrganisationId_UserId",
            table: "Contacts",
            columns: new[] { "OrganisationId", "UserId" },
            unique: true,
            filter: "[UserId] IS NOT NULL");
    }
}
