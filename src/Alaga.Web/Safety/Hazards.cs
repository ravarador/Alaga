using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Announcements;
using Alaga.Web.Identity;
using Alaga.Web.Staff;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Safety;

/// <summary>A hazard as the director records it.</summary>
public sealed record HazardInput(string? Location, string? Description, string? Steps, bool IsCommon, DateOnly? FoundOn);

public sealed record HazardStepRow(Guid Id, HazardStepKind Kind, string Note, DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>Where telling the families about a hazard stands.</summary>
public enum HazardNotice
{
    /// <summary>A common hazard managed by standard safety measures (s. 24.3(3)).</summary>
    NotNeeded,

    /// <summary>Before s. 24.3 is in force.</summary>
    NotYetRequired,

    /// <summary>The families are still to be told.</summary>
    Due,

    Told,
}

public sealed record HazardSummary(
    Guid Id, string Location, string Description, bool IsCommon, DateOnly FoundOn, HazardNotice Notice, DateOnly? RemovedOn);

public sealed record CentreHazards(
    Guid CentreId, string CentreName, string TimeZoneId, DateOnly Today, IReadOnlyList<HazardSummary> Open, IReadOnlyList<HazardSummary> Removed);

public sealed record HazardDetail(
    Guid Id, Guid CentreId, string CentreName, string TimeZoneId, string Location, string Description, string Steps, bool IsCommon,
    DateOnly FoundOn, DateTimeOffset RecordedAtUtc, string RecordedByName, IReadOnlyList<HazardStepRow> History,
    HazardNotice Notice, string NoticeText, string DraftNotice, bool Removed);

/// <summary>
/// The hazard register's rules (Milestone 3.5, task 5). O. Reg. 137/15, s. 24.3, added by O. Reg.
/// 197/26, s. 7, in force January 1, 2027 (s. 22(2)), read on e-Laws Dec 6, 2026: (1) best
/// efforts to make the centre safe by eliminating or mitigating the risks of hazards at the
/// premises; (2) notify the parents of children enrolled of any such hazard and the steps taken or
/// to be taken; (3) except hazards commonly found at a centre and managed by standard safety
/// measures (hazardous substances locked in a cabinet, outlet covers, more supervision on
/// playgrounds).
/// </summary>
public static class HazardRules
{
    /// <summary>
    /// Whether a province has families told of a hazard: Ontario's s. 24.3. No such duty was found in
    /// Alberta's Child Care Licensing Handbook (September 2025), so its centres don't get the register.
    /// </summary>
    public static bool AppliesIn(string province) => province == Provinces.Ontario;

    /// <summary>The day s. 24.3 comes into force (O. Reg. 197/26, s. 22(2)).</summary>
    public static readonly DateOnly NoticeFrom = new(2027, 1, 1);

    public const string Source = "O. Reg. 137/15, s. 24.3";

    /// <summary>What is wrong with a new hazard; empty when it can be recorded.</summary>
    public static IReadOnlyList<string> Check(HazardInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        Need(input.Location, Hazard.MaxLocationLength, Words.Of("Say where it is."), "where it is", problems);
        Need(input.Description, Hazard.MaxDescriptionLength, Words.Of("Say what the hazard is."), "what the hazard is", problems);
        Need(input.Steps, Hazard.MaxStepsLength, Words.Of("Say what has been or will be done about it."), "what has been or will be done", problems);
        if (input.FoundOn is null)
        {
            problems.Add(Words.Of("Give the day it was found."));
        }
        else if (input.FoundOn > today)
        {
            problems.Add(Words.Of("It can't have been found in the future."));
        }
        return problems;
    }

    private static void Need(string? value, int max, string missing, string what, List<string> problems)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            problems.Add(missing);
        }
        else if (text.Length > max)
        {
            problems.Add(Words.Of("Keep {0} to {1:N0} characters.", what, max));
        }
    }

    /// <summary>Where telling the families stands on <paramref name="today"/>.</summary>
    public static HazardNotice Notice(bool isCommon, bool told, DateOnly today) =>
        told ? HazardNotice.Told
        : isCommon ? HazardNotice.NotNeeded
        : today < NoticeFrom ? HazardNotice.NotYetRequired
        : HazardNotice.Due;

    public static string NoticeText(HazardNotice notice, DateOnly? toldOn = null) => notice switch
    {
        HazardNotice.Told => toldOn is { } day ? Words.Of("The families were told on {0}.", Day(day)) : Words.Of("The families were told."),
        HazardNotice.NotNeeded => Words.Of("A common hazard managed by standard safety measures: the families don't need to be told (O. Reg. 137/15, s. 24.3(3))."),
        HazardNotice.NotYetRequired => Words.Of("Telling the families about a hazard and the steps taken is required from January 1, 2027 (O. Reg. 137/15, s. 24.3(2)). You can tell them now."),
        _ => Words.Of("Tell the families about this hazard and the steps taken (O. Reg. 137/15, s. 24.3(2))."),
    };

    /// <summary>The announcement's title: "Hazard at Maple Street: Outdoor play space".</summary>
    public static string Title(string centreName, string location)
    {
        var title = Words.Of("Hazard at {0}: {1}", centreName, location);
        return title.Length <= Announcement.MaxTitleLength ? title : title[..Announcement.MaxTitleLength];
    }

    /// <summary>A first draft of what the families are told, for the director to edit.</summary>
    public static string DraftNotice(string centreName, string location, string description, string steps) =>
        string.Join("\n\n",
            Words.Of("We found a hazard at {0}.", centreName),
            Words.Of("Where: {0}", location),
            Words.Of("What it is: {0}", description),
            Words.Of("What we have done or will do: {0}", steps),
            Words.Of("Please speak to the centre's director with any questions."));

    /// <summary>"December 3, 2026".</summary>
    public static string Day(DateOnly day) => Dates.Format(day, "MMMM d, yyyy");

    public static string StepText(HazardStepKind kind) => kind switch
    {
        HazardStepKind.FamiliesTold => Words.Of("Families told"),
        HazardStepKind.Removed => Words.Of("Removed"),
        _ => Words.Of("Update"),
    };
}

