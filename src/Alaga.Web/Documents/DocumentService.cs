using System.Security.Cryptography;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Documents;

/// <summary>A centre whose documents the signed-in person publishes.</summary>
public sealed record DocumentCentre(Guid Id, string Name);

/// <summary>One version of a document, without its file.</summary>
public sealed record DocumentVersion(
    Guid Id, DocumentKind Kind, int Version, string Title, string? Note, string FileName, int Bytes, DateTimeOffset PublishedAt, string PublishedByName);

/// <summary>
/// Whether a child's family signed a document's current version: who signed and when, or the
/// guardians who could and haven't, or none with an account. <see cref="StartsOn"/> is set for a
/// child who hasn't started yet: the handbook goes to a family before their child starts too.
/// </summary>
public sealed record FamilySignature(
    Guid ChildId, string ChildName, string? RoomName, DateOnly? StartsOn, string? SignedByName, DateTimeOffset? SignedAt, IReadOnlyList<string> Unsigned);

/// <summary>A current document with every family's signature.</summary>
public sealed record DocumentStatus(DocumentVersion Current, IReadOnlyList<FamilySignature> Families)
{
    public int Signed => Families.Count(f => f.SignedAt is not null);
}

/// <summary>A centre's documents as its managers see them: the current version of each kind, with signatures, and the earlier versions.</summary>
/// <param name="Province">The centre's province, whose kinds of document can be published (<see cref="DocumentService.KindsIn"/>).</param>
public sealed record CentreDocuments(
    Guid CentreId, string CentreName, string Province, IReadOnlyList<DocumentStatus> Current, IReadOnlyList<DocumentVersion> Earlier);

/// <summary>A current document as a family sees it: theirs to read, and whether they signed it.</summary>
public sealed record FamilyDocument(Guid Id, string CentreName, DocumentKind Kind, int Version, string Title, string? Note, DateTimeOffset PublishedAt, DateTimeOffset? SignedAt, string? SignedByName);

/// <summary>A document's file to send.</summary>
public sealed record DocumentFile(byte[] Content, string FileName);

/// <summary>
/// The parent handbook and program statement (Milestone 2.6, task 2). A centre's managers publish
/// each as a PDF; a change is a new version. Families of children at the centre read the current
/// version and sign that they did, by typing their name, on their own account; the managers see,
/// child by child, which families signed and which haven't. O. Reg. 137/15, s. 45(2)(b) has the
/// handbook given to a family when their child starts and whenever it changes, and s. 45(1)(b) puts
/// the program statement in it (s. 46 is the program statement itself; checked on e-Laws, Dec 6,
/// 2026): the signature records that the family had it. The regulation asks for no signature; it
/// is the centre's own evidence.
/// </summary>
public sealed class DocumentService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, FamilyService family)
{
    public const string NotAllowed = "You can't publish documents at this centre.";

    public const string NotYours = "That document isn't one for your family.";

    /// <summary>
    /// The kinds a centre publishes, by province. The program statement is Ontario's (O. Reg. 137/15,
    /// s. 46); a parent handbook is where any centre tells its families how it works.
    /// </summary>
    public static IReadOnlyList<DocumentKind> KindsIn(string province) => province == Provinces.Ontario
        ? [DocumentKind.ParentHandbook, DocumentKind.ProgramStatement]
        : [DocumentKind.ParentHandbook];

