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
            DayMedications: [new ClassroomMedication(Guid.NewGuid(), child.Id, "Amoxicillin", "5 mL", [new TimeOnly(12, 0)], "With food")],
            EmergencyRecords:
            [
                new EmergencyRecord(
                    child.Id, "Maya Santos", null, new DateOnly(2025, 4, 1), null,
                    [new EmergencyPerson("Ana Santos", "Mother", "416-555-0101")], [new EmergencyPerson("Ben Okafor", "Neighbour", null)],
                    [new EmergencyHealthNote("Allergy", "Peanuts", true, "EpiPen in the red bag")], "Record received March 3, 2026.",
                    [new EmergencyPerson("Daniel Santos", "Father", null, MayNotPickUp: true)]),
            ],
            Notices:
            [
                new AttendanceNoticeRecord(
                    Guid.NewGuid(), child.Id, AttendanceNoticeKind.Late, new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 4), new TimeOnly(10, 30),
                    Note: "At the dentist", ToldBy: "Ana Santos", RecordedAtUtc: Now, RecordedBy: "Ana Santos"),
            ],
            Outings:
            [
                new ClassroomOuting(
                    Guid.NewGuid(),
                    new OutingPlan(OutingKind.OneDay, "Public library", "Story time", new DateOnly(2026, 12, 4), new TimeOnly(10, 30), new TimeOnly(11, 45), null, "On foot", "3 staff", "416-555-0140"),
                    [room.Id],
                    new Dictionary<Guid, OutingAnswer> { [child.Id] = new(true, new DateOnly(2026, 12, 1), Now, "Ana Santos", "Mother") }),
            ],
            Plans:
            [
                new ClassroomPlan(
                    Guid.NewGuid(), child.Id,
                    new IndividualPlanContent(
                        SevereAllergy: true, MedicalNeed: true, "Allergy to peanuts, and asthma", "Hives", "1. Give the EpiPen Jr.\n2. Call 911.", "EpiPen Jr, in the red bag",
                        "Staff", "No nuts in the room", "Spacer with a mask", "Help before outdoor play", "The red bag comes along", "Dr. Lee", "She likes to carry the bag"),
                    new DateOnly(2027, 3, 31), new IndividualPlanAgreed(new DateOnly(2026, 12, 1), Now, "Ana Santos", "Mother", null), [staff.Id]),
            ],
            Calendar:
            [
                new CalendarEntry(
                    Guid.NewGuid(), CalendarKind.ClosesEarly, new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 4), "Storm", null, new TimeOnly(14, 0), "Roads are closed", [room.Id],
                    IsUnplanned: true),
                new CalendarEntry(Guid.NewGuid(), CalendarKind.Closed, new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 11), "Staff training"),
            ]);
    }

    [Fact]
    public void ADayKeptByAnOlderVersionOfTheApp_HasNoEmergencyRecordsOutingsPlansOrCalendar()
    {
        // Alberta plan, task 8, and gaps in the plan, tasks 5 to 7: the room screen then shows nothing of them until the next day is fetched.
        var day = JsonSerializer.SerializeToNode(FullDay(), Json)!.AsObject();
        Assert.True(day.Remove("emergencyRecords"));
        Assert.True(day.Remove("outings"));
        Assert.True(day.Remove("plans"));
        Assert.True(day.Remove("calendar"));

        var read = day.Deserialize<ClassroomDay>(Json)!;

        Assert.Null(read.EmergencyRecords);
        Assert.Empty(read.OutingsOf(read.Rooms[0].Id));
        Assert.Null(read.PlanOf(read.Children[0].Id));
        Assert.Empty(read.CalendarLines());
        Assert.Empty(read.ComingClosings(read.Rooms[0].Id));
    }

    [Fact]
    public void RulesKeptByAnOlderVersionOfTheApp_AreOntarios()
    {
        // Alberta plan, task 4: a copy from before then has none of the rules that differ by province.
        var rules = JsonSerializer.SerializeToNode(FullDay().Rules, Json)!.AsObject();
        foreach (var added in new[] { "province", "reducedRatios", "supervisorAllDayBelow", "supervisorHalfDayBelow", "infantsApart", "onDutyRules" })
        {
            Assert.True(rules.Remove(added), added);
        }
        foreach (var rule in rules["rules"]!.AsArray())
        {
            foreach (var added in new[] { "mixedAges", "supervisorAlwaysCounts", "parentVolunteersCount", "qualifiedFrom", "qualifiedUntil" })
            {
                Assert.True(rule!.AsObject().Remove(added), added);
            }
        }

        var read = rules.Deserialize<GuardRules>(Json)!;

        Assert.Equal(JsonSerializer.Serialize(FullDay().Rules, Json), JsonSerializer.Serialize(read, Json));
        Assert.Equal((Provinces.Ontario, MixedAges.OwnWithApproval, true), (read.Province, read.For(AgeGroup.Toddler).MixedAges, read.For(AgeGroup.Toddler).ParentVolunteersCount));
    }

    [Fact]
    public void StaffKeptByAnOlderVersionOfTheApp_AreAdultsWhoMayBeAlone()
    {
        // Alberta plan, task 7: the copy says nothing of either until the next day is fetched.
        var staff = JsonSerializer.SerializeToNode(FullDay().Staff[0] with { IsAdult = false, MayBeAlone = false }, Json)!.AsObject();
        Assert.True(staff.Remove("isAdult"));
        Assert.True(staff.Remove("mayBeAlone"));

        var read = staff.Deserialize<ClassroomStaff>(Json)!;

        Assert.Equal((true, true, "Grace Mensah"), (read.IsAdult, read.MayBeAlone, read.Name));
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

    // Milestone 1.7, task 3: the app's copy is encrypted with a key kept in secure storage.

    private static readonly byte[] Key = Enumerable.Range(1, DeviceCopyKey.Size).Select(i => (byte)i).ToArray();

    private FileClassroomDeviceCopy Encrypted(byte[]? key = null) => new(folder, _ => Task.FromResult(key ?? Key));

    [Fact]
    public async Task AnEncryptedCopy_ComesBackAsItWasKept_AndItsFilesDontShowWhatIsInThem()
    {
        var day = FullDay();
        var pins = new KeptPins(Now, [new KeptPin(Guid.NewGuid(), "Liam Fraser", "AQAAAAIAAYagAAAAEJ-liams-hash", [])], "Sunrise Main Street", "Busy Bees tablet");
        var entry = new QueuedEntry(Now, new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, Now, ChildId: day.Children[0].Id, RoomId: day.Rooms[0].Id));
        var tryMade = new LocalTry(Guid.NewGuid(), pins.Staff[0].Id, TabletUnlockOutcome.WrongPin, Now);
        var copy = Encrypted();
        await copy.SaveDayAsync(day, Now);
        await copy.SaveQueueAsync([entry]);
        await copy.SavePinsAsync(pins);
        await copy.SaveTriesAsync([tryMade]);

        var saved = await Encrypted().ReadAsync();

        Assert.Equal(JsonSerializer.Serialize(day, Json), JsonSerializer.Serialize(saved.Day, Json));
        Assert.Equal(Now, saved.LoadedAtUtc);
        Assert.Equal(JsonSerializer.Serialize(entry, Json), JsonSerializer.Serialize(saved.Queue.Single(), Json));
        Assert.Equal(JsonSerializer.Serialize(pins, Json), JsonSerializer.Serialize(saved.Pins, Json));
        Assert.Equal([tryMade], saved.Tries);
        foreach (var file in Directory.GetFiles(folder))
        {
            var bytes = await File.ReadAllBytesAsync(file);
            var text = System.Text.Encoding.Latin1.GetString(bytes);
            Assert.DoesNotContain("Maya", text, StringComparison.Ordinal);
            Assert.DoesNotContain("liams-hash", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Liam", text, StringComparison.Ordinal);
            // Not JSON. (It used to check only that the first byte wasn't "{", which an encrypted
            // file's random first byte is once in 256 runs.)
            Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(bytes));
        }
    }

    [Fact]
    public async Task WithAnotherKey_TheFilesCantBeRead_AndAreSetAside()
    {
        await Encrypted().SavePinsAsync(new KeptPins(Now, [], "Sunrise Main Street", "Busy Bees tablet"));
        await Encrypted().SaveQueueAsync([new(Now, new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, Now, ChildId: Guid.NewGuid()))]);
        var otherKey = Key.Select(b => (byte)(b ^ 0xFF)).ToArray();

        var saved = await Encrypted(otherKey).ReadAsync();

        Assert.Null(saved.Pins);
        Assert.Empty(saved.Queue);
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).ToList();
        Assert.Contains(files, f => f!.StartsWith(FileClassroomDeviceCopy.PinsFile + ".unreadable-", StringComparison.Ordinal));
        Assert.Contains(files, f => f!.StartsWith(FileClassroomDeviceCopy.QueueFile + ".unreadable-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEncryptedFile_MovedInPlaceOfAnother_OrChanged_CantBeRead()
    {
        var copy = Encrypted();
        await copy.SaveTriesAsync([new LocalTry(Guid.NewGuid(), Guid.NewGuid(), TabletUnlockOutcome.WrongPin, Now)]);
        await copy.SaveQueueAsync([new(Now, new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, Now, ChildId: Guid.NewGuid()))]);
        // The queue's file put in place of the tries' file: the name is bound into each file's encryption.
        File.Copy(Path.Combine(folder, FileClassroomDeviceCopy.QueueFile), Path.Combine(folder, FileClassroomDeviceCopy.TriesFile), overwrite: true);
        // And one byte of the queue's file changed.
        var queuePath = Path.Combine(folder, FileClassroomDeviceCopy.QueueFile);
        var bytes = await File.ReadAllBytesAsync(queuePath);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(queuePath, bytes);

        var saved = await Encrypted().ReadAsync();

        Assert.Empty(saved.Tries);
        Assert.Empty(saved.Queue);
    }

    [Fact]
    public async Task APlainFile_IsntReadByAnEncryptedCopy()
    {
        await new FileClassroomDeviceCopy(folder).SavePinsAsync(new KeptPins(Now, [], "Sunrise Main Street", "Busy Bees tablet"));

        Assert.Null((await Encrypted().ReadAsync()).Pins);
    }

    [Fact]
    public async Task AKeyOfTheWrongSize_IsRefused()
    {
        var copy = Encrypted(new byte[16]);

        await Assert.ThrowsAsync<ArgumentException>(() => copy.SaveQueueAsync([]));
    }

    [Fact]
    public async Task TheKey_IsMadeOnce_InSecureStorage_AndABadOneIsReplaced()
    {
        var secrets = new MemorySecrets();

        var first = await DeviceCopyKey.GetOrCreateAsync(secrets);
        var again = await DeviceCopyKey.GetOrCreateAsync(secrets);

        Assert.Equal(DeviceCopyKey.Size, first.Length);
        Assert.Equal(first, again);
        Assert.Equal(Convert.ToBase64String(first), secrets.Values[DeviceCopyKey.SecretKey]);

        secrets.Values[DeviceCopyKey.SecretKey] = "not base64!";
        var replaced = await DeviceCopyKey.GetOrCreateAsync(secrets);
        Assert.Equal(DeviceCopyKey.Size, replaced.Length);
        Assert.NotEqual(first, replaced);
    }
}
