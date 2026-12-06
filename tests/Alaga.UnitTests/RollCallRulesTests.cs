using Alaga.Data.Entities;
using Alaga.Web.Safety;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.5, task 3: an emergency roll call's reason, its rooms and its progress.</summary>
public class RollCallRulesTests
{
    private static readonly Guid BusyBees = Guid.NewGuid();
    private static readonly Guid TinySteps = Guid.NewGuid();

    private static EmergencyRollCallEntry Entry(RollCallPersonKind kind, string name, Guid? roomId, string? roomName, bool accounted = false) => new()
    {
        Id = Guid.NewGuid(), Kind = kind, PersonId = Guid.NewGuid(), Name = name, RoomId = roomId, RoomName = roomName,
        AccountedAtUtc = accounted ? DateTimeOffset.UtcNow : null, AccountedByName = accounted ? "Dana Director" : null,
    };

    [Fact]
    public void ARollCall_NeedsAReason()
    {
        Assert.Equal(["Say why: for example \"Fire alarm\" or \"Fire drill\"."], RollCallRules.CheckReason(" "));
        Assert.Equal(["Keep the reason to 200 characters."], RollCallRules.CheckReason(new string('x', 201)));
        Assert.Empty(RollCallRules.CheckReason("Fire alarm"));
    }

    [Fact]
    public void TheRooms_ComeInTheCentresOrder_ChildrenThenStaff_ThenStaffInNoRoom()
    {
        var rooms = RollCallRules.Rooms(
            [
                Entry(RollCallPersonKind.Staff, "Rosa Bianchi", null, null),
                Entry(RollCallPersonKind.Staff, "Liam Fraser", BusyBees, "Busy Bees", accounted: true),
                Entry(RollCallPersonKind.Child, "Maya Santos", BusyBees, "Busy Bees", accounted: true),
                Entry(RollCallPersonKind.Child, "Aria Chen", BusyBees, "Busy Bees"),
                Entry(RollCallPersonKind.Child, "Isla Brown", TinySteps, "Tiny Steps"),
            ],
            [(BusyBees, "Busy Bees"), (TinySteps, "Tiny Steps")]);

        Assert.Equal(["Busy Bees", "Tiny Steps", "Staff not in a room"], rooms.Select(r => r.Name));
        Assert.Equal(["Aria Chen", "Maya Santos"], rooms[0].Children.Select(p => p.Name));
        Assert.Equal(["Liam Fraser"], rooms[0].Staff.Select(p => p.Name));
        Assert.Equal((2, 3), (rooms[0].Accounted, rooms[0].Total));
        Assert.Equal(["Rosa Bianchi"], rooms[2].Staff.Select(p => p.Name));
    }

    [Fact]
    public void TheProgress_SaysWhenEveryoneIsAccountedFor()
    {
        Assert.Equal("2 of 5 accounted for.", RollCallRules.Progress(2, 5));
        Assert.Equal("Everyone is accounted for: 5 of 5.", RollCallRules.Progress(5, 5));
        Assert.Equal("Nobody was checked in or on the clock.", RollCallRules.Progress(0, 0));
    }
}
