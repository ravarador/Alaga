using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Outings;

/// <summary>A centre whose outings the signed-in person plans, with its rooms and the local time there now.</summary>
/// <param name="LastContact">How parents reached staff on the outing planned last, to start the next one with.</param>
public sealed record OutingCentre(Guid Id, string Name, string Province, DateTime NowLocal, IReadOnlyList<OutingRoomChoice> Rooms, string? LastContact);

/// <param name="Children">How many children are in the room now.</param>
public sealed record OutingRoomChoice(Guid Id, string Name, int Children);

/// <summary>One child on an outing's list.</summary>
/// <param name="Answer">What the family said last, or null.</param>
/// <param name="EndsSoon">The last day of a consent whose year is nearly over.</param>
/// <param name="HasEmail">Whether a parent gets the emails; if not, the centre asks on paper.</param>
/// <param name="Answers">Everything the family said, the last first.</param>
public sealed record OutingChildRow(
    Guid ChildId, string Name, string? RoomName, OutingAnswer? Answer, OutingStanding Standing, DateOnly? EndsSoon, bool HasEmail, IReadOnlyList<OutingAnswer> Answers)
{
    /// <summary>Whether the centre waits for this family.</summary>
    public bool IsAwaited => Standing is OutingStanding.NoAnswer or OutingStanding.Ended || EndsSoon is not null;
}

/// <summary>An outing as the office sees it.</summary>
/// <param name="Today">The day at the centre, and <paramref name="IsOpen"/> whether it is still to come, under way or regular, and not ended.</param>
/// <param name="TakesAnswers">Whether a parent can still answer in the app.</param>
/// <param name="Children">
/// The children in its rooms now. Of one that is over or ended, those whose family answered: which other
/// children were in its rooms then isn't kept.
/// </param>
public sealed record OutingView(
    Guid Id, Guid CentreId, string CentreName, string Province, OutingPlan Plan, IReadOnlyList<OutingRoomChoice> Rooms, DateOnly Today, TimeZoneInfo TimeZone,
    bool IsOpen, bool TakesAnswers, IReadOnlyList<OutingChildRow> Children, string PlannedBy, DateTimeOffset PlannedAt,
    DateTimeOffset? RemindedAt, DateTimeOffset? EndedAt, string? EndedBy, Guid? ReplacedById)
{
    public int Count(OutingStanding standing) => Children.Count(c => c.Standing == standing);

    public int Awaited => Children.Count(c => c.IsAwaited);

    /// <summary>"8 may go, 2 stay at the centre, 3 still to answer".</summary>
    public string CountsText => string.Join(", ", new[]
    {
        // French has "0 peut" and "1 peut", but "2 peuvent".
        Count(OutingStanding.MayGo) is var go && go > 1 ? Words.Of("[count] {0} may go", go) : Words.Of("[at most one] {0} may go", go),
        Count(OutingStanding.Stays) is > 0 and var stay ? stay == 1 ? Words.Of("1 stays at the centre") : Words.Of("{0} stay at the centre", stay) : null,
        IsOpen && Count(OutingStanding.NoAnswer) + Count(OutingStanding.Ended) is > 0 and var waiting ? Words.Of("{0} still to answer", waiting) : null,
        Children.Count(c => c.EndsSoon is not null) is > 0 and var soon ? soon == 1 ? Words.Of("1 consent ends soon") : Words.Of("{0} consents end soon", soon) : null,
    }.OfType<string>());
}

/// <summary>A centre's outings: those to come, soonest first; the regular ones; and the last ones that are over or ended.</summary>
public sealed record OutingList(IReadOnlyList<OutingView> Coming, IReadOnlyList<OutingView> Regular, IReadOnlyList<OutingView> Past);

/// <summary>What telling families gave: about how many children, how many emails went, and any that didn't.</summary>
public sealed record OutingSent(int Children, int Emails, IReadOnlyList<string> Problems);

/// <summary>What became of planning or changing an outing.</summary>
/// <param name="Id">The outing it is now.</param>
/// <param name="Asked">What asking the families gave, or null when nobody had to be asked.</param>
public sealed record OutingSaved(string? Problem, Guid? Id = null, OutingSent? Asked = null);

