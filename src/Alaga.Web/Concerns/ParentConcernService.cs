using System.Linq.Expressions;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Alaga.Web.Push;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Concerns;

/// <summary>A centre whose parents' concerns the signed-in person handles.</summary>
/// <param name="AnswerDays">Within how many business days its policy has a first answer.</param>
/// <param name="IsOwner">Whether the person may keep a concern from everyone else who runs the centre.</param>
/// <param name="Parents">The guardians on file, by name.</param>
public sealed record ConcernCentre(
    Guid Id, string Name, string Province, DateTime NowLocal, int AnswerDays, bool IsOwner,
    IReadOnlyList<ConcernParent> Parents, IReadOnlyList<ConcernChild> Children);

/// <summary>A guardian on file, with the children at the centre they are one for.</summary>
public sealed record ConcernParent(Guid ContactId, string Name, IReadOnlyList<ConcernChild> Children);

public sealed record ConcernChild(Guid Id, string Name);

/// <summary>A concern to write down that a parent didn't raise on their own page.</summary>
/// <param name="ContactId">The guardian who raised it, or null for someone else, by <paramref name="Name"/>.</param>
/// <param name="Answer">What they were told then and there, if they were.</param>
public sealed record ConcernToWriteDown(
    Guid? ContactId, string? Name, Guid? ChildId, ConcernWay Way, DateOnly? Day, TimeOnly? At, string? Text, string? Answer, bool OwnerOnly);

/// <summary>A concern as the office sees it. Times are the centre's.</summary>
/// <param name="RecordedBy">Who wrote it down; null when the parent did, on their page.</param>
/// <param name="ReachesThem">Whether an answer on the parent's page reaches them: they raised it there, and still have an account here.</param>
/// <param name="Entries">What came of it, in the order it did.</param>
public sealed record ConcernView(
    Guid Id, Guid CentreId, string CentreName, string Province, DateOnly Today, TimeZoneInfo TimeZone,
    string RaisedBy, ConcernChild? Child, ConcernWay Way, DateTimeOffset RaisedAt, string Text, bool OwnerOnly, DateOnly AnswerDueOn,
    string? RecordedBy, DateTimeOffset RecordedAt, bool ReachesThem, IReadOnlyList<ConcernEntryRecord> Entries)
{
    public ConcernStanding Standing { get; } = ParentConcernRules.Standing(Entries.Select(e => e.Kind));

    public bool IsOpen => ParentConcernRules.IsOpen(Standing);

    public bool IsAnswered => Entries.Any(e => e.Kind == ConcernEntryKind.Answer);

    public bool IsLate => ParentConcernRules.IsLate(Standing, AnswerDueOn, Today);

    public string StandingText => ParentConcernWords.Standing(Standing, Entries, AnswerDueOn, Today);
}

/// <summary>A centre's concerns: the open ones, whoever waits for an answer first; and the last of the others.</summary>
/// <param name="DoneCount">How many are closed or taken back in all.</param>
public sealed record ConcernList(IReadOnlyList<ConcernView> Open, IReadOnlyList<ConcernView> Done, int DoneCount);

/// <summary>What a parent can raise a concern about: one of their children, or the centre in general.</summary>
public sealed record ConcernSubject(Guid CentreId, string CentreName, Guid? ChildId, string? ChildName);

/// <summary>A line of a concern on the parent's page: what they wrote back, or what they were told.</summary>
/// <param name="By">Who wrote it; null for the parent.</param>
public sealed record FamilyConcernLine(string? By, string Text, DateOnly On);

/// <summary>A concern as the parent who raised it sees it: never what the centre wrote down for itself.</summary>
public sealed record FamilyConcern(
    Guid Id, string CentreName, string? ChildName, DateOnly RaisedOn, string Text, bool OwnerOnly, DateOnly Today,
    ConcernStanding Standing, string StandingText, IReadOnlyList<FamilyConcernLine> Lines);

