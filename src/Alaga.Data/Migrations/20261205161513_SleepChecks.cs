using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alaga.Data.Migrations
{
    /// <inheritdoc />
    public partial class SleepChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ReportEntries_Shape",
                table: "ReportEntries");

            migrationBuilder.AddColumn<int>(
                name: "SleepCheckMinutes",
                table: "Rooms",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Position",
                table: "ReportEntries",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Rooms_SleepCheckMinutes",
                table: "Rooms",
                sql: "[SleepCheckMinutes] IS NULL OR [SleepCheckMinutes] BETWEEN 5 AND 120");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReportEntries_Shape",
                table: "ReportEntries",
                sql: "([Kind] = 'Meal' AND [Meal] IS NOT NULL AND [Eaten] IS NOT NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Drink' AND [AmountMl] IS NOT NULL AND [AmountMl] BETWEEN 1 AND 2000 AND [Meal] IS NULL AND [Eaten] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Nap' AND [StartedAtUtc] IS NOT NULL AND ([EndedAtUtc] IS NULL OR [EndedAtUtc] > [StartedAtUtc]) AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Diaper' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Dry', 'Wet', 'BowelMovement', 'WetAndBowelMovement') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Toilet' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Wet', 'BowelMovement', 'WetAndBowelMovement', 'Tried', 'Accident') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Mood' AND [Mood] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Activity' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Health' AND ([TemperatureC] IS NOT NULL OR [Text] IS NOT NULL) AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Note' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'SupplyAlert' AND [Supply] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Position] IS NULL) OR ([Kind] = 'Removed' AND [ReplacesEntryId] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL AND [Position] IS NULL) OR ([Kind] = 'SleepCheck' AND 1 = 1 AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Rooms_SleepCheckMinutes",
                table: "Rooms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReportEntries_Shape",
                table: "ReportEntries");

            migrationBuilder.DropColumn(
                name: "SleepCheckMinutes",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "Position",
                table: "ReportEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReportEntries_Shape",
                table: "ReportEntries",
                sql: "([Kind] = 'Meal' AND [Meal] IS NOT NULL AND [Eaten] IS NOT NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Drink' AND [AmountMl] IS NOT NULL AND [AmountMl] BETWEEN 1 AND 2000 AND [Meal] IS NULL AND [Eaten] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Nap' AND [StartedAtUtc] IS NOT NULL AND ([EndedAtUtc] IS NULL OR [EndedAtUtc] > [StartedAtUtc]) AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Diaper' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Dry', 'Wet', 'BowelMovement', 'WetAndBowelMovement') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Toilet' AND [Bathroom] IS NOT NULL AND [Bathroom] IN ('Wet', 'BowelMovement', 'WetAndBowelMovement', 'Tried', 'Accident') AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Mood' AND [Mood] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Activity' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Health' AND ([TemperatureC] IS NOT NULL OR [Text] IS NOT NULL) AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'Note' AND [Text] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL) OR ([Kind] = 'SupplyAlert' AND [Supply] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL) OR ([Kind] = 'Removed' AND [ReplacesEntryId] IS NOT NULL AND [Meal] IS NULL AND [Eaten] IS NULL AND [Text] IS NULL AND [AmountMl] IS NULL AND [StartedAtUtc] IS NULL AND [EndedAtUtc] IS NULL AND [Bathroom] IS NULL AND [Mood] IS NULL AND [TemperatureC] IS NULL AND [Supply] IS NULL)");
        }
    }
}