    /// <summary>How each kind is called, and its title until the centre writes one.</summary>
    public static string Describe(DocumentKind kind) => kind switch
    {
        DocumentKind.ParentHandbook => Words.Of("Parent handbook"),
        DocumentKind.ProgramStatement => Words.Of("Program statement"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The centres whose documents the signed-in person publishes.</summary>
    public async Task<IReadOnlyList<DocumentCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await db.Centres.AsNoTracking().OrderBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken))
            .Where(c => SetupAccess.CanManageDocuments(currentUser.User, c.Id))
            .Select(c => new DocumentCentre(c.Id, c.Name))
            .ToList();
    }

    /// <summary>What is wrong with a document to publish, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(string? title, string? note, string? fileName, byte[]? content)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(title))
        {
            problems.Add(Words.Of("Give the document a title."));
        }
        else if (title.Trim().Length > CentreDocument.MaxTitleLength)
        {
            problems.Add(Words.Of("The title can be at most {0} characters.", CentreDocument.MaxTitleLength));
        }
        if (note?.Trim().Length > CentreDocument.MaxNoteLength)
        {
            problems.Add(Words.Of("What changed can be at most {0} characters.", CentreDocument.MaxNoteLength));
        }
        if (content is null || content.Length == 0)
        {
            problems.Add(Words.Of("Choose the PDF to publish."));
        }
        else if (content.Length > CentreDocument.MaxBytes)
        {
            problems.Add(Words.Of("The PDF is larger than {0} MB. Save it smaller (for example, with smaller pictures).", CentreDocument.MaxBytes / (1024 * 1024)));
        }
        else if (!IsPdf(content))
        {
            problems.Add(Words.Of("{0} isn't a PDF. Save the document as PDF and choose it again.", string.IsNullOrWhiteSpace(fileName) ? Words.Of("The file") : fileName.Trim()));
        }
        return problems;
    }

    /// <summary>A PDF starts with "%PDF-" (ISO 32000-1, 7.5.2, the file header).</summary>
    public static bool IsPdf(byte[] content) =>
        content is { Length: >= 5 } && content[0] == '%' && content[1] == 'P' && content[2] == 'D' && content[3] == 'F' && content[4] == '-';

    /// <summary>A file name for the download: the one given, ending in .pdf, without folders.</summary>
    public static string FileNameFor(string? fileName, string title)
    {
        // Some browsers send the whole path; either separator, whatever the server's system.
        var name = (fileName?.Trim() ?? "").Split('/', '\\')[^1];
        if (string.IsNullOrWhiteSpace(name))
        {
            name = title.Trim();
        }
        if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            name += ".pdf";
        }
        return name.Length <= CentreDocument.MaxFileNameLength ? name : name[^CentreDocument.MaxFileNameLength..];
    }

    /// <summary>Publishes a new version of a centre's document. Nothing when published; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> PublishAsync(
        Guid centreId, DocumentKind kind, string? title, string? note, string? fileName, byte[]? content, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageDocuments(currentUser.User, centreId))
        {
            return [Words.Of(NotAllowed)];
        }
        var problems = Check(title, note, fileName, content);
        if (problems.Count > 0)
        {
            return problems;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return [Words.Of(NotAllowed)];
        }
        if (!KindsIn(centre.Province).Contains(kind))
        {
            return [Words.Of("Choose a document from the list.")];
        }
        var version = (await db.CentreDocuments.Where(d => d.CentreId == centreId && d.Kind == kind).MaxAsync(d => (int?)d.Version, cancellationToken) ?? 0) + 1;
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        db.CentreDocuments.Add(new CentreDocument
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centreId, Kind = kind, Version = version,
            Title = title!.Trim(), Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), FileName = FileNameFor(fileName, title),
            Content = content!, Sha256 = SHA256.HashData(content!), PublishedAtUtc = time.GetUtcNow(), PublishedByName = name[..Math.Min(name.Length, 200)],
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return [Words.Of("Someone else published a new version at the same moment. Look at the list, then publish again if you still need to.")];
        }
        return [];
    }

    /// <summary>A centre's documents and signatures, for its managers.</summary>
    public async Task<CentreDocuments> ForCentreAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageDocuments(currentUser.User, centreId))
        {
            throw new SetupRefusedException(Words.Of(NotAllowed));
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of(NotAllowed));
        return await LoadAsync(db, centre, time.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// A centre's documents and every family's signature of the current versions, with no access
    /// check: for <see cref="ForCentreAsync"/> and the inspection dashboard (Milestone 3.6, task 2),
    /// which check it themselves.
    /// </summary>
    internal static async Task<CentreDocuments> LoadAsync(AlagaDbContext db, Centre centre, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var centreId = centre.Id;
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var versions = (await db.CentreDocuments.AsNoTracking()
                .Where(d => d.CentreId == centreId)
                .Select(d => new { d.Id, d.Kind, d.Version, d.Title, d.Note, d.FileName, Bytes = d.Content.Length, d.PublishedAtUtc, d.PublishedByName })
                .ToListAsync(cancellationToken))
            .OrderBy(d => d.Kind).ThenByDescending(d => d.Version)
            .Select(d => new DocumentVersion(d.Id, d.Kind, d.Version, d.Title, d.Note, d.FileName, d.Bytes, TimeZoneInfo.ConvertTime(d.PublishedAtUtc, zone), d.PublishedByName))
            .ToList();
        var current = versions.GroupBy(v => v.Kind).Select(g => g.First()).ToList();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

        // Each child at the centre, including those still to start, and their guardians with an
        // account (as for the family app: not one who may not pick up).
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new
            {
                c.Id, c.FirstName, c.LastName, c.PreferredName, c.StartDate, Room = c.Room == null ? null : c.Room.Name,
                Guardians = c.Contacts
                    .Where(l => l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp && l.Contact.UserId != null)
                    .Select(l => new { UserId = l.Contact.UserId!.Value, l.Contact.FullName })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);
        var currentIds = current.Select(d => d.Id).ToList();
        var signatures = await db.DocumentAcknowledgements.AsNoTracking()
            .Where(a => currentIds.Contains(a.DocumentId))
            .Select(a => new { a.DocumentId, a.UserId, a.SignedByName, a.SignedAtUtc })
            .ToListAsync(cancellationToken);

        var statuses = current.Select(document => new DocumentStatus(document, children
            .Select(child =>
            {
                var signed = signatures
                    .Where(s => s.DocumentId == document.Id && child.Guardians.Any(g => g.UserId == s.UserId))
                    .OrderBy(s => s.SignedAtUtc)
                    .FirstOrDefault();
                var name = $"{(string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName)} {child.LastName}";
                return new FamilySignature(
                    child.Id, name, child.Room, child.StartDate > today ? child.StartDate : null, signed?.SignedByName,
                    signed is null ? null : TimeZoneInfo.ConvertTime(signed.SignedAtUtc, zone),
                    signed is null ? child.Guardians.Select(g => g.FullName).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList() : []);
            })
            // Families who haven't signed first, so the list reads as who to remind.
            .OrderBy(f => f.SignedAt is not null)
            .ThenBy(f => f.ChildName, StringComparer.CurrentCultureIgnoreCase)
            .ToList())).ToList();
        return new CentreDocuments(centre.Id, centre.Name, centre.Province, statuses, versions.Except(current).ToList());
    }

    /// <summary>The current documents of the signed-in parent's centres, with whether they signed each.</summary>
    public async Task<IReadOnlyList<FamilyDocument>> MineAsync(CancellationToken cancellationToken = default)
    {
        if (AlagaClaims.UserIdOf(currentUser.User) is not { } userId)
        {
            return [];
        }
        var centres = (await family.MyLinksAsync(childId: null, cancellationToken)).Select(l => l.Child.Centre).DistinctBy(c => c.Id).ToList();
        if (centres.Count == 0)
        {
            return [];
        }
        var centreIds = centres.Select(c => c.Id).ToList();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var documents = (await db.CentreDocuments.AsNoTracking()
                .Where(d => centreIds.Contains(d.CentreId))
                .Select(d => new { d.Id, d.CentreId, d.Kind, d.Version, d.Title, d.Note, d.PublishedAtUtc })
                .ToListAsync(cancellationToken))
            .GroupBy(d => (d.CentreId, d.Kind))
            .Select(g => g.MaxBy(d => d.Version)!)
            .ToList();
        var ids = documents.Select(d => d.Id).ToList();
        var mine = await db.DocumentAcknowledgements.AsNoTracking()
            .Where(a => ids.Contains(a.DocumentId) && a.UserId == userId)
            .ToDictionaryAsync(a => a.DocumentId, cancellationToken);
        return documents
            .Select(d =>
            {
                var centre = centres.Single(c => c.Id == d.CentreId);
                var zone = CentreTime.Zone(centre.TimeZoneId);
                var signed = mine.GetValueOrDefault(d.Id);
                return new FamilyDocument(d.Id, centre.Name, d.Kind, d.Version, d.Title, d.Note, TimeZoneInfo.ConvertTime(d.PublishedAtUtc, zone),
                    signed is null ? null : TimeZoneInfo.ConvertTime(signed.SignedAtUtc, zone), signed?.SignedByName);
            })
            .OrderBy(d => d.SignedAt is not null).ThenBy(d => d.CentreName).ThenBy(d => d.Kind)
            .ToList();
    }

    /// <summary>
    /// Signs that the parent read a document: it must be the current version of one at their
    /// child's centre. Nothing when signed (or already signed); otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> SignAsync(Guid documentId, string? typedName, bool confirmed, CancellationToken cancellationToken = default)
    {
        var document = (await MineAsync(cancellationToken)).FirstOrDefault(d => d.Id == documentId);
        if (document is null || AlagaClaims.UserIdOf(currentUser.User) is not { } userId)
        {
            return [Words.Of(NotYours)];
        }
        if (document.SignedAt is not null)
        {
            return [];
        }
        var problems = new List<string>();
        var name = typedName?.Trim();
        if (!confirmed)
        {
            problems.Add(Words.Of("Tick the box to say you read the {0}.", document.Title));
        }
        if (string.IsNullOrEmpty(name))
        {
            problems.Add(Words.Of("Type your full name to sign."));
        }
        else if (name.Length > DocumentAcknowledgement.MaxNameLength)
        {
            problems.Add(Words.Of("Your name can be at most {0} characters.", DocumentAcknowledgement.MaxNameLength));
        }
        if (problems.Count > 0)
        {
            return problems;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var organisationId = await db.CentreDocuments.Where(d => d.Id == documentId).Select(d => d.OrganisationId).SingleAsync(cancellationToken);
        db.DocumentAcknowledgements.Add(new DocumentAcknowledgement
        {
            Id = Guid.NewGuid(), OrganisationId = organisationId, DocumentId = documentId, UserId = userId, SignedByName = name!, SignedAtUtc = time.GetUtcNow(),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Signed a moment ago, from another tab.
        }
        return [];
    }

    /// <summary>
    /// A document's PDF: for the centre's managers and staff, and for the families of children at the
    /// centre (any version, so they can see what they signed). Null for anyone else.
    /// </summary>
    public async Task<DocumentFile?> FileAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var document = await db.CentreDocuments.AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new { d.CentreId, d.Content, d.FileName })
            .SingleOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return null;
        }
        var allowed = SetupAccess.CanManageDocuments(currentUser.User, document.CentreId)
            || ChildrenAccess.CanSee(currentUser.User, document.CentreId)
            || (await family.MyLinksAsync(childId: null, cancellationToken)).Any(l => l.Child.CentreId == document.CentreId);
        return allowed ? new DocumentFile(document.Content, document.FileName) : null;
    }
}
