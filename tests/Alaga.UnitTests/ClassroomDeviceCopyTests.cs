using System.Text.Json;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Children;
using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.7, task 4: the day and the unsent entries kept in files on the device, as the app
/// keeps them between runs.
/// </summary>
public sealed class ClassroomDeviceCopyTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);
    private readonly string folder = Path.Combine(Path.GetTempPath(), "alaga-device-copy-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A day with something in every part the screens use.</summary>
    private static ClassroomDay FullDay()
    {
        var room = new ClassroomRoom(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15, new RestPeriod(new TimeOnly(13, 0), 120), 15);
        var child = new ClassroomChild(
            Guid.NewGuid(), "Maya Santos", room.Id, new DateOnly(2025, 4, 1), [new HealthBadge("Peanuts", true, "Allergy")], "app/photos/maya",
            [new PickupPerson(Guid.NewGuid(), "Daniel Santos", "Father", PickupStatus.MayNotPickUp, Note: "Court order of March 3, 2026.")], NoPhotos: true);
        var staff = new ClassroomStaff(Guid.NewGuid(), "Grace Mensah", AdultKind.Employee, true);
        var checkIn = new AttendanceRecord(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, Now, Now, child.Id, null, room.Id);
        return new ClassroomDay(
            Guid.NewGuid(), "Sunrise Main Street", new DateOnly(2026, 12, 4), "America/Toronto",
            new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)), [room], [child], [staff],
            GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015), staff.Id, [checkIn],
            Reports: [new ReportEntryRecord(Guid.NewGuid(), child.Id, ReportEntryKind.Meal, Now, Now, Meal: MealKind.Lunch, Eaten: AmountEaten.All)],
            Menu: [new MenuMeal(MealKind.Lunch, "Chicken, rice and peas")],
            Unread: new Dictionary<Guid, int> { [child.Id] = 2 },
            DayMedications: [new ClassroomMedication(Guid.NewGuid(), child.Id, "Amoxicillin", "5 mL", [new TimeOnly(12, 0)], "With food")]);
    }

    [Fact]
    public async Task WithNothingKept_ReadGivesAnEmptyCopy()
    {
        var saved = await new FileClassroomDeviceCopy(folder).ReadAsync();

        Assert.Null(saved.Day);
        Assert.Null(saved.LoadedAtUtc);
        Assert.Empty(saved.Queue);
    }

    [Fact]
    public async Task TheDayAndTheQueue_ComeBackAsTheyWereKept_InANewRunOfTheApp()
    {
        var day = FullDay();
        var entry = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, Now, ChildId: day.Children[0].Id, PickedUpBy: Guid.NewGuid());
        var report = new ReportEntryRecord(Guid.NewGuid(), day.Children[0].Id, ReportEntryKind.SleepCheck, Now, Now, Position: SleepPosition.Back);
        var copy = new FileClassroomDeviceCopy(folder);
        await copy.SaveDayAsync(day, Now);
        await copy.SaveQueueAsync([new(Now, entry), new(Now.AddSeconds(1), Report: report)]);

        var saved = await new FileClassroomDeviceCopy(folder).ReadAsync();

        Assert.Equal(Now, saved.LoadedAtUtc);
        // Records holding lists compare the lists by reference, so the day is compared as JSON.
        Assert.Equal(JsonSerializer.Serialize(day, Json), JsonSerializer.Serialize(saved.Day, Json));
        Assert.Equal(2, saved.Queue.Count);
        Assert.Equal(entry, saved.Queue[0].Entry);
        Assert.Null(saved.Queue[0].Report);
        Assert.Equal(report, saved.Queue[1].Report);
        Assert.Equal(Now.AddSeconds(1), saved.Queue[1].AddedAtUtc);
        Assert.Equal([FileClassroomDeviceCopy.DayFile, FileClassroomDeviceCopy.QueueFile], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task SavingTheQueueAgain_ReplacesIt()
    {
        var copy = new FileClassroomDeviceCopy(folder);
        var first = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.StaffSignedOut, Now, StaffMemberId: Guid.NewGuid());
        await copy.SaveQueueAsync([new(Now, first), new(Now, first with { Id = Guid.NewGuid() })]);

        await copy.SaveQueueAsync([new(Now, first)]);
        Assert.Equal([first], (await copy.ReadAsync()).Queue.Select(q => q.Entry));

        await copy.SaveQueueAsync([]);
        Assert.Empty((await copy.ReadAsync()).Queue);
    }

    [Fact]
    public async Task AFileThatCantBeRead_IsSetAside_NotDeleted_AndCountsAsNothingKept()
    {
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, FileClassroomDeviceCopy.QueueFile), "[{\"addedAtUtc\": \"2026-12-04T15:00:00Z\", \"entr");
        await File.WriteAllTextAsync(Path.Combine(folder, FileClassroomDeviceCopy.DayFile), "not json");
        var copy = new FileClassroomDeviceCopy(folder);

        var saved = await copy.ReadAsync();

        Assert.Null(saved.Day);
        Assert.Empty(saved.Queue);
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).ToList();
        Assert.Contains(files, f => f!.StartsWith(FileClassroomDeviceCopy.QueueFile + ".unreadable-", StringComparison.Ordinal));
        Assert.Contains(files, f => f!.StartsWith(FileClassroomDeviceCopy.DayFile + ".unreadable-", StringComparison.Ordinal));
        Assert.Equal("not json", await File.ReadAllTextAsync(Path.Combine(folder, files.Single(f => f!.StartsWith(FileClassroomDeviceCopy.DayFile + ".", StringComparison.Ordinal))!)));

        // The next save starts a fresh file beside the one set aside.
        await copy.SaveQueueAsync([new(Now, new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, Now, ChildId: Guid.NewGuid()))]);
        Assert.Single((await copy.ReadAsync()).Queue);
    }

    [Fact]
    public async Task WritesAtTheSameTime_DontTripOverEachOther()
    {
        var copy = new FileClassroomDeviceCopy(folder);
        var day = FullDay();
        var entries = Enumerable.Range(0, 20)
            .Select(i => new QueuedEntry(Now, new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, Now, ChildId: Guid.NewGuid())))
            .ToList();

        await Task.WhenAll(entries.Select((_, i) => i % 2 == 0
            ? copy.SaveQueueAsync(entries.Take(i + 1).ToList())
            : copy.SaveDayAsync(day, Now.AddSeconds(i))));

        var saved = await copy.ReadAsync();
        Assert.NotNull(saved.Day);
        Assert.InRange(saved.Queue.Count, 1, 19);
        Assert.DoesNotContain(Directory.GetFiles(folder), f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ThePinsAndTries_ComeBack_AndForgetting_DropsTheDayAndPins_ButNotWhatIsStillToSend()
    {
        // Milestone 1.7, task 5.
        var copy = new FileClassroomDeviceCopy(folder);
        await copy.ForgetAsync(); // Nothing kept yet: nothing to do.
        var liam = Guid.NewGuid();
        var pins = new KeptPins(Now, [new KeptPin(liam, "Liam Fraser", "AQAAAAIAAYag...", [new PinTry(TabletUnlockOutcome.WrongPin, Now, Offline: true)])], "Sunrise Main Street", "Busy Bees tablet");
        var tryMade = new LocalTry(Guid.NewGuid(), liam, TabletUnlockOutcome.Unlocked, Now);
        await copy.SaveDayAsync(FullDay(), Now);
        await copy.SaveQueueAsync([new(Now, new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, Now, ChildId: Guid.NewGuid()))]);
        await copy.SavePinsAsync(pins);
        await copy.SaveTriesAsync([tryMade]);

        var saved = await new FileClassroomDeviceCopy(folder).ReadAsync();
        Assert.Equal(JsonSerializer.Serialize(pins, Json), JsonSerializer.Serialize(saved.Pins, Json));
        Assert.Equal([tryMade], saved.Tries);

        await copy.ForgetAsync();

        var forgotten = await copy.ReadAsync();
        Assert.Null(forgotten.Day);
        Assert.Null(forgotten.Pins);
        Assert.Single(forgotten.Queue);
        Assert.Equal([tryMade], forgotten.Tries);
    }
}
