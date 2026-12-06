using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Observations;

/// <summary>A child who can be in an observation with the one whose page it is: the children in the same room.</summary>
public sealed record ObservationChildChoice(Guid Id, string Name);

/// <summary>A recent photo of the child, to add to an observation.</summary>
public sealed record ObservationPhotoChoice(Guid Id, string? Url, DateTimeOffset TakenAt, string? Caption);

/// <summary>An observation as staff see it on a child's page.</summary>
public sealed record ObservationRow(
    Guid Id, DateOnly ObservedOn, string Text, LearningFoundation Foundations, IReadOnlyList<string> OtherChildren,
    string? PhotoUrl, bool SharedWithFamily, string RecordedByName, DateTimeOffset RecordedAtUtc);

/// <summary>What the child's page needs to log an observation and list them.</summary>
public sealed record ChildObservations(
    Guid ChildId, string ChildName, DateOnly Today, IReadOnlyList<ObservationChildChoice> Classmates,
    IReadOnlyList<ObservationPhotoChoice> Photos, IReadOnlyList<ObservationRow> Observations);

/// <summary>An observation to log.</summary>
public sealed record ObservationInput(
    IReadOnlyList<Guid> ChildIds, DateOnly? ObservedOn, string? Text, LearningFoundation Foundations, Guid? PhotoId, bool SharedWithFamily);

/// <summary>The rules for an observation (Milestone 3.1, task 1).</summary>
public static class ObservationRules
{
    /// <summary>How far back a photo can be chosen for an observation. Alaga's choice.</summary>
    public const int PhotoDays = 14;

    /// <summary>The four foundations, in the document's order.</summary>
    public static readonly IReadOnlyList<LearningFoundation> Foundations =
        [LearningFoundation.Belonging, LearningFoundation.WellBeing, LearningFoundation.Engagement, LearningFoundation.Expression];

    /// <summary>How a foundation is written.</summary>
    public static string Describe(LearningFoundation foundation) => foundation switch
    {
        LearningFoundation.Belonging => "Belonging",
        LearningFoundation.WellBeing => "Well-being",
        LearningFoundation.Engagement => "Engagement",
        LearningFoundation.Expression => "Expression",
        _ => throw new ArgumentOutOfRangeException(nameof(foundation), foundation, null),
    };

    /// <summary>The foundations an observation shows, in order: "Belonging, Expression".</summary>
    public static string List(LearningFoundation foundations) =>
        string.Join(", ", Foundations.Where(f => foundations.HasFlag(f)).Select(Describe));

    /// <summary>What is wrong with an observation to log, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(DateOnly? observedOn, string? text, LearningFoundation foundations, DateOnly today)
    {
        var problems = new List<string>();
        if (observedOn is null)
        {
            problems.Add("Choose the day you saw it.");
        }
        else if (observedOn > today)
        {
            problems.Add("The day can't be in the future.");
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            problems.Add("Write what you saw.");
        }
        else if (text.Trim().Length > Observation.MaxTextLength)
        {
            problems.Add($"What you saw can be at most {Observation.MaxTextLength} characters.");
        }
        if ((foundations & ~(LearningFoundation.Belonging | LearningFoundation.WellBeing | LearningFoundation.Engagement | LearningFoundation.Expression)) != 0
            || foundations == LearningFoundation.None)
        {
            problems.Add("Choose at least one foundation it shows.");
        }
        return problems;
    }
}