/// <summary>
/// The hazard register (Milestone 3.5, task 5): a centre's managers (<see cref="StaffAccess"/>)
/// record hazards, tell the families with an announcement, add updates and mark a hazard removed.
/// Rows go through the tenant-scoped context, so they stay in the organisation and land in the
/// audit log.
/// </summary>
public sealed class HazardService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, AnnouncementService announcements)
{
    public const string NotFound = "That hazard wasn't found.";

    public const string CentreNotFound = "That centre wasn't found.";

    public const string AlreadyTold = "The families have already been told about this hazard.";

    public const string AlreadyRemoved = "This hazard is already marked removed.";

    /// <summary>
    /// A centre's hazards, open first, newest first; null when the centre isn't the person's to manage
    /// or its province has no register (<see cref="HazardRules.AppliesIn"/>).
    /// </summary>
    public async Task<CentreHazards?> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
        var hazards = await db.Hazards.AsNoTracking()
            .Where(h => h.CentreId == centreId)
            .OrderByDescending(h => h.FoundOn).ThenByDescending(h => h.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        var ids = hazards.Select(h => h.Id).ToList();
        var steps = await db.HazardSteps.AsNoTracking()
            .Where(s => ids.Contains(s.HazardId) && s.Kind != HazardStepKind.Update)
            .Select(s => new { s.HazardId, s.Kind, s.RecordedAtUtc })
            .ToListAsync(cancellationToken);
        var rows = hazards.Select(h =>
        {
            var told = steps.Any(s => s.HazardId == h.Id && s.Kind == HazardStepKind.FamiliesTold);
            var removed = steps.FirstOrDefault(s => s.HazardId == h.Id && s.Kind == HazardStepKind.Removed);
            return new HazardSummary(h.Id, h.Location, h.Description, h.IsCommon, h.FoundOn, HazardRules.Notice(h.IsCommon, told, today),
                removed is null ? null : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(removed.RecordedAtUtc, zone).DateTime));
        }).ToList();
        return new CentreHazards(centre.Id, centre.Name, centre.TimeZoneId, today,
            rows.Where(r => r.RemovedOn is null).ToList(), rows.Where(r => r.RemovedOn is not null).ToList());
    }

    /// <summary>A hazard with its history; null when it isn't there or isn't the person's to manage.</summary>
    public async Task<HazardDetail?> DetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var hazard = await db.Hazards.AsNoTracking().SingleOrDefaultAsync(h => h.Id == id, cancellationToken);
        if (hazard is null)
        {
            return null;
        }
        var centre = await CentreAsync(db, hazard.CentreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
        var history = await db.HazardSteps.AsNoTracking()
            .Where(s => s.HazardId == id)
            .OrderBy(s => s.RecordedAtUtc)
            .Select(s => new HazardStepRow(s.Id, s.Kind, s.Note, s.RecordedAtUtc, s.RecordedByName))
            .ToListAsync(cancellationToken);
        var told = history.FirstOrDefault(s => s.Kind == HazardStepKind.FamiliesTold);
        var notice = HazardRules.Notice(hazard.IsCommon, told is not null, today);
        return new HazardDetail(hazard.Id, centre.Id, centre.Name, centre.TimeZoneId, hazard.Location, hazard.Description, hazard.Steps,
            hazard.IsCommon, hazard.FoundOn, hazard.RecordedAtUtc, hazard.RecordedByName, history, notice,
            HazardRules.NoticeText(notice, told is null ? null : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(told.RecordedAtUtc, zone).DateTime)),
            HazardRules.DraftNotice(centre.Name, hazard.Location, hazard.Description, hazard.Steps),
            history.Any(s => s.Kind == HazardStepKind.Removed));
    }

    /// <summary>Records a hazard. Its id when saved; otherwise what is wrong.</summary>
    public async Task<(Guid? Id, IReadOnlyList<string> Problems)> RecordAsync(Guid centreId, HazardInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return (null, [Words.Of(CentreNotFound)]);
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
        var problems = HazardRules.Check(input, today);
        if (problems.Count > 0)
        {
            return (null, problems);
        }
        var hazard = new Hazard
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Location = input.Location!.Trim(),
            Description = input.Description!.Trim(),
            Steps = input.Steps!.Trim(),
            IsCommon = input.IsCommon,
            FoundOn = input.FoundOn!.Value,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = NameOf(),
        };
        db.Hazards.Add(hazard);
        await db.SaveChangesAsync(cancellationToken);
        return (hazard.Id, []);
    }

    /// <summary>
    /// Sends the families of the children enrolled at the centre an announcement about the hazard,
    /// and records that they were told, with the text. Nothing when sent; otherwise what is wrong.
    /// </summary>
    /// <param name="linkBase">The app's address, for the link in the email.</param>
    public async Task<(IReadOnlyList<string> Problems, AnnouncementSendResult? Sent)> TellFamiliesAsync(
        Guid id, string? text, string? linkBase, CancellationToken cancellationToken = default)
    {
        var detail = await DetailAsync(id, cancellationToken);
        if (detail is null)
        {
            return ([Words.Of(NotFound)], null);
        }
        if (detail.Notice is HazardNotice.Told)
        {
            return ([Words.Of(AlreadyTold)], null);
        }
        if (detail.Removed)
        {
            return ([Words.Of(AlreadyRemoved)], null);
        }
        var message = text?.Trim();
        if (string.IsNullOrEmpty(message))
        {
            return ([Words.Of("Write what the families are told.")], null);
        }
        if (message.Length > Announcement.MaxTextLength)
        {
            return ([Words.Of("Keep the message to {0:N0} characters.", Announcement.MaxTextLength)], null);
        }
        var (problem, sent) = await announcements.CreateAsync(
            new AnnouncementInput(detail.CentreId, null, HazardRules.Title(detail.CentreName, detail.Location), message), linkBase, cancellationToken);
        if (problem is not null)
        {
            return ([problem], null);
        }
        var saved = await AddAsync(id, HazardStepKind.FamiliesTold, message, cancellationToken);
        return (saved, sent);
    }

    /// <summary>Adds an update, or marks the hazard removed. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddStepAsync(Guid id, HazardStepKind kind, string? note, CancellationToken cancellationToken = default)
    {
        if (kind is HazardStepKind.FamiliesTold)
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Families are told with TellFamiliesAsync.");
        }
        var detail = await DetailAsync(id, cancellationToken);
        if (detail is null)
        {
            return [Words.Of(NotFound)];
        }
        if (detail.Removed)
        {
            return [Words.Of(AlreadyRemoved)];
        }
        var text = note?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return [kind is HazardStepKind.Removed ? Words.Of("Say how it was removed or made safe.") : Words.Of("Say what was done.")];
        }
        if (text.Length > HazardStep.MaxNoteLength)
        {
            return [Words.Of("Keep it to {0:N0} characters.", HazardStep.MaxNoteLength)];
        }
        return await AddAsync(id, kind, text, cancellationToken);
    }

    private async Task<IReadOnlyList<string>> AddAsync(Guid id, HazardStepKind kind, string note, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var hazard = await db.Hazards.AsNoTracking().SingleOrDefaultAsync(h => h.Id == id, cancellationToken);
        if (hazard is null)
        {
            return [Words.Of(NotFound)];
        }
        db.HazardSteps.Add(new HazardStep
        {
            Id = Guid.NewGuid(),
            OrganisationId = hazard.OrganisationId,
            CentreId = hazard.CentreId,
            HazardId = id,
            Kind = kind,
            Note = note,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = NameOf(),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Two people at once: the first one's stands.
            return [kind is HazardStepKind.Removed ? Words.Of(AlreadyRemoved) : Words.Of(AlreadyTold)];
        }
        return [];
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string TimeZoneId, string Province);

    /// <summary>The centre, when it is the person's to manage and in a province with a hazard register.</summary>
    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId, c.Province))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && HazardRules.AppliesIn(centre.Province) && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= Hazard.MaxNameLength ? name : name[..Hazard.MaxNameLength];
    }
}
