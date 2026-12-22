using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Children.Import;

public enum RowState
{
    /// <summary>Will be added.</summary>
    Ready,

    /// <summary>A child with this name and date of birth is already at the centre: skipped.</summary>
    AlreadyHere,

    /// <summary>Has problems: skipped until they are fixed in the file.</summary>
    HasProblems,
}

/// <summary>One row of the preview: the row as read, what happens to it, and its problems.</summary>
public sealed record PreviewRow(ImportedRow Row, RowState State, string? RoomName, IReadOnlyList<string> Problems);

public sealed record ImportPreview(
    Guid CentreId, string CentreName, string? Error, IReadOnlyList<string> IgnoredColumns, IReadOnlyList<PreviewRow> Rows)
{
    public int Ready => Rows.Count(r => r.State == RowState.Ready);

    public int AlreadyHere => Rows.Count(r => r.State == RowState.AlreadyHere);

    public int WithProblems => Rows.Count(r => r.State == RowState.HasProblems);
}

public sealed record ImportResult(int ChildrenAdded, int ContactsAdded, int ContactsReused, int AlreadyHere, int Skipped);

/// <summary>
/// Imports children from a spreadsheet into one centre (Milestone 1.1, task 3). A preview first
/// shows what each row will do; the import then checks every row again against the database as
/// it is at that moment and adds the ready rows in one transaction, so it lands whole or not at
/// all. Rows with problems are reported by line number and skipped; the rest import. A guardian
/// named on two children's rows (siblings), or already in the organisation with the same email,
/// is one contact linked to each child.
/// </summary>
public sealed class ChildImportService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ChildrenService children)
{
    public async Task<ImportPreview> PreviewAsync(Guid centreId, byte[] file, CancellationToken cancellationToken = default)
    {
        RequireManager(centreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await CheckAsync(db, centreId, file, cancellationToken);
    }

    public async Task<ImportResult> ImportAsync(Guid centreId, byte[] file, CancellationToken cancellationToken = default)
    {
        RequireManager(centreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var preview = await CheckAsync(db, centreId, file, cancellationToken);
        if (preview.Error is not null)
        {
            throw new ChildrenRefusedException(preview.Error);
        }

        var centre = await db.Centres.SingleAsync(c => c.Id == centreId, cancellationToken);
        var rooms = await RoomsAsync(db, centreId, cancellationToken);
        var now = time.GetUtcNow();

        // People already in the organisation, found by email, so a sibling's guardian added
        // earlier on screen or in another import is linked rather than added twice.
        var emails = preview.Rows.Where(r => r.State == RowState.Ready)
            .SelectMany(r => r.Row.Contacts).Select(c => c.Email).OfType<string>()
            .Select(e => e.ToUpperInvariant()).Distinct().ToList();
        var existing = (await db.Contacts.Where(c => c.Email != null && emails.Contains(c.Email.ToUpper())).ToListAsync(cancellationToken))
            .GroupBy(c => "email:" + c.Email!.ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.CreatedAtUtc).First());

        var contacts = new Dictionary<string, Contact>(existing);
        var added = 0;
        var contactsAdded = 0;
        var contactsReused = new HashSet<Guid>();
        foreach (var row in preview.Rows.Where(r => r.State == RowState.Ready).Select(r => r.Row))
        {
            var child = new Child
            {
                Id = Guid.NewGuid(),
                OrganisationId = centre.OrganisationId,
                CentreId = centre.Id,
                RoomId = row.RoomName is null ? null : rooms[row.RoomName].Id,
                FirstName = row.FirstName,
                LastName = row.LastName,
                PreferredName = row.PreferredName,
                DateOfBirth = row.DateOfBirth!.Value,
                StartDate = row.StartDate,
                CreatedAtUtc = now,
            };
            db.Children.Add(child);
            added++;

            foreach (var person in row.Contacts)
            {
                if (contacts.TryGetValue(person.Key, out var contact))
                {
                    if (existing.ContainsValue(contact))
                    {
                        contactsReused.Add(contact.Id);
                    }
                }
                else
                {
                    contact = new Contact
                    {
                        Id = Guid.NewGuid(),
                        OrganisationId = centre.OrganisationId,
                        FullName = person.FullName,
                        Phone = person.Phone,
                        Email = person.Email,
                        CreatedAtUtc = now,
                    };
                    db.Contacts.Add(contact);
                    contacts[person.Key] = contact;
                    contactsAdded++;
                }

                db.ChildContacts.Add(new ChildContact
                {
                    Id = Guid.NewGuid(),
                    OrganisationId = centre.OrganisationId,
                    ChildId = child.Id,
                    ContactId = contact.Id,
                    Relationship = person.Relationship,
                    IsGuardian = person.IsGuardian,
                    IsEmergencyContact = person.IsEmergencyContact,
                    Pickup = person.Pickup,
                    CreatedAtUtc = now,
                });
            }

            foreach (var alert in row.Alerts)
            {
                db.HealthAlerts.Add(new HealthAlert
                {
                    Id = Guid.NewGuid(),
                    OrganisationId = centre.OrganisationId,
                    ChildId = child.Id,
                    Kind = alert.Kind,
                    Name = alert.Name,
                    IsSevere = alert.IsSevere,
                    CreatedAtUtc = now,
                });
            }
        }

        // "All changes in a single call to SaveChanges are applied in a transaction" (EF Core docs,
        // Saving data, Transactions; checked Dec 4, 2026): every child lands, or none does.
        await db.SaveChangesAsync(cancellationToken);
        // Guardians whose email already has a parent's sign-in here are linked to it (QA BUG-003).
        await FamilyAccountLinker.LinkAsync(db, emails, cancellationToken);
        return new ImportResult(added, contactsAdded, contactsReused.Count, preview.AlreadyHere, preview.WithProblems);
    }

    private async Task<ImportPreview> CheckAsync(AlagaDbContext db, Guid centreId, byte[] file, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new ChildrenRefusedException(Words.Of("That centre wasn't found."));
        var read = ChildImportFile.Read(file, children.TodayAt(centre.TimeZoneId), centre.Province);
        if (read.Error is not null)
        {
            return new ImportPreview(centre.Id, centre.Name, read.Error, read.IgnoredColumns, []);
        }

        var rooms = await RoomsAsync(db, centreId, cancellationToken);
        var here = (await db.Children.AsNoTracking()
                .Where(c => c.CentreId == centreId)
                .Select(c => new { c.FirstName, c.LastName, c.DateOfBirth })
                .ToListAsync(cancellationToken))
            .Select(c => ChildKey(c.FirstName, c.LastName, c.DateOfBirth))
            .ToHashSet();

        var inFile = new Dictionary<string, int>();
        var rows = new List<PreviewRow>();
        foreach (var row in read.Rows)
        {
            var problems = row.Problems.ToList();
            string? roomName = null;
            if (row.RoomName is not null)
            {
                if (rooms.TryGetValue(row.RoomName, out var room))
                {
                    roomName = room.Name;
                }
                else
                {
                    problems.Add(rooms.Count == 0
                        ? Words.Of("There's no room \"{0}\": {1} has no rooms yet. Add them on Rooms first.", row.RoomName, centre.Name)
                        : Words.Of("There's no room \"{0}\" at {1}. Its rooms are {2}.", row.RoomName, centre.Name, string.Join(", ", rooms.Values.Select(r => r.Name).Distinct().Order())));
                }
            }

            var state = RowState.HasProblems;
            if (problems.Count == 0 && row.DateOfBirth is { } dob)
            {
                var key = ChildKey(row.FirstName, row.LastName, dob);
                if (here.Contains(key))
                {
                    state = RowState.AlreadyHere;
                }
                else if (inFile.TryGetValue(key, out var firstLine))
                {
                    problems.Add(Words.Of("The same child is on line {0}.", firstLine));
                }
                else
                {
                    inFile[key] = row.Line;
                    state = RowState.Ready;
                }
            }
            rows.Add(new PreviewRow(row, state, roomName, problems));
        }

        return new ImportPreview(centre.Id, centre.Name, null, read.IgnoredColumns, rows);
    }

    private static async Task<Dictionary<string, Room>> RoomsAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        (await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).ToListAsync(cancellationToken))
            .ToDictionary(r => r.Name.Trim(), StringComparer.OrdinalIgnoreCase);

    private static string ChildKey(string firstName, string lastName, DateOnly dateOfBirth) =>
        $"{firstName.Trim().ToUpperInvariant()}|{lastName.Trim().ToUpperInvariant()}|{dateOfBirth:yyyy-MM-dd}";

    private void RequireManager(Guid centreId)
    {
        if (!ChildrenAccess.CanManage(currentUser.User, centreId))
        {
            throw new ChildrenRefusedException(Words.Of("You can't change children's records at that centre."));
        }
    }
}