/// <summary>
/// Observations (Milestone 3.1, task 1). The centre's staff (educators, directors and above) log
/// what they saw one or more children do, tagged to the foundations of "How does learning happen?",
/// with an optional photo of those children; they choose whether the families see it.
/// </summary>
public sealed class ObservationService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, PhotoLinks photoLinks)
{
    public const string NotFound = "That child wasn't found.";

    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Ontario).DateTime);

    /// <summary>A child's observations and what is needed to log one, or null when the person can't see the child.</summary>
    public async Task<ChildObservations?> ForChildAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.AsNoTracking().SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return null;
        }
        var classmates = child.RoomId is { } roomId
            ? (await db.Children.AsNoTracking().Where(c => c.RoomId == roomId && c.Id != childId).ToListAsync(cancellationToken))
                .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .Select(c => new ObservationChildChoice(c.Id, c.DisplayName))
                .ToList()
            : [];
        var since = time.GetUtcNow().AddDays(-ObservationRules.PhotoDays);
        var photos = await db.PhotoTags.AsNoTracking()
            .Where(t => t.ChildId == childId && t.Photo.TakenAtUtc >= since)
            .OrderByDescending(t => t.Photo.TakenAtUtc)
            .Select(t => new { t.Photo.Id, t.Photo.TakenAtUtc, t.Photo.Caption })
            .ToListAsync(cancellationToken);
        var observations = await db.Observations.AsNoTracking()
            .Where(o => o.Children.Any(l => l.ChildId == childId))
            .Include(o => o.Children)
            .OrderByDescending(o => o.ObservedOn).ThenByDescending(o => o.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        var otherIds = observations.SelectMany(o => o.Children).Select(l => l.ChildId).Where(id => id != childId).Distinct().ToList();
        var names = await db.Children.AsNoTracking().Where(c => otherIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
        var user = currentUser.User;
        return new ChildObservations(
            child.Id, child.DisplayName, Today(), classmates,
            photos.Select(p => new ObservationPhotoChoice(p.Id, photoLinks.For(user, child.OrganisationId, p.Id), p.TakenAtUtc, p.Caption)).ToList(),
            observations.Select(o => new ObservationRow(
                o.Id, o.ObservedOn, o.Text, o.Foundations,
                o.Children.Where(l => l.ChildId != childId).Select(l => names.GetValueOrDefault(l.ChildId) ?? "Another child")
                    .Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
                photoLinks.For(user, o.OrganisationId, o.PhotoId), o.SharedWithFamily, o.RecordedByName, o.RecordedAtUtc)).ToList());
    }

    /// <summary>Logs an observation. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(ObservationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var childIds = input.ChildIds.Distinct().ToList();
        if (childIds.Count == 0)
        {
            return ["Choose the children you saw."];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var children = await db.Children.AsNoTracking().Where(c => childIds.Contains(c.Id)).ToListAsync(cancellationToken);
        var centreIds = children.Select(c => c.CentreId).Distinct().ToList();
        if (children.Count != childIds.Count || centreIds.Count != 1 || !ChildrenAccess.CanSee(currentUser.User, centreIds[0]))
        {
            return [NotFound];
        }
        var problems = ObservationRules.Check(input.ObservedOn, input.Text, input.Foundations, Today()).ToList();
        if (input.PhotoId is { } photoId
            && !await db.PhotoTags.AnyAsync(t => t.PhotoId == photoId && childIds.Contains(t.ChildId) && t.Photo.CentreId == centreIds[0], cancellationToken))
        {
            problems.Add("Choose a photo of the children in the observation.");
        }
        if (problems.Count > 0)
        {
            return problems;
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        var observation = new Observation
        {
            Id = Guid.NewGuid(),
            OrganisationId = children[0].OrganisationId,
            CentreId = centreIds[0],
            ObservedOn = input.ObservedOn!.Value,
            Text = input.Text!.Trim(),
            Foundations = input.Foundations,
            PhotoId = input.PhotoId,
            SharedWithFamily = input.SharedWithFamily,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
            RecordedByName = name[..Math.Min(name.Length, Observation.MaxNameLength)],
        };
        observation.Children.AddRange(childIds.Select(id => new ObservationChild
        {
            Id = Guid.NewGuid(), OrganisationId = observation.OrganisationId, ObservationId = observation.Id, ChildId = id,
        }));
        db.Observations.Add(observation);
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Shares an observation with the families of the children in it, or stops sharing it. False when not found.</summary>
    public async Task<bool> SetSharedAsync(Guid observationId, bool shared, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var observation = await db.Observations.SingleOrDefaultAsync(o => o.Id == observationId, cancellationToken);
        if (observation is null || !ChildrenAccess.CanSee(currentUser.User, observation.CentreId))
        {
            return false;
        }
        observation.SharedWithFamily = shared;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>The day as the page shows it: "Monday, March 8".</summary>
    public static string Day(DateOnly day) => day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);
}
