using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;
using Alaga.Web.Incidents;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Staff;

/// <summary>A centre whose staff the person manages.</summary>
public sealed record TrainingCentre(Guid Id, string Name);

/// <summary>A training as recorded, with the names of who and what it was about.</summary>
public sealed record TrainingRow(
    Guid Id, DateOnly HeldOn, string? How, IReadOnlyList<string> People, IReadOnlyList<string> Policies,
    DateTimeOffset RecordedAtUtc, string RecordedByName, DateTimeOffset? TakenBackAtUtc, string? TakenBackByName);

/// <summary>A centre's policies, where each of its staff stands on them, and the trainings recorded, the newest first.</summary>
public sealed record CentreTraining(
    Guid CentreId, string CentreName, string Province, string TimeZoneId, DateOnly Today,
    IReadOnlyList<PolicyNow> Policies, IReadOnlyList<PersonTraining> People, IReadOnlyList<TrainingRow> Trainings)
{
    /// <summary>How many of the staff who have to be trained on a policy are, and how many there are.</summary>
    public (int Trained, int Asked) TrainedOn(PolicyNow policy)
    {
        var asked = People.Where(p => p is { IsAsked: true, StartsOn: null }).ToList();
        return (asked.Count(p => p.States.Any(s => s.Policy.Key == policy.Key && !s.IsToDo)), asked.Count);
    }
}

/// <summary>Where a centre's staff stand in one sentence.</summary>
/// <param name="HasToDo">Whether somebody has training to do.</param>
/// <param name="IsRequired">Whether the province asks today that everyone is trained on every policy.</param>
public sealed record TrainingSummary(Guid CentreId, string CentreName, string Text, bool HasToDo, bool IsRequired);