/// <summary>An outing as a child's parent sees it.</summary>
public sealed record FamilyOuting(Guid Id, OutingPlan Plan, OutingAnswer? Answer, OutingStanding Standing, DateOnly? EndsSoon, bool TakesAnswers)
{
    /// <summary>Whether the centre waits for this family's answer.</summary>
    public bool IsAwaited => TakesAnswers && (Standing is OutingStanding.NoAnswer or OutingStanding.Ended || EndsSoon is not null);
}

/// <summary>The outings of one of a parent's children: those waiting for an answer first.</summary>
public sealed record FamilyOutings(Guid ChildId, string ChildName, string CentreName, DateOnly Today, IReadOnlyList<FamilyOuting> Outings);

/// <summary>
/// Outings, and the parents' consent to them (gaps in the plan, task 5). The people who run a centre plan
/// one for some of its rooms; every family of those rooms is asked by email and on their phone, and signs
/// on their own page, or on paper that the centre types in. Every tablet of the centre knows who may go.
/// </summary>
/// <remarks>
/// A parent consents to what they read, so what an outing says never changes. A director who changes it
/// ends it and puts another in its place, and every family is asked again. When only the rooms change, the
/// answers stay. The rules and their sources are in <see cref="OutingRules"/>.
/// </remarks>
public sealed class OutingService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, IEmailSender email,
    FamilyService? family = null, ClassroomChanges? changes = null, FamilyPushQueue? toFamilies = null)
{
    public const string Path = "/app/outings";

    public const string NotFound = "That outing wasn't found.";

    public const string NotAllowed = "You can't plan outings at this centre.";

    public const string HasEnded = "This outing has ended, so it can't be changed any more.";

    public const string HasLeft = "It's too late: the children have left already.";

    public const string ChangedMeanwhile = "Someone else changed this outing a moment ago. Load the page again to see it.";

    /// <summary>How many of the outings that are over the list shows.</summary>
    public const int PastShown = 50;

    public static string PathOf(Guid outingId) => $"{Path}/{outingId}";

    public static string FamilyPathOf(Guid childId) => $"{AppAreas.FamilyPath}/{childId}/outings";

    public async Task<IReadOnlyList<OutingCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken))
            .Where(c => ChildrenAccess.CanManage(currentUser.User, c.Id))
            .ToList();
        var ids = centres.Select(c => c.Id).ToList();
        var rooms = await RoomsAsync(db, ids, cancellationToken);
        var contacts = (await db.Outings.AsNoTracking()
                .Where(o => ids.Contains(o.CentreId))
                .Select(o => new { o.CentreId, o.CreatedAtUtc, o.Contact })
                .ToListAsync(cancellationToken))
            .ToLookup(o => o.CentreId);
        return centres
            .Select(c => new OutingCentre(c.Id, c.Name, c.Province, NowAt(c.TimeZoneId), rooms[c.Id].ToList(), contacts[c.Id].MaxBy(o => o.CreatedAtUtc)?.Contact))
            .ToList();
    }

    /// <summary>A centre's outings; null when they aren't the signed-in person's to see.</summary>
    public async Task<OutingList?> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var today = DateOnly.FromDateTime(NowAt(centre.TimeZoneId));
        var open = db.Outings.AsNoTracking().Where(o => o.CentreId == centreId && o.EndedAtUtc == null && (o.Day == null || o.Day >= today));
        var past = db.Outings.AsNoTracking().Where(o => o.CentreId == centreId && (o.EndedAtUtc != null || o.Day < today)).OrderByDescending(o => o.CreatedAtUtc);
        var coming = await ViewsAsync(db, centre, await open.Include(o => o.Rooms).ToListAsync(cancellationToken), cancellationToken);
        var over = await ViewsAsync(db, centre, await past.Take(PastShown).Include(o => o.Rooms).ToListAsync(cancellationToken), cancellationToken);
        return new OutingList(
            coming.Where(o => o.Plan.Day is not null).OrderBy(o => o.Plan.Day).ThenBy(o => o.Plan.LeavesAt).ToList(),
            coming.Where(o => o.Plan.Day is null).OrderBy(o => o.Plan.Place, StringComparer.CurrentCultureIgnoreCase).ToList(),
            over.OrderByDescending(o => o.Plan.Day ?? DateOnly.FromDateTime(o.EndedAt!.Value.DateTime)).ThenByDescending(o => o.PlannedAt).ToList());
    }

    /// <summary>One outing with every child's answer; null when it isn't the signed-in person's to see.</summary>
    public async Task<OutingView?> FindAsync(Guid outingId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var outing = await db.Outings.AsNoTracking().Include(o => o.Rooms).SingleOrDefaultAsync(o => o.Id == outingId, cancellationToken);
        return outing is not null && await CentreAsync(db, outing.CentreId, cancellationToken) is { } centre
            ? (await ViewsAsync(db, centre, [outing], cancellationToken))[0]
            : null;
    }

    /// <summary>Plans an outing and asks the families of its rooms.</summary>
    /// <param name="linkBase">The app's address, for the link in the emails.</param>
    public async Task<OutingSaved> PlanAsync(
        Guid centreId, OutingPlan input, IReadOnlyCollection<Guid> roomIds, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return new(Words.Of(NotAllowed));
        }
        var plan = OutingRules.Tidy(input);
        if (OutingRules.Check(plan, NowAt(centre.TimeZoneId)) is { } problem)
        {
            return new(problem);
        }
        if (await CheckRoomsAsync(db, centreId, roomIds, cancellationToken) is { } rooms)
        {
            return new(rooms);
        }
        var outing = Create(centre, plan, roomIds, replaces: null);
        db.Outings.Add(outing);
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(centreId);
        return new(null, outing.Id, await TellAsync(db, centre, outing, roomIds, OutingNews.Ask, linkBase, cancellationToken));
    }

    /// <summary>
    /// Changes an outing that hasn't left yet. When something a parent signed changes, it ends, another
    /// takes its place, and every family is asked again. When only the rooms change, the answers stay and
    /// only the families of new rooms are asked.
    /// </summary>
    public async Task<OutingSaved> ChangeAsync(
        Guid outingId, OutingPlan input, IReadOnlyCollection<Guid> roomIds, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (outing, centre, refused) = await OpenAsync(db, outingId, cancellationToken);
        if (outing is null || centre is null)
        {
            return new(refused);
        }
        var now = NowAt(centre.TimeZoneId);
        if (!OutingRules.TakesAnswers(outing.ToPlan(), now))
        {
            return new(Words.Of(HasLeft));
        }
        var plan = OutingRules.Tidy(input);
        if (OutingRules.Check(plan, now) is { } problem)
        {
            return new(problem);
        }
        if (await CheckRoomsAsync(db, centre.Id, roomIds, cancellationToken) is { } rooms)
        {
            return new(rooms);
        }
        var before = outing.Rooms.Select(r => r.RoomId).ToHashSet();
        var left = before.Except(roomIds).ToList();
        var added = roomIds.Except(before).ToList();
        var isSame = plan == outing.ToPlan();
        if (isSame && left.Count == 0 && added.Count == 0)
        {
            return new(null, outingId);
        }
        var current = outing;
        if (isSame)
        {
            foreach (var room in outing.Rooms.Where(r => left.Contains(r.RoomId)).ToList())
            {
                db.OutingRooms.Remove(room);
            }
            db.OutingRooms.AddRange(added.Select(roomId => RoomOf(outing, roomId)));
        }
        else
        {
            End(outing);
            current = Create(centre, plan, roomIds, outing.Id);
            db.Outings.Add(current);
        }
        if (!await SavedAsync(db, cancellationToken))
        {
            return new(Words.Of(ChangedMeanwhile));
        }
        changes?.Publish(centre.Id);
        var asked = isSame
            ? added.Count == 0 ? null : await TellAsync(db, centre, current, added, OutingNews.Ask, linkBase, cancellationToken)
            : await TellAsync(db, centre, current, roomIds, OutingNews.Changed, linkBase, cancellationToken, outing.ToPlan());
        // Children who no longer go on a day their family may be counting on.
        if (left.Count > 0 && outing.Kind == OutingKind.OneDay)
        {
            var told = await TellAsync(db, centre, outing, left, OutingNews.CalledOff, linkBase, cancellationToken);
            asked = asked is null ? told : new OutingSent(asked.Children + told.Children, asked.Emails + told.Emails, [.. asked.Problems, .. told.Problems]);
        }
        return new(null, current.Id, asked);
    }

    /// <summary>
    /// Calls off an outing that hasn't left yet, and tells its families; or ends a regular one, which tells
    /// nobody.
    /// </summary>
    public async Task<OutingSaved> EndAsync(Guid outingId, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (outing, centre, refused) = await OpenAsync(db, outingId, cancellationToken);
        if (outing is null || centre is null)
        {
            return new(refused);
        }
        if (!OutingRules.TakesAnswers(outing.ToPlan(), NowAt(centre.TimeZoneId)))
        {
            return new(Words.Of(HasLeft));
        }
        End(outing);
        if (!await SavedAsync(db, cancellationToken))
        {
            return new(Words.Of(ChangedMeanwhile));
        }
        changes?.Publish(centre.Id);
        return new(null, outing.Id, outing.Kind == OutingKind.Regular
            ? null
            : await TellAsync(db, centre, outing, outing.Rooms.Select(r => r.RoomId).ToList(), OutingNews.CalledOff, linkBase, cancellationToken));
    }

    /// <summary>
    /// Reminds the families the centre waits for: who hasn't answered, and whose year is over or ends soon.
    /// Once a day at most.
    /// </summary>
    public async Task<OutingSaved> RemindAsync(Guid outingId, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (outing, centre, refused) = await OpenAsync(db, outingId, cancellationToken);
        if (outing is null || centre is null)
        {
            return new(refused);
        }
        var now = NowAt(centre.TimeZoneId);
        if (!OutingRules.TakesAnswers(outing.ToPlan(), now))
        {
            return new(Words.Of(HasLeft));
        }
        if (outing.RemindedAtUtc is { } reminded && CentreTime.DayAt(reminded, centre.TimeZoneId) == DateOnly.FromDateTime(now))
        {
            return new(Words.Of("These families were already reminded today."));
        }
        var awaited = (await ViewsAsync(db, centre, [outing], cancellationToken))[0].Children.Where(c => c.IsAwaited).ToDictionary(c => c.ChildId);
        if (awaited.Count == 0)
        {
            return new(Words.Of("Every family has answered."));
        }
        outing.RemindedAtUtc = time.GetUtcNow();
        if (!await SavedAsync(db, cancellationToken))
        {
            return new(Words.Of(ChangedMeanwhile));
        }
        return new(null, outing.Id, await TellAsync(
            db, centre, outing, outing.Rooms.Select(r => r.RoomId).ToList(), OutingNews.Reminder, linkBase, cancellationToken, awaited: awaited));
    }

    /// <summary>Types in what a parent signed on paper. Null when it is stored; otherwise why not.</summary>
    public async Task<string?> RecordPaperAsync(
        Guid outingId, Guid childId, bool? mayGo, string? signedBy, DateOnly? signedOn, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (outing, centre, refused) = await OpenAsync(db, outingId, cancellationToken);
        if (outing is null || centre is null)
        {
            return refused;
        }
        var child = await ChildrenOf(db, outing).SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null)
        {
            return Words.Of("Choose the child.");
        }
        if (mayGo is not { } goes)
        {
            return Words.Of("Choose what the form says.");
        }
        if (string.IsNullOrWhiteSpace(signedBy))
        {
            return Words.Of("Type the name of the parent who signed it.");
        }
        if (NameTooLong(signedBy) is { } problem)
        {
            return problem;
        }
        var today = DateOnly.FromDateTime(NowAt(centre.TimeZoneId));
        if (signedOn is not { } day)
        {
            return Words.Of("Choose the day it was signed.");
        }
        if (day > today)
        {
            return Words.Of("The day it was signed can't be in the future.");
        }
        if (OutingRules.LastDay(day) < today)
        {
            return Words.Of("That form is more than a year old, so it no longer counts.");
        }
        // A form that comes in late never takes the place of what the family said after it, or in the app that day.
        var latest = OutingRules.Latest((await AnswersAsync(db, [outing.Id], cancellationToken, childId))[(outing.Id, childId)]);
        if (latest?.SignedOn > day || (latest?.SignedOn == day && latest.RecordedBy is null))
        {
            return Words.Of("{0} already answered on {1}, and that stands. A new form has to be signed after that day.",
                latest.SignedBy, Dates.Format(latest.SignedOn, "MMMM d, yyyy"));
        }
        if (latest?.SignedOn == day && latest.MayGo == goes && latest.SignedBy == signedBy.Trim())
        {
            // The same form a second time.
            return null;
        }
        db.OutingConsents.Add(new OutingConsent
        {
            Id = Guid.NewGuid(),
            OrganisationId = outing.OrganisationId,
            OutingId = outing.Id,
            ChildId = childId,
            MayGo = goes,
            SignedByName = signedBy.Trim(),
            SignedOn = day,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = MyName(),
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
        });
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(centre.Id);
        return null;
    }

    /// <summary>The outings of one of the signed-in parent's children; null when the child isn't theirs to see.</summary>
    public async Task<FamilyOutings?> ForFamilyAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return new FamilyOutings(
            childId, AttendanceNoticeService.GoesBy(link.Child), link.Child.Centre.Name, DateOnly.FromDateTime(NowAt(link.Child.Centre.TimeZoneId)),
            await OfChildAsync(db, link.Child, cancellationToken));
    }

    /// <summary>For each of the signed-in parent's children the centre waits for an answer about, how many outings that is.</summary>
    public async Task<IReadOnlyDictionary<Guid, int>> AwaitedAsync(CancellationToken cancellationToken = default)
    {
        var awaited = new Dictionary<Guid, int>();
        if (family is null)
        {
            return awaited;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        foreach (var link in await family.MyLinksAsync(childId: null, cancellationToken))
        {
            if ((await OfChildAsync(db, link.Child, cancellationToken)).Count(o => o.IsAwaited) is > 0 and var count)
            {
                awaited[link.ChildId] = count;
            }
        }
        return awaited;
    }

    /// <summary>A parent says whether their child may go, and signs. Null when it is stored; otherwise why not.</summary>
    public async Task<string?> AnswerAsync(Guid childId, Guid outingId, bool? mayGo, string? typedName, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link || AlagaClaims.UserIdOf(currentUser.User) is not { } me)
        {
            return Words.Of("There's no child here that you can see.");
        }
        var child = link.Child;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var outing = await db.Outings.AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == outingId && o.CentreId == child.CentreId && o.Rooms.Any(r => r.RoomId == child.RoomId), cancellationToken);
        if (outing is null || outing.EndedAtUtc is not null)
        {
            return Words.Of("The centre changed or called off this outing. Here is what is planned now.");
        }
        var now = NowAt(child.Centre.TimeZoneId);
        if (!OutingRules.TakesAnswers(outing.ToPlan(), now))
        {
            return Words.Of("The children have left already, so this can't be answered here any more. Please call the centre.");
        }
        if (mayGo is not { } goes)
        {
            return Words.Of("Choose whether {0} may go.", AttendanceNoticeService.GoesBy(child));
        }
        if (string.IsNullOrWhiteSpace(typedName))
        {
            return Words.Of("Type your full name to sign.");
        }
        if (NameTooLong(typedName) is { } problem)
        {
            return problem;
        }
        var today = DateOnly.FromDateTime(now);
        if (OutingRules.Latest((await AnswersAsync(db, [outing.Id], cancellationToken, childId))[(outing.Id, childId)]) is { RecordedBy: null } latest
            && latest.SignedOn == today && latest.MayGo == goes && latest.SignedBy == typedName.Trim())
        {
            // Sent twice, it is kept once.
            return null;
        }
        db.OutingConsents.Add(new OutingConsent
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            OutingId = outing.Id,
            ChildId = childId,
            MayGo = goes,
            SignedByName = typedName.Trim(),
            SignedByRelationship = string.IsNullOrWhiteSpace(link.Relationship) ? null : Shorten(link.Relationship.Trim(), OutingConsent.MaxRelationshipLength),
            SignedOn = today,
            SignedByUserId = me,
            RecordedAtUtc = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(child.CentreId);
        return null;
    }

    /// <summary>The outings a centre's tablets know about: today's, those of the days after, and the regular ones.</summary>
    internal static async Task<IReadOnlyList<ClassroomOuting>> ForTabletAsync(AlagaDbContext db, Guid centreId, DateOnly today, CancellationToken cancellationToken)
    {
        var until = today.AddDays(ClassroomOuting.DaysAhead);
        var outings = await db.Outings.AsNoTracking().Include(o => o.Rooms)
            .Where(o => o.CentreId == centreId && o.EndedAtUtc == null && (o.Day == null || (o.Day >= today && o.Day <= until)))
            .ToListAsync(cancellationToken);
        if (outings.Count == 0)
        {
            return [];
        }
        var answers = await AnswersAsync(db, outings.Select(o => o.Id).ToList(), cancellationToken);
        return outings
            .OrderBy(o => o.Day ?? DateOnly.MaxValue).ThenBy(o => o.LeavesAt).ThenBy(o => o.Place, StringComparer.CurrentCultureIgnoreCase)
            .Select(o => new ClassroomOuting(
                o.Id, o.ToPlan(), o.Rooms.Select(r => r.RoomId).ToList(),
                answers.Where(a => a.Key.Outing == o.Id).ToDictionary(a => a.Key.Child, a => OutingRules.Latest(a)!)))
            .ToList();
    }

    /// <summary>What a child's parent sees: their room's outings that are still to come or regular, those waiting for an answer first.</summary>
    private async Task<IReadOnlyList<FamilyOuting>> OfChildAsync(AlagaDbContext db, Child child, CancellationToken cancellationToken)
    {
        var now = NowAt(child.Centre.TimeZoneId);
        var today = DateOnly.FromDateTime(now);
        var outings = (await db.Outings.AsNoTracking()
                .Where(o => o.CentreId == child.CentreId && o.EndedAtUtc == null && (o.Day == null || o.Day >= today) && o.Rooms.Any(r => r.RoomId == child.RoomId))
                .ToListAsync(cancellationToken))
            .Where(o => OutingRules.IsThere(o.ToPlan(), child.StartDate))
            .ToList();
        var answers = await AnswersAsync(db, outings.Select(o => o.Id).ToList(), cancellationToken, child.Id);
        return outings
            .Select(o =>
            {
                var answer = OutingRules.Latest(answers[(o.Id, child.Id)]);
                return new FamilyOuting(
                    o.Id, o.ToPlan(), answer, OutingRules.StandingOn(o.Kind, answer, today), OutingRules.EndsSoon(o.Kind, answer, today),
                    OutingRules.TakesAnswers(o.ToPlan(), now));
            })
            .OrderByDescending(o => o.IsAwaited).ThenBy(o => o.Plan.Day ?? DateOnly.MaxValue).ThenBy(o => o.Plan.LeavesAt)
            .ThenBy(o => o.Plan.Place, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private async Task<IReadOnlyList<OutingView>> ViewsAsync(AlagaDbContext db, Centre centre, IReadOnlyList<Outing> outings, CancellationToken cancellationToken)
    {
        if (outings.Count == 0)
        {
            return [];
        }
        var now = NowAt(centre.TimeZoneId);
        var today = DateOnly.FromDateTime(now);
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var ids = outings.Select(o => o.Id).ToList();
        var rooms = (await RoomsAsync(db, [centre.Id], cancellationToken))[centre.Id].ToList();
        var answers = await AnswersAsync(db, ids, cancellationToken);
        var answered = answers.Select(a => a.Key.Child).Distinct().ToList();
        var children = (await db.Children.AsNoTracking()
                .Where(c => c.CentreId == centre.Id || answered.Contains(c.Id))
                .ToListAsync(cancellationToken))
            .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var emails = await ReportSending.FamilyEmailsAsync(db, children.Select(c => c.Id).ToList(), FamilyNews.Outing, cancellationToken);
        var replacedBy = await db.Outings.AsNoTracking()
            .Where(o => o.ReplacesId != null && ids.Contains(o.ReplacesId.Value))
            .ToDictionaryAsync(o => o.ReplacesId!.Value, o => o.Id, cancellationToken);
        return outings.Select(outing =>
        {
            var plan = outing.ToPlan();
            var isOpen = outing.EndedAtUtc is null && !plan.IsOver(today);
            var goes = outing.Rooms.Select(r => r.RoomId).ToHashSet();
            // One that ended is shown as it stood then.
            var day = isOpen || outing.EndedAtUtc is not { } ended ? today : CentreTime.DayAt(ended, centre.TimeZoneId);
            var rows = children
                .Select(c => (Child: c, Answers: answers[(outing.Id, c.Id)].OrderByDescending(a => a.SignedOn).ThenByDescending(a => a.RecordedAtUtc).ToList()))
                .Where(c => isOpen
                    ? c.Child.CentreId == centre.Id && c.Child.RoomId is { } room && goes.Contains(room) && OutingRules.IsThere(plan, c.Child.StartDate)
                    : c.Answers.Count > 0)
                .Select(c => new OutingChildRow(
                    c.Child.Id, c.Child.DisplayName, rooms.FirstOrDefault(r => r.Id == c.Child.RoomId)?.Name, c.Answers.FirstOrDefault(),
                    OutingRules.StandingOn(plan.Kind, c.Answers.FirstOrDefault(), day),
                    isOpen ? OutingRules.EndsSoon(plan.Kind, c.Answers.FirstOrDefault(), today) : null, emails[c.Child.Id].Any(), c.Answers))
                .ToList();
            return new OutingView(
                outing.Id, centre.Id, centre.Name, centre.Province, plan, rooms.Where(r => goes.Contains(r.Id)).ToList(), today, zone,
                isOpen, isOpen && OutingRules.TakesAnswers(plan, now), rows, outing.CreatedByName, TimeZoneInfo.ConvertTime(outing.CreatedAtUtc, zone),
                outing.RemindedAtUtc is { } reminded ? TimeZoneInfo.ConvertTime(reminded, zone) : null,
                outing.EndedAtUtc is { } at ? TimeZoneInfo.ConvertTime(at, zone) : null, outing.EndedByName,
                replacedBy.TryGetValue(outing.Id, out var next) ? next : null);
        }).ToList();
    }

    /// <summary>Writes to the families of the children in some rooms, and to their phones.</summary>
    /// <param name="before">For one that changed, what they were asked about before.</param>
    /// <param name="awaited">For a reminder, the children the centre waits for.</param>
    private async Task<OutingSent> TellAsync(
        AlagaDbContext db, Centre centre, Outing outing, IReadOnlyCollection<Guid> roomIds, OutingNews news, string? linkBase,
        CancellationToken cancellationToken, OutingPlan? before = null, IReadOnlyDictionary<Guid, OutingChildRow>? awaited = null)
    {
        var plan = outing.ToPlan();
        var children = (await db.Children.AsNoTracking()
                .Where(c => c.CentreId == centre.Id && c.RoomId != null && roomIds.Contains(c.RoomId.Value))
                .ToListAsync(cancellationToken))
            .Where(c => OutingRules.IsThere(plan, c.StartDate) && (awaited is null || awaited.ContainsKey(c.Id)))
            .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return await OutingEmails.SendAsync(db, email, toFamilies, centre, plan, outing.Id, children, news, linkBase, before, awaited, cancellationToken);
    }

    /// <summary>An outing the signed-in person may change, with its centre; or why they can't.</summary>
    private async Task<(Outing? Outing, Centre? Centre, string? Refused)> OpenAsync(AlagaDbContext db, Guid outingId, CancellationToken cancellationToken)
    {
        var outing = await db.Outings.Include(o => o.Rooms).SingleOrDefaultAsync(o => o.Id == outingId, cancellationToken);
        if (outing is null || await CentreAsync(db, outing.CentreId, cancellationToken) is not { } centre)
        {
            return (null, null, Words.Of(NotFound));
        }
        return outing.EndedAtUtc is null ? (outing, centre, null) : (null, null, Words.Of(HasEnded));
    }

    private async Task<Centre?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        ChildrenAccess.CanManage(currentUser.User, centreId)
            ? await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            : null;

    private static IQueryable<Child> ChildrenOf(AlagaDbContext db, Outing outing)
    {
        var rooms = outing.Rooms.Select(r => r.RoomId).ToList();
        return db.Children.AsNoTracking().Where(c => c.CentreId == outing.CentreId && c.RoomId != null && rooms.Contains(c.RoomId.Value));
    }

    private static async Task<ILookup<Guid, OutingRoomChoice>> RoomsAsync(AlagaDbContext db, IReadOnlyCollection<Guid> centreIds, CancellationToken cancellationToken) =>
        (await db.Rooms.AsNoTracking()
            .Where(r => centreIds.Contains(r.CentreId))
            .Select(r => new { r.CentreId, Room = new OutingRoomChoice(r.Id, r.Name, db.Children.Count(c => c.RoomId == r.Id)) })
            .ToListAsync(cancellationToken))
        .OrderBy(r => r.Room.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToLookup(r => r.CentreId, r => r.Room);

    private static async Task<ILookup<(Guid Outing, Guid Child), OutingAnswer>> AnswersAsync(
        AlagaDbContext db, IReadOnlyCollection<Guid> outingIds, CancellationToken cancellationToken, Guid? childId = null) =>
        (await db.OutingConsents.AsNoTracking()
            .Where(a => outingIds.Contains(a.OutingId) && (childId == null || a.ChildId == childId))
            .ToListAsync(cancellationToken))
        .ToLookup(a => (a.OutingId, a.ChildId), a => a.ToAnswer());

    private static async Task<string?> CheckRoomsAsync(AlagaDbContext db, Guid centreId, IReadOnlyCollection<Guid> roomIds, CancellationToken cancellationToken) =>
        roomIds.Count == 0 ? Words.Of("Choose which rooms go.")
        : await db.Rooms.CountAsync(r => r.CentreId == centreId && roomIds.Contains(r.Id), cancellationToken) != roomIds.Distinct().Count()
            ? Words.Of("That room isn't at this centre.")
            : null;

    private Outing Create(Centre centre, OutingPlan plan, IReadOnlyCollection<Guid> roomIds, Guid? replaces)
    {
        var outing = new Outing
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            Kind = plan.Kind,
            Place = plan.Place,
            Activity = plan.Activity,
            Day = plan.Day,
            LeavesAt = plan.LeavesAt,
            BackAt = plan.BackAt,
            HowOften = plan.HowOften,
            Transportation = plan.Transportation,
            Supervision = plan.Supervision,
            Contact = plan.Contact,
            Note = plan.Note,
            ReplacesId = replaces,
            CreatedAtUtc = time.GetUtcNow(),
            CreatedByName = MyName(),
            CreatedByUserId = AlagaClaims.UserIdOf(currentUser.User),
        };
        outing.Rooms.AddRange(roomIds.Distinct().Select(roomId => RoomOf(outing, roomId)));
        return outing;
    }

    private static OutingRoom RoomOf(Outing outing, Guid roomId) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = outing.OrganisationId, CentreId = outing.CentreId, OutingId = outing.Id, RoomId = roomId,
    };

    private void End(Outing outing)
    {
        outing.EndedAtUtc = time.GetUtcNow();
        outing.EndedByName = MyName();
    }

    /// <summary>Saves, or says that someone else ended or replaced the outing since it was read.</summary>
    private static async Task<bool> SavedAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        // 2601: SQL Server's duplicate-key error. The same room was added, or the outing replaced, a moment ago.
        catch (DbUpdateException e) when (SqlErrors.NumberOf(e) is 2601)
        {
            return false;
        }
    }

    private DateTime NowAt(string timeZoneId) => TimeZoneInfo.ConvertTime(time.GetUtcNow(), CentreTime.Zone(timeZoneId)).DateTime;

    private string MyName() =>
        AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } name && !string.IsNullOrWhiteSpace(name)
            ? Shorten(name.Trim(), OutingRules.MaxNameLength)
            : "A director";

    private static string? NameTooLong(string name) =>
        name.Trim().Length > OutingRules.MaxNameLength ? Words.Of("The name is longer than {0} characters.", OutingRules.MaxNameLength) : null;

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..length];
}
