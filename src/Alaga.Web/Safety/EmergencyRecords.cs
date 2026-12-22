using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Incidents;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Safety;

/// <summary>A room's children on the emergency records; <see cref="RoomId"/> is null for children with no room yet.</summary>
public sealed record EmergencyRoom(Guid? RoomId, string Name, IReadOnlyList<EmergencyRecord> Children);

/// <summary>A child whose emergency record lacks something the rules ask for.</summary>
public sealed record EmergencyGap(Guid ChildId, string ChildName, string RoomName, DateOnly? StartsOn, IReadOnlyList<string> Missing)
{
    /// <summary>"Missing: a parent's phone number; an emergency contact who isn't a parent."</summary>
    public string Text => Words.Of("Missing: {0}.", string.Join("; ", Missing));
}

/// <summary>A centre's emergency records, room by room, by the children's names.</summary>
public sealed record CentreEmergencyRecords(Guid CentreId, string CentreName, string Province, string TimeZoneId, IReadOnlyList<EmergencyRoom> Rooms)
{
    public int Total => Rooms.Sum(r => r.Children.Count);

    /// <summary>What is missing, in the rooms' order.</summary>
    public IReadOnlyList<EmergencyGap> Gaps { get; } = Rooms
        .SelectMany(r => r.Children.Select(c => new EmergencyGap(c.ChildId, c.ChildName, r.Name, c.StartsOn, EmergencyRecordRules.Missing(c))))
        .Where(g => g.Missing.Count > 0)
        .ToList();
}