/// <summary>The parent's page.</summary>
/// <param name="Centres">Each centre their children go to, with its province and its days to a first answer.</param>
public sealed record FamilyConcerns(
    IReadOnlyList<(string Name, string Province, int AnswerDays)> Centres, IReadOnlyList<ConcernSubject> Subjects, IReadOnlyList<FamilyConcern> Concerns);

/// <summary>
/// The log of parents' issues and concerns (gaps in the plan, task 11). A parent raises one on their own
/// page, or some other way and a director writes it down. Whoever runs the centre keeps what they did about
/// it, and what they answered by when. The rules and their sources are in <see cref="ParentConcernRules"/>.
/// </summary>
/// <remarks>
/// Classroom tablets and educators never see any of it. A parent sees the ones they raised on their page, with
/// what they were told there. They can keep one from everyone but the owner, when it is about someone who
/// runs the centre: directors and regional managers don't find it here, in Inspection or in the audit log.
/// </remarks>
public sealed class ParentConcernService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, IEmailSender email, ILogger<ParentConcernService> logger,
    FamilyService? family = null, FamilyPushQueue? toFamilies = null)
{
    public const string Path = "/app/concerns";

    public const string FamilyPath = AppAreas.FamilyPath + "/concerns";

    public const string NotAllowed = "You can't handle parents' concerns at this centre.";

    public const string NotFound = "That concern wasn't found.";

    public const string IsDone = "This concern is closed. Open it again first.";

    /// <summary>How many of those that are closed the list shows.</summary>
    public const int DoneShown = 50;

    public static string PathOf(Guid concernId) => $"{Path}/{concernId}";

    private bool IsOwner => SetupAccess.CanManageOrganisation(currentUser.User);

    public async Task<IReadOnlyList<ConcernCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken))
            .Where(c => SetupAccess.CanHandleConcerns(currentUser.User, c.Id))
            .ToList();
        var ids = centres.Select(c => c.Id).ToList();
        var children = (await db.Children.AsNoTracking().Where(c => ids.Contains(c.CentreId))
                .Select(c => new { c.CentreId, c.Id, c.FirstName, c.LastName }).ToListAsync(cancellationToken))
            .ToLookup(c => c.CentreId, c => new ConcernChild(c.Id, $"{c.FirstName} {c.LastName}"));
        var guardians = (await db.ChildContacts.AsNoTracking().Where(l => l.IsGuardian && ids.Contains(l.Child.CentreId))
                .Select(l => new { l.Child.CentreId, l.ContactId, l.Contact.FullName, l.ChildId, l.Child.FirstName }).ToListAsync(cancellationToken))
            .ToLookup(l => l.CentreId);
        return centres
            .Select(c => new ConcernCentre(
                c.Id, c.Name, c.Province, NowAt(c.TimeZoneId), c.ConcernAnswerDays, IsOwner,
                guardians[c.Id].GroupBy(l => (l.ContactId, l.FullName))
                    .Select(g => new ConcernParent(g.Key.ContactId, g.Key.FullName, g
                        .Select(l => new ConcernChild(l.ChildId, l.FirstName)).DistinctBy(l => l.Id).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
                    .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
                children[c.Id].OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .ToList();
    }

    /// <summary>A centre's concerns; null when they aren't the signed-in person's to handle.</summary>
    public async Task<ConcernList?> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (!SetupAccess.CanHandleConcerns(currentUser.User, centreId) || !await db.Centres.AnyAsync(c => c.Id == centreId, cancellationToken))
        {
            return null;
        }
        var all = await ViewsAsync(db, c => c.CentreId == centreId, cancellationToken);
        var done = all.Where(c => !c.IsOpen).OrderByDescending(c => c.Entries[^1].RecordedAt).ToList();
        return new ConcernList(InTurn(all.Where(c => c.IsOpen)), done.Take(DoneShown).ToList(), done.Count);
    }

    /// <summary>One concern; null when it isn't the signed-in person's to handle.</summary>
    public async Task<ConcernView?> FindAsync(Guid concernId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await ViewsAsync(db, c => c.Id == concernId, cancellationToken))
            .SingleOrDefault(c => SetupAccess.CanHandleConcerns(currentUser.User, c.CentreId));
    }

    /// <summary>For the first page: every concern whose parent waits for an answer, at the centres the signed-in person runs.</summary>
    public async Task<IReadOnlyList<ConcernView>> AwaitedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().Select(c => c.Id).ToListAsync(cancellationToken))
            .Where(id => SetupAccess.CanHandleConcerns(currentUser.User, id))
            .ToList();
        return centres.Count == 0
            ? []
            : InTurn((await ViewsAsync(db, c => centres.Contains(c.CentreId), cancellationToken)).Where(c => ParentConcernRules.AwaitsAnswer(c.Standing)));
    }

    /// <summary>For Inspection: a centre's concerns past their day without a first answer. The caller has checked that the person runs the centre.</summary>
    /// <param name="forOwner">Whether it is the owner who looks, who also sees those that are only for them.</param>
    public static async Task<IReadOnlyList<ConcernView>> LateAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset now, bool forOwner, CancellationToken cancellationToken) =>
        InTurn((await ViewsAsync(db, c => c.CentreId == centreId, now, forOwner, cancellationToken)).Where(c => c.IsLate));

    /// <summary>Says within how many business days the centre's policy has a first answer. Those raised before keep their day.</summary>
    public async Task<string?> SetAnswerDaysAsync(Guid centreId, int days, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanHandleConcerns(currentUser.User, centreId))
        {
            return Words.Of(NotAllowed);
        }
        if (ParentConcernRules.CheckAnswerDays(days) is { } problem)
        {
            return problem;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Centres.SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken) is not { } centre)
        {
            return Words.Of(NotAllowed);
        }
        centre.ConcernAnswerDays = days;
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>Writes down a concern a parent raised some other way than on their page. Returns what is wrong, or the concern's id.</summary>
    public async Task<(string? Problem, Guid? Id)> WriteDownAsync(Guid centreId, ConcernToWriteDown input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (!SetupAccess.CanHandleConcerns(currentUser.User, centreId)
            || await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken) is not { } centre)
        {
            return (Words.Of(NotAllowed), null);
        }
        var name = input.ContactId is { } contactId
            ? await db.ChildContacts.AsNoTracking().Where(l => l.ContactId == contactId && l.IsGuardian && l.Child.CentreId == centreId)
                .Select(l => l.Contact.FullName).FirstOrDefaultAsync(cancellationToken)
            : ParentConcernRules.Tidy(input.Name);
        if (name is null)
        {
            return (Words.Of("Say who raised it."), null);
        }
        if (name.Length > ParentConcernRules.MaxNameLength)
        {
            return (Words.Of("Keep the name to {0} characters.", ParentConcernRules.MaxNameLength), null);
        }
        if (input.ChildId is { } childId && !await db.Children.AnyAsync(c => c.Id == childId && c.CentreId == centreId, cancellationToken))
        {
            return (Words.Of("Choose a child of this centre."), null);
        }
        if (input.Way == ConcernWay.InAlaga || !Enum.IsDefined(input.Way))
        {
            return (Words.Of("Say how they raised it."), null);
        }
        var now = NowAt(centre.TimeZoneId);
        var today = DateOnly.FromDateTime(now);
        if (ParentConcernRules.CheckDay(input.Day, today.AddDays(-ParentConcernRules.MaxDaysAgo), today) is { } wrongDay)
        {
            return (wrongDay, null);
        }
        if (input.At is not { } at)
        {
            return (Words.Of("Choose about what time it was."), null);
        }
        var local = input.Day!.Value.ToDateTime(at);
        if (local > now)
        {
            return (Words.Of("The time can't be after now."), null);
        }
        if (ParentConcernRules.CheckText(input.Text, Words.Of("Write down what they said.")) is { } wrongText)
        {
            return (wrongText, null);
        }
        var answer = ParentConcernRules.Tidy(input.Answer);
        if (answer is not null && ParentConcernRules.CheckText(answer, "") is { } wrongAnswer)
        {
            return (wrongAnswer, null);
        }
        var concern = await NewAsync(db, centre, input.Day.Value, cancellationToken);
        concern.ChildId = input.ChildId;
        concern.ContactId = input.ContactId;
        concern.RaisedByName = name;
        concern.Way = input.Way;
        concern.RaisedAtUtc = InUtc(local, CentreTime.Zone(centre.TimeZoneId));
        concern.Text = ParentConcernRules.Tidy(input.Text)!;
        concern.OwnerOnly = input.OwnerOnly && IsOwner;
        concern.RecordedByName = MyName();
        concern.RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User);
        db.ParentConcerns.Add(concern);
        if (answer is not null)
        {
            db.ParentConcernEntries.Add(Entry(concern, ConcernEntryKind.Answer, answer, input.Day.Value, MyName(), input.Way));
        }
        await db.SaveChangesAsync(cancellationToken);
        return (null, concern.Id);
    }

    /// <summary>Keeps something the centre did about a concern, for the office alone.</summary>
    public Task<string?> AddStepAsync(Guid concernId, string? text, CancellationToken cancellationToken = default) =>
        AddAsync(concernId, ConcernEntryKind.Step, concern =>
            !concern.IsOpen ? Words.Of(IsDone) : ParentConcernRules.CheckText(text, Words.Of("Write down what was done.")),
            text, cancellationToken);

    /// <summary>
    /// Answers a parent on their page, which tells them by email and on their phone; or writes down what they
    /// were told some other way.
    /// </summary>
    /// <param name="day">The day they were told; for an answer on their page it is now.</param>
    /// <param name="linkBase">The app's address, for the link in the email.</param>
    /// <returns>What is wrong, or that the email didn't go out although the answer is there.</returns>
    public async Task<(string? Problem, string? Warning)> AnswerAsync(
        Guid concernId, string? text, ConcernWay way, DateOnly? day, string? linkBase, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(concernId, cancellationToken) is not { } concern)
        {
            return (Words.Of(NotFound), null);
        }
        var isHere = way == ConcernWay.InAlaga;
        var on = isHere ? concern.Today : day;
        var problem = !concern.IsOpen ? Words.Of(IsDone)
            : !Enum.IsDefined(way) || (isHere && !concern.ReachesThem) ? Words.Of("Say how you answered.")
            : ParentConcernRules.CheckDay(on, DateOnly.FromDateTime(concern.RaisedAt.DateTime), concern.Today)
                ?? ParentConcernRules.CheckText(text, isHere ? Words.Of("Write your answer.") : Words.Of("Write down what you told them."));
        if (problem is not null)
        {
            return (problem, null);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.ParentConcerns.AsNoTracking().SingleAsync(c => c.Id == concernId, cancellationToken);
        db.ParentConcernEntries.Add(Entry(row, ConcernEntryKind.Answer, ParentConcernRules.Tidy(text), on!.Value, MyName(), way));
        await db.SaveChangesAsync(cancellationToken);
        return (null, isHere ? await TellParentAsync(db, row, concern.CentreName, linkBase, cancellationToken) : null);
    }

    /// <summary>Closes a concern whose parent has an answer.</summary>
    /// <param name="note">How it ended, for the office alone; may be empty.</param>
    public Task<string?> CloseAsync(Guid concernId, string? note, CancellationToken cancellationToken = default) =>
        AddAsync(concernId, ConcernEntryKind.Closed, concern =>
            !concern.IsOpen ? Words.Of("This concern is closed already.")
            : !concern.IsAnswered ? Words.Of("Answer the parent first, or write down what they were told.")
            : ParentConcernRules.Tidy(note) is null ? null : ParentConcernRules.CheckText(note, ""),
            note, cancellationToken);

    public Task<string?> ReopenAsync(Guid concernId, CancellationToken cancellationToken = default) =>
        AddAsync(concernId, ConcernEntryKind.Reopened, concern =>
            concern.Standing == ConcernStanding.Closed ? null : Words.Of("This concern isn't closed."),
            null, cancellationToken);

    /// <summary>Marks one that the office wrote down as a mistake. What a parent raised on their page can't be.</summary>
    public Task<string?> TakeBackAsync(Guid concernId, CancellationToken cancellationToken = default) =>
        AddAsync(concernId, ConcernEntryKind.TakenBack, concern =>
            concern.Way == ConcernWay.InAlaga ? Words.Of("A parent raised this on their own page, so it can't be taken back. You can close it.")
            : concern.Standing == ConcernStanding.TakenBack ? Words.Of("This concern was taken back already.")
            : null,
            null, cancellationToken);

    /// <summary>The page of a parent; null when the signed-in person has no child here.</summary>
    public async Task<FamilyConcerns?> MineAsync(CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(cancellationToken);
        if (links.Count == 0)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = links.Select(l => l.Child.Centre).DistinctBy(c => c.Id).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var concerns = await MyConcernsAsync(db, links, cancellationToken);
        // A child who has moved to another of the organisation's centres: what was raised at the old one stays there.
        var raisedAt = concerns.Select(c => c.CentreId).Distinct().ToList();
        var centreOf = await db.Centres.AsNoTracking().Where(c => raisedAt.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        return new FamilyConcerns(
            centres.Select(c => (c.Name, c.Province, c.ConcernAnswerDays)).ToList(),
            [
                .. links.OrderBy(l => l.Child.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                    .Select(l => new ConcernSubject(l.Child.CentreId, l.Child.Centre.Name, l.ChildId, l.Child.DisplayName)),
                .. centres.Select(c => new ConcernSubject(c.Id, c.Name, null, null)),
            ],
            concerns.OrderByDescending(c => c.RaisedAtUtc).Select(c => ForParent(c, centreOf[c.CentreId])).ToList());
    }

    /// <summary>A parent raises a concern on their page, and whoever is to answer it gets an email.</summary>
    /// <param name="id">Made with the form, so that one sent twice counts once.</param>
    /// <param name="ownerOnly">Because it is about someone who runs the centre.</param>
    public async Task<string?> RaiseAsync(
        Guid id, Guid centreId, Guid? childId, bool ownerOnly, string? text, string? linkBase, CancellationToken cancellationToken = default)
    {
        var links = (await MyLinksAsync(cancellationToken)).Where(l => l.Child.CentreId == centreId).ToList();
        if (links.Count == 0 || (childId is { } about && links.All(l => l.ChildId != about)))
        {
            return Words.Of("Choose what it is about.");
        }
        if (ParentConcernRules.CheckText(text, Words.Of("Write what you want the centre to know.")) is { } problem)
        {
            return problem;
        }
        var link = links.Find(l => l.ChildId == childId) ?? links[0];
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.ParentConcerns.AnyAsync(c => c.Id == id, cancellationToken))
        {
            return null;
        }
        var centre = link.Child.Centre;
        var concern = await NewAsync(db, centre, DateOnly.FromDateTime(NowAt(centre.TimeZoneId)), cancellationToken);
        concern.Id = id;
        concern.ChildId = childId;
        concern.ContactId = link.ContactId;
        concern.RaisedByName = link.Contact.FullName;
        concern.Way = ConcernWay.InAlaga;
        concern.RaisedAtUtc = concern.RecordedAtUtc;
        concern.Text = ParentConcernRules.Tidy(text)!;
        concern.OwnerOnly = ownerOnly;
        db.ParentConcerns.Add(concern);
        if (await SavedOnceAsync(db, cancellationToken))
        {
            await TellOfficeAsync(db, concern, centre.Name, wroteBack: false, linkBase, cancellationToken);
        }
        return null;
    }

    /// <summary>A parent writes back about a concern they raised on their page. One that was closed is open again.</summary>
    /// <param name="id">Made with the form, so that one sent twice counts once.</param>
    public async Task<string?> WriteBackAsync(Guid concernId, Guid id, string? text, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var links = await MyLinksAsync(cancellationToken);
        if ((await MyConcernsAsync(db, links, cancellationToken)).Find(c => c.Id == concernId) is not { } concern)
        {
            return Words.Of(NotFound);
        }
        if (ParentConcernRules.CheckText(text, Words.Of("Write what you want the centre to know.")) is { } problem)
        {
            return problem;
        }
        if (concern.Entries.Exists(e => e.Id == id))
        {
            return null;
        }
        var centre = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == concern.CentreId, cancellationToken);
        var entry = Entry(concern, ConcernEntryKind.Reply, ParentConcernRules.Tidy(text), DateOnly.FromDateTime(NowAt(centre.TimeZoneId)), concern.RaisedByName);
        entry.Id = id;
        db.ParentConcernEntries.Add(entry);
        if (await SavedOnceAsync(db, cancellationToken))
        {
            await TellOfficeAsync(db, concern, centre.Name, wroteBack: true, linkBase, cancellationToken);
        }
        return null;
    }

    /// <summary>Whoever waits for an answer first, by the day it is due; then the others, the last answered first.</summary>
    private static List<ConcernView> InTurn(IEnumerable<ConcernView> concerns) => concerns
        .OrderByDescending(c => ParentConcernRules.AwaitsAnswer(c.Standing))
        .ThenBy(c => c.Standing == ConcernStanding.NoAnswer ? c.AnswerDueOn : c.Entries.LastOrDefault()?.On ?? c.AnswerDueOn)
        .ThenBy(c => c.RaisedAt)
        .ToList();

    private Task<List<ConcernView>> ViewsAsync(AlagaDbContext db, Expression<Func<ParentConcern, bool>> which, CancellationToken cancellationToken) =>
        ViewsAsync(db, which, time.GetUtcNow(), IsOwner, cancellationToken);

    /// <summary>The concerns asked for, without those that are only for the owner unless it is the owner who looks.</summary>
    private static async Task<List<ConcernView>> ViewsAsync(
        AlagaDbContext db, Expression<Func<ParentConcern, bool>> which, DateTimeOffset now, bool forOwner, CancellationToken cancellationToken)
    {
        var concerns = await db.ParentConcerns.AsNoTracking().Include(c => c.Child).Include(c => c.Entries)
            .Where(which)
            .Where(c => forOwner || !c.OwnerOnly)
            .ToListAsync(cancellationToken);
        var centreIds = concerns.Select(c => c.CentreId).Distinct().ToList();
        var centres = await db.Centres.AsNoTracking().Where(c => centreIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        // The same children as MyConcernsAsync finds for the parent, so that an answer here is one they can read.
        var contactIds = concerns.Where(c => c.Way == ConcernWay.InAlaga).Select(c => c.ContactId).OfType<Guid>().Distinct().ToList();
        var childrenOf = (await db.ChildContacts.AsNoTracking()
                .Where(l => contactIds.Contains(l.ContactId) && l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp && l.Contact.UserId != null)
                .Select(l => new { l.ContactId, l.ChildId }).ToListAsync(cancellationToken))
            .ToLookup(l => l.ContactId, l => l.ChildId);
        bool Reaches(ParentConcern c) => c.Way == ConcernWay.InAlaga && c.ContactId is { } contact
            && (c.ChildId is { } child ? childrenOf[contact].Contains(child) : childrenOf[contact].Any());
        return concerns.Select(c =>
        {
            var centre = centres[c.CentreId];
            var zone = CentreTime.Zone(centre.TimeZoneId);
            return new ConcernView(
                c.Id, c.CentreId, centre.Name, centre.Province, CentreTime.DayAt(now, centre.TimeZoneId), zone,
                c.RaisedByName, c.Child is null ? null : new ConcernChild(c.Child.Id, $"{c.Child.FirstName} {c.Child.LastName}"), c.Way,
                TimeZoneInfo.ConvertTime(c.RaisedAtUtc, zone), c.Text, c.OwnerOnly, c.AnswerDueOn, c.RecordedByName, TimeZoneInfo.ConvertTime(c.RecordedAtUtc, zone),
                Reaches(c), RecordsOf(c, zone));
        }).ToList();
    }

    private static List<ConcernEntryRecord> RecordsOf(ParentConcern concern, TimeZoneInfo zone) => concern.Entries
        .OrderBy(e => e.RecordedAtUtc)
        .Select(e => new ConcernEntryRecord(e.Kind, e.Text, e.Way, e.HappenedOn, TimeZoneInfo.ConvertTime(e.RecordedAtUtc, zone), e.ByName))
        .ToList();

    /// <summary>What a parent sees: what they were told, not what the centre wrote down about a call or did meanwhile.</summary>
    private FamilyConcern ForParent(ParentConcern concern, Centre centre)
    {
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var today = DateOnly.FromDateTime(NowAt(centre.TimeZoneId));
        var entries = RecordsOf(concern, zone);
        var standing = ParentConcernRules.Standing(entries.Select(e => e.Kind));
        return new FamilyConcern(
            concern.Id, centre.Name, concern.Child?.DisplayName, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(concern.RaisedAtUtc, zone).DateTime), concern.Text,
            concern.OwnerOnly, today, standing, ParentConcernWords.ForParent(standing, entries, concern.AnswerDueOn, today),
            entries.Where(e => e.Kind is ConcernEntryKind.Answer or ConcernEntryKind.Reply)
                .Select(e => new FamilyConcernLine(
                    e.Kind == ConcernEntryKind.Reply ? null : e.ByName,
                    e.Way is { } way and not ConcernWay.InAlaga ? ParentConcernWords.AnsweredElsewhere(way) : e.Text!, e.On))
                .ToList());
    }

    private async Task<List<ChildContact>> MyLinksAsync(CancellationToken cancellationToken) =>
        family is null ? [] : await family.MyLinksAsync(childId: null, cancellationToken);

    /// <summary>What the signed-in parent raised on their page, about the children they may see or a centre in general.</summary>
    private async Task<List<ParentConcern>> MyConcernsAsync(AlagaDbContext db, List<ChildContact> links, CancellationToken cancellationToken)
    {
        if (links.Count == 0 || AlagaClaims.UserIdOf(currentUser.User) is not { } me)
        {
            return [];
        }
        var children = links.Select(l => l.ChildId).ToList();
        return await db.ParentConcerns.AsNoTracking().Include(c => c.Child).Include(c => c.Entries)
            .Where(c => c.Way == ConcernWay.InAlaga
                && (c.ChildId == null || children.Contains(c.ChildId.Value))
                && db.Contacts.Any(x => x.Id == c.ContactId && x.UserId == me))
            .ToListAsync(cancellationToken);
    }

    /// <summary>A new concern at a centre, with the day its first answer is due.</summary>
    private async Task<ParentConcern> NewAsync(AlagaDbContext db, Centre centre, DateOnly raisedOn, CancellationToken cancellationToken)
    {
        var calendar = await CalendarService.OfAsync(db, centre.Id, raisedOn, raisedOn.AddDays(ParentConcernRules.DaysLookedAt), cancellationToken);
        return new ParentConcern
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            RaisedByName = "",
            Text = "",
            AnswerDueOn = ParentConcernRules.AnswerDue(raisedOn, centre.ConcernAnswerDays, calendar),
            RecordedAtUtc = time.GetUtcNow(),
        };
    }

    private ParentConcernEntry Entry(ParentConcern concern, ConcernEntryKind kind, string? text, DateOnly on, string byName, ConcernWay? way = null) => new()
    {
        Id = Guid.NewGuid(),
        OrganisationId = concern.OrganisationId,
        ConcernId = concern.Id,
        Kind = kind,
        Text = text,
        Way = way,
        HappenedOn = on,
        RecordedAtUtc = time.GetUtcNow(),
        ByName = byName,
        ByUserId = AlagaClaims.UserIdOf(currentUser.User),
    };

    /// <summary>Adds something the office did today, unless <paramref name="check"/> says what is wrong.</summary>
    private async Task<string?> AddAsync(
        Guid concernId, ConcernEntryKind kind, Func<ConcernView, string?> check, string? text, CancellationToken cancellationToken)
    {
        if (await FindAsync(concernId, cancellationToken) is not { } concern)
        {
            return Words.Of(NotFound);
        }
        if (check(concern) is { } problem)
        {
            return problem;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.ParentConcerns.AsNoTracking().SingleAsync(c => c.Id == concernId, cancellationToken);
        db.ParentConcernEntries.Add(Entry(row, kind, ParentConcernRules.Tidy(text), concern.Today, MyName()));
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>Saves what a parent sent; false when the same form, sent twice at once, is saved already.</summary>
    private static async Task<bool> SavedOnceAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (SqlErrors.NumberOf(e) is 2627)
        {
            return false;
        }
    }

    /// <summary>
    /// Emails whoever is to answer: the centre's directors and regional managers, or the owner when there are
    /// none or the parent keeps it to the owner. The email doesn't say who raised it or what they wrote.
    /// </summary>
    private async Task TellOfficeAsync(AlagaDbContext db, ParentConcern concern, string centreName, bool wroteBack, string? linkBase, CancellationToken cancellationToken)
    {
        var people = await db.RoleAssignments.AsNoTracking()
            .Where(r => r.OrganisationId == concern.OrganisationId && r.User.Email != null
                && (r.Role == Role.Owner
                    || ((r.Role == Role.RegionalManager || r.Role == Role.Director) && (r.CentreId == null || r.CentreId == concern.CentreId))))
            .Select(r => new { r.Role, r.User.Email, r.User.Language })
            .ToListAsync(cancellationToken);
        var managers = concern.OwnerOnly ? [] : people.Where(p => p.Role != Role.Owner).ToList();
        var link = linkBase is null ? null : linkBase.TrimEnd('/') + PathOf(concern.Id);
        foreach (var to in (managers.Count > 0 ? managers : people.Where(p => p.Role == Role.Owner)).DistinctBy(p => p.Email, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                await email.SendAsync(
                    Languages.In(to.Language, () => ParentConcernEmails.ToOffice(to.Email!, centreName, concern.AnswerDueOn, concern.OwnerOnly, wroteBack, link)), cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // It is on their first page as well.
                logger.LogWarning(e, "An email about parent concern {ConcernId} didn't go out", concern.Id);
            }
        }
    }

    /// <summary>Tells the parent that there is an answer on their page. Returns that the email didn't go out, if so.</summary>
    private async Task<string?> TellParentAsync(AlagaDbContext db, ParentConcern concern, string centreName, string? linkBase, CancellationToken cancellationToken)
    {
        toFamilies?.Enqueue(FamilyPush.For(concern.OrganisationId, Reports.FamilyNews.Concern, concern.ContactId!.Value, () =>
            new FamilyNote(centreName, ParentConcernEmails.Subject(), FamilyPath, $"concern-{concern.Id:N}")));
        var to = await db.Contacts.AsNoTracking().Where(c => c.Id == concern.ContactId)
            .Select(c => new { Email = c.User!.Email ?? c.Email, c.User!.Language })
            .SingleOrDefaultAsync(cancellationToken);
        if (to?.Email is not { Length: > 0 } address)
        {
            return null;
        }
        try
        {
            var link = linkBase is null ? null : linkBase.TrimEnd('/') + FamilyPath;
            await email.SendAsync(Languages.In(to.Language, () => ParentConcernEmails.ToParent(address, centreName, link)), cancellationToken);
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The email about an answer to parent concern {ConcernId} didn't go out", concern.Id);
            return Words.Of("Your answer is on their page, but the email about it to {0} didn't go out.", address);
        }
    }

    private string MyName()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User)?.Trim() is { Length: > 0 } shown ? shown : "Someone";
        return name[..Math.Min(name.Length, ParentConcernRules.MaxNameLength)];
    }

    private DateTime NowAt(string timeZoneId) => TimeZoneInfo.ConvertTime(time.GetUtcNow(), CentreTime.Zone(timeZoneId)).DateTime;

    /// <summary>A time as typed. One that the clocks skipped in spring is an hour later.</summary>
    private static DateTimeOffset InUtc(DateTime local, TimeZoneInfo zone) =>
        new(TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(local) ? local.AddHours(1) : local, zone), TimeSpan.Zero);
}