/// <summary>
/// Staff training on a centre's policies (gaps in the plan, task 1), for the centre's managers
/// (<see cref="StaffAccess"/>, as for the rest of the staff records). Rows go through the tenant-scoped
/// context, so they stay in the organisation and land in the audit log.
/// </summary>
public sealed class TrainingService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string Path = "/app/staff/training";

    public const string CentreNotFound = "That centre wasn't found.";

    /// <summary>The link to a centre's page, and to the record to download.</summary>
    public static string UrlOf(Guid centreId) => $"{Path}?centre={centreId}";

    public static string RecordUrlOf(Guid centreId) => $"{Path}/{centreId}.pdf";

    /// <summary>The centres whose staff the person manages, by name.</summary>
    public async Task<IReadOnlyList<TrainingCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await db.Centres.AsNoTracking().Select(c => new TrainingCentre(c.Id, c.Name)).ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>A centre's training, or null when the centre isn't the person's to manage.</summary>
    public async Task<CentreTraining?> ForCentreAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await CentreAsync(db, centreId, cancellationToken) is { } centre ? await LoadAsync(db, centre, cancellationToken) : null;
    }

    /// <summary>
    /// Where one staff member stands, with their centre's; null when they aren't the person's to see. Somebody
    /// who has left isn't in <see cref="CentreTraining.People"/>.
    /// </summary>
    public async Task<CentreTraining?> ForStaffAsync(Guid staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centreId = await db.Staff.AsNoTracking().Where(s => s.Id == staffId).Select(s => (Guid?)s.CentreId).SingleOrDefaultAsync(cancellationToken);
        return centreId is { } id && await CentreAsync(db, id, cancellationToken) is { } centre ? await LoadAsync(db, centre, cancellationToken) : null;
    }

    /// <summary>Where each centre stands whose staff the person manages, by name: for the Staff page and their home page.</summary>
    public async Task<IReadOnlyList<TrainingSummary>> SummariesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await Rows(db.Centres).ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var standing = await StandingAsync(db, centres, cancellationToken);
        return centres
            .Select(c => new TrainingSummary(
                c.Id, c.Name, TrainingRules.Text(standing[c.Id].People), standing[c.Id].People.Any(p => p.ToDo.Count > 0),
                TrainingRules.IsRequired(c.Province, TodayAt(c))))
            .ToList();
    }

    /// <summary>Records a training. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordAsync(Guid centreId, TrainingInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(CentreNotFound)];
        }
        var problems = TrainingRules.Check(input, TodayAt(centre));
        if (problems.Count > 0)
        {
            return problems;
        }
        var training = await LoadAsync(db, centre, cancellationToken);
        var people = input.StaffIds.Distinct().ToList();
        // In the order of the list, whatever order they were ticked in.
        var policies = training.Policies.Where(p => p.IsUsed && input.PolicyKeys.Contains(p.Key)).Select(p => p.Key).ToList();
        if (policies.Count != input.PolicyKeys.Distinct().Count() || !people.All(id => training.People.Any(p => p.StaffId == id)))
        {
            return [Words.Of("The staff or the policies have changed since you opened the page. Open it again.")];
        }
        var row = new StaffTraining
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centreId, HeldOn = input.HeldOn!.Value,
            How = string.IsNullOrWhiteSpace(input.How) ? null : input.How.Trim(), Policies = string.Join(' ', policies),
            RecordedAtUtc = time.GetUtcNow(), RecordedByName = NameOf(),
        };
        db.StaffTrainings.Add(row);
        db.StaffTrainingPeople.AddRange(people.Select(id => new StaffTrainingPerson
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centreId, TrainingId = row.Id, StaffMemberId = id,
        }));
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Takes back a training recorded by mistake. Nothing when done, or when it was already; otherwise what is wrong.</summary>
    public async Task<string?> TakeBackAsync(Guid trainingId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await db.StaffTrainings.SingleOrDefaultAsync(t => t.Id == trainingId, cancellationToken);
        if (row is null || !StaffAccess.CanManage(currentUser.User, row.CentreId))
        {
            return Words.Of("That training wasn't found.");
        }
        if (row.TakenBackAtUtc is null)
        {
            (row.TakenBackAtUtc, row.TakenBackByName) = (time.GetUtcNow(), NameOf());
            await db.SaveChangesAsync(cancellationToken);
        }
        return null;
    }

    /// <summary>Records what a centre says about one of its policies, or adds one of its own. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> SayAsync(Guid centreId, PolicyInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(CentreNotFound)];
        }
        var said = (await SaidAsync(db, [centreId], cancellationToken))[centreId].ToList();
        var policies = TrainingRules.PoliciesOf(centre.Province, said);
        var problems = TrainingRules.Check(input, policies, TodayAt(centre));
        if (problems.Count > 0)
        {
            return problems;
        }
        var policy = policies.FirstOrDefault(p => p.Key == input.Key);
        db.CentrePolicies.Add(new CentrePolicy
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centreId,
            PolicyKey = policy?.Key ?? TrainingRules.NewOwnKey(),
            // The province's names are Alaga's, in both languages; one of the centre's own keeps the name it was given.
            Title = policy is null ? input.Title!.Trim() : policy.Listed is null ? policy.Name : null,
            IsUsed = input.IsUsed,
            ChangedOn = input.IsUsed ? input.ChangedOn : null,
            TrainedSince = TrainingRules.TrainedSince(input, said.Where(s => s.Key == policy?.Key)),
            RepeatMonths = input.IsUsed ? input.RepeatMonths : null,
            // Without a day there is nothing the note could be about.
            Note = string.IsNullOrWhiteSpace(input.Note) || input is { IsUsed: true, ChangedOn: null } ? null : input.Note.Trim(),
            RecordedAtUtc = time.GetUtcNow(), RecordedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>The record as a PDF for an inspector, or null when the centre isn't the person's to manage.</summary>
    public async Task<IncidentPdfFile?> PdfAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        var training = await ForCentreAsync(centreId, cancellationToken);
        if (training is null)
        {
            return null;
        }
        var title = Words.Of("Staff training on policies and procedures");
        var content = IncidentPdfMaker.Make(TrainingRules.Parts(training), title, training.CentreName, time.GetUtcNow(), $"{training.CentreName}, {title}");
        return new IncidentPdfFile(content, $"staff-training-{training.Today:yyyy-MM-dd}.pdf");
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string Province, string TimeZoneId);

    private static IQueryable<CentreRow> Rows(IQueryable<Centre> centres) =>
        centres.Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.Province, c.TimeZoneId));

    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        StaffAccess.CanManage(currentUser.User, centreId)
            ? await Rows(db.Centres.Where(c => c.Id == centreId)).SingleOrDefaultAsync(cancellationToken)
            : null;

    private DateOnly TodayAt(CentreRow centre) => CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);

    /// <summary>Everything the centres have said about their policies, by centre.</summary>
    private static async Task<ILookup<Guid, PolicySaid>> SaidAsync(AlagaDbContext db, IReadOnlyList<Guid> centreIds, CancellationToken cancellationToken) =>
        (await db.CentrePolicies.AsNoTracking()
            .Where(p => centreIds.Contains(p.CentreId))
            .Select(p => new { p.CentreId, Said = new PolicySaid(p.PolicyKey, p.Title, p.IsUsed, p.ChangedOn, p.TrainedSince, p.RepeatMonths, p.Note, p.RecordedAtUtc) })
            .ToListAsync(cancellationToken))
        .ToLookup(p => p.CentreId, p => p.Said);

    private sealed record Standing(IReadOnlyList<PolicyNow> Policies, IReadOnlyList<PersonTraining> People);

    /// <summary>
    /// Where the staff of each centre stand today, those still to start included. What somebody learned at
    /// another centre of the organisation counts, as the policies are the same licensee's.
    /// </summary>
    private async Task<Dictionary<Guid, Standing>> StandingAsync(AlagaDbContext db, IReadOnlyList<CentreRow> centres, CancellationToken cancellationToken)
    {
        if (centres.Count == 0)
        {
            return [];
        }
        var centreIds = centres.Select(c => c.Id).ToList();
        var said = await SaidAsync(db, centreIds, cancellationToken);
        var staff = (await db.Staff.AsNoTracking()
                .Where(s => centreIds.Contains(s.CentreId))
                .Select(s => new { s.Id, s.CentreId, s.FullName, s.Kind, s.StartDate, s.EndDate })
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.CentreId);
        var trained = (await db.StaffTrainingPeople.AsNoTracking()
                .Join(db.Staff.Where(s => centreIds.Contains(s.CentreId)), p => p.StaffMemberId, s => s.Id, (p, s) => new { p.TrainingId, p.StaffMemberId })
                .Join(db.StaffTrainings.Where(t => t.TakenBackAtUtc == null), p => p.TrainingId, t => t.Id, (p, t) => new { p.StaffMemberId, t.HeldOn, t.Policies })
                .ToListAsync(cancellationToken))
            .SelectMany(t => StaffTraining.KeysIn(t.Policies).Select(key => (t.StaffMemberId, Key: key, t.HeldOn)))
            .ToLookup(t => (t.StaffMemberId, t.Key), t => t.HeldOn);
        return centres.ToDictionary(c => c.Id, centre =>
        {
            var today = TodayAt(centre);
            var policies = TrainingRules.PoliciesOf(centre.Province, said[centre.Id]);
            var used = policies.Where(p => p.IsUsed).ToList();
            return new Standing(policies, staff[centre.Id]
                .Where(s => s.EndDate is null || s.EndDate >= today)
                .OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
                .Select(s => new PersonTraining(
                    s.Id, s.FullName, s.Kind, s.StartDate > today ? s.StartDate : null, TrainingRules.IsAsked(s.Kind),
                    used.Select(p => TrainingRules.StateOf(p, trained[(s.Id, p.Key)].ToList(), today)).ToList()))
                .ToList());
        });
    }

    /// <summary>A centre's training: where its staff stand, and everything recorded there.</summary>
    private async Task<CentreTraining> LoadAsync(AlagaDbContext db, CentreRow centre, CancellationToken cancellationToken)
    {
        var standing = (await StandingAsync(db, [centre], cancellationToken))[centre.Id];
        var rows = await db.StaffTrainings.AsNoTracking()
            .Where(t => t.CentreId == centre.Id)
            .OrderByDescending(t => t.HeldOn).ThenByDescending(t => t.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        // With the names of those who have left since.
        var names = (await db.StaffTrainingPeople.AsNoTracking()
                .Where(p => p.CentreId == centre.Id)
                .Join(db.Staff, p => p.StaffMemberId, s => s.Id, (p, s) => new { p.TrainingId, s.FullName })
                .ToListAsync(cancellationToken))
            .ToLookup(p => p.TrainingId, p => p.FullName);
        // A policy the centre added and no longer uses keeps its name here.
        var own = (await db.CentrePolicies.AsNoTracking()
                .Where(p => p.CentreId == centre.Id && p.Title != null)
                .Select(p => new { p.PolicyKey, p.Title })
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToLookup(p => p.PolicyKey, p => p.Title!);
        return new CentreTraining(
            centre.Id, centre.Name, centre.Province, centre.TimeZoneId, TodayAt(centre), standing.Policies, standing.People,
            rows.Select(t => new TrainingRow(
                    t.Id, t.HeldOn, t.How, names[t.Id].Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
                    StaffTraining.KeysIn(t.Policies).Select(key => own[key].FirstOrDefault() ?? TrainingRules.NameOf(key)).ToList(),
                    t.RecordedAtUtc, t.RecordedByName, t.TakenBackAtUtc, t.TakenBackByName))
                .ToList());
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A manager" : name.Trim();
        return name.Length <= StaffTraining.MaxNameLength ? name : name[..StaffTraining.MaxNameLength];
    }
}