/// <summary>
/// The portable emergency records of a centre whose province asks for them (Alberta plan, task 8;
/// <see cref="EmergencyRecordRules"/>): what Safety lists and prints for the centre's managers, one
/// sheet for each room, and what the classroom tablet keeps for use without a connection. They are
/// made from the children's records each time, so there is nothing else to keep up to date.
/// </summary>
public sealed class EmergencyRecordService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    /// <summary>
    /// A centre's records for its managers; null when the centre isn't the person's to manage, or
    /// its province doesn't ask for them.
    /// </summary>
    public async Task<CentreEmergencyRecords?> ForCentreAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.Id, c.Name, c.Province, c.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (centre is null || !EmergencyRecordRules.AppliesIn(centre.Province) || !StaffAccess.CanManage(currentUser.User, centre.Id))
        {
            return null;
        }
        var today = TimesheetRules.LocalDay(time.GetUtcNow(), CentreTime.Zone(centre.TimeZoneId));
        var records = (await RecordsAsync(db, centreId, today, cancellationToken)).ToLookup(r => r.RoomId, r => r.Record);
        var rooms = (await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new EmergencyRoom(r.Id, r.Name, records[r.Id].ToList()))
            .ToList();
        if (records[null].Any())
        {
            rooms.Add(new EmergencyRoom(null, Words.Of("No room yet"), records[null].ToList()));
        }
        return new CentreEmergencyRecords(centre.Id, centre.Name, centre.Province, centre.TimeZoneId, rooms);
    }

    /// <summary>
    /// The sheets as a PDF: one room's, or every room's one after another when
    /// <paramref name="room"/> is null. Null as for <see cref="ForCentreAsync"/>, and when the room
    /// isn't there or has no children.
    /// </summary>
    public async Task<IncidentPdfFile?> PdfAsync(Guid centreId, EmergencySheet? room, CancellationToken cancellationToken = default)
    {
        var records = await ForCentreAsync(centreId, cancellationToken);
        var rooms = records?.Rooms.Where(r => r.Children.Count > 0 && (room is null || r.RoomId == room.RoomId)).ToList();
        if (records is null || rooms is not { Count: > 0 })
        {
            return null;
        }
        var now = time.GetUtcNow();
        var name = room is null ? records.CentreName : rooms[0].Name;
        var day = TimesheetRules.LocalDay(now, CentreTime.Zone(records.TimeZoneId));
        return new IncidentPdfFile(
            EmergencySheetMaker.Make(records with { Rooms = rooms }, now),
            $"{Slug(name)}-emergency-records-{day:yyyy-MM-dd}.pdf");
    }

    /// <summary>
    /// Every child of a centre with their usual room and emergency record, by name. The caller has
    /// checked that the person may see them.
    /// </summary>
    /// <param name="today">The day at the centre: a child whose first day is later says so.</param>
    public static async Task<IReadOnlyList<(Guid? RoomId, EmergencyRecord Record)>> RecordsAsync(
        AlagaDbContext db, Guid centreId, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new
            {
                c.Id, c.RoomId, c.FirstName, c.LastName, c.PreferredName, c.DateOfBirth, c.StartDate,
                Alerts = c.HealthAlerts.Select(a => new { a.Kind, a.Name, a.IsSevere, a.Instructions }).ToList(),
            })
            .ToListAsync(cancellationToken);
        var contacts = (await db.ChildContacts.AsNoTracking()
                .Where(l => l.Child.CentreId == centreId)
                .Select(l => new { l.ChildId, l.Relationship, l.IsGuardian, l.IsEmergencyContact, l.Pickup, l.Contact.FullName, l.Contact.Phone })
                .ToListAsync(cancellationToken))
            .OrderBy(l => l.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToLookup(l => l.ChildId);
        var immunizations = await ImmunizationRules.LatestAsync(db, children.Select(c => c.Id).ToList(), cancellationToken);

        return children
            .Select(c =>
            {
                var people = contacts[c.Id]
                    .Select(l => (l.IsGuardian, l.IsEmergencyContact, Person: new EmergencyPerson(
                        l.FullName, l.Relationship, string.IsNullOrWhiteSpace(l.Phone) ? null : l.Phone.Trim(), l.Pickup == PickupPermission.MayNotPickUp)))
                    .ToList();
                var goesBy = c.PreferredName?.Trim();
                return (c.RoomId, new EmergencyRecord(
                    c.Id, $"{c.FirstName} {c.LastName}",
                    string.IsNullOrEmpty(goesBy) || string.Equals(goesBy, c.FirstName, StringComparison.CurrentCultureIgnoreCase) ? null : goesBy,
                    c.DateOfBirth, c.StartDate > today ? c.StartDate : null,
                    people.Where(p => p.IsGuardian).Select(p => p.Person).ToList(),
                    people.Where(p => p.IsEmergencyContact && !p.IsGuardian).Select(p => p.Person).ToList(),
                    c.Alerts
                        .OrderByDescending(a => a.IsSevere)
                        .ThenBy(a => a.Kind)
                        .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(a => new EmergencyHealthNote(ChildrenService.KindText(a.Kind), a.Name, a.IsSevere, string.IsNullOrWhiteSpace(a.Instructions) ? null : a.Instructions.Trim()))
                        .ToList(),
                    immunizations.GetValueOrDefault(c.Id) is { } latest ? ImmunizationText(latest) : null,
                    people.Where(p => p.Person.MayNotPickUp).Select(p => p.Person).ToList()));
            })
            .OrderBy(r => r.Item2.ChildName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>"Record received March 3, 2026. Up to date at 18 months": the day, and the centre's note if there is one.</summary>
    private static string ImmunizationText(ImmunizationRow latest)
    {
        var received = Words.Of("Record received {0}.", Dates.Format(latest.ReceivedOn, "MMMM d, yyyy"));
        return string.IsNullOrWhiteSpace(latest.Note) ? received : $"{received} {latest.Note.Trim()}";
    }

    private static string Slug(string name)
    {
        var letters = new string(name.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());
        var words = letters.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? "room" : string.Join('-', words);
    }
}

/// <summary>Which room's sheet to print: a room, or the children with no room yet (null).</summary>
public sealed record EmergencySheet(Guid? RoomId);
