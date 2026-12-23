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
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.IndividualPlans;

/// <summary>A staff member who reads a plan.</summary>
/// <param name="ReadAt">When they did, in the centre's time; null when they haven't yet.</param>
/// <param name="RecordedBy">The director who wrote it down; null when they said so on a tablet.</param>
public sealed record PlanReader(Guid StaffId, string FullName, DateTimeOffset? ReadAt, string? RecordedBy);

/// <summary>A plan as the office sees it. Times are the centre's.</summary>
/// <param name="Agreements">Everything parents signed, the last first.</param>
/// <param name="Readers">Everyone who works at the child's centre now, by name; of a plan that has ended, those who read it.</param>
/// <param name="IsReplaced">Whether another took its place when it ended.</param>
public sealed record PlanView(
    Guid Id, IndividualPlanContent Content, DateOnly? MedicationExpiresOn, string WrittenBy, DateTimeOffset WrittenAt,
    IReadOnlyList<IndividualPlanAgreed> Agreements, IReadOnlyList<PlanReader> Readers,
    DateTimeOffset? RemindedAt, DateTimeOffset? EndedAt, string? EndedBy, bool IsReplaced)
{
    /// <summary>The agreement that counts, or null.</summary>
    public IndividualPlanAgreed? Agreed => IndividualPlanRules.Latest(Agreements);

    public IReadOnlyList<PlanReader> Unread => Readers.Where(r => r.ReadAt is null).ToList();
}

/// <summary>A child's plan page in the office.</summary>
/// <param name="HasEmail">Whether a parent gets the emails; if not, the centre asks on paper.</param>
/// <param name="Need">What the child's health alerts say about a plan.</param>
/// <param name="StartWith">For a first plan, what the alerts already say.</param>
/// <param name="Current">The plan that holds now, or null.</param>
/// <param name="Earlier">Those before it, the last first.</param>
public sealed record ChildPlans(
    Guid ChildId, string ChildName, string GoesBy, DateOnly DateOfBirth, string? PhotoUrl, Guid CentreId, string CentreName, string Province,
    DateOnly Today, TimeZoneInfo TimeZone, bool CanManage, bool HasEmail, PlanNeed Need, IndividualPlanContent StartWith,
    PlanView? Current, IReadOnlyList<PlanView> Earlier);

/// <summary>What telling a family gave: how many emails went, and any that didn't.</summary>
public sealed record PlanSent(int Emails, IReadOnlyList<string> Problems);

/// <summary>What became of writing, changing or ending a plan.</summary>
/// <param name="Told">What telling the family gave, or null when there was nothing to tell.</param>
public sealed record PlanSaved(string? Problem, PlanSent? Told = null);

/// <summary>A child's plan as their parent sees it; <see cref="PlanId"/> is null when there is none.</summary>
public sealed record FamilyPlan(
    Guid ChildId, string ChildName, string CentreName, DateOnly Today, TimeZoneInfo TimeZone, Guid? PlanId, IndividualPlanContent? Content,
    DateOnly? MedicationExpiresOn, string? WrittenBy, DateTimeOffset? WrittenAt, IndividualPlanAgreed? Agreed)
{
    /// <summary>Whether the centre waits for a parent to read it and agree.</summary>
    public bool IsAwaited => PlanId is not null && IndividualPlanRules.IsAwaited(Agreed, Today);
}

/// <summary>
/// Individualized plans for a severe allergy or another medical need (gaps in the plan, task 6). The
/// people who run a centre write one with the parent; the parent reads it and agrees on their own page,
/// or on paper that the centre types in; and everyone who works there reads it, on the classroom tablet.
/// Staff who may see the child read it in the office too.
/// </summary>
/// <remarks>
/// What was agreed to and read never changes. A director who changes a plan ends it and puts another in
/// its place, which the parent is asked about and staff read again. Only the day the medication expires
/// can be changed by itself, as that is about what the parent brought, not about what staff do. The
/// rules and their sources are in <see cref="IndividualPlanRules"/>.
/// </remarks>
public sealed class IndividualPlanService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, IEmailSender email,
    FamilyService? family = null, ClassroomChanges? changes = null, FamilyPushQueue? toFamilies = null, PhotoLinks? photos = null)
{
    public const string NotFound = "There's no child here that you can see.";

    public const string NotAllowed = "Only a director can write or change a child's plan.";

    public const string ChangedMeanwhile = "Someone else changed this plan a moment ago. Load the page again to see it.";

    public static string PathOf(Guid childId) => $"/app/children/{childId}/plan";

    public static string FamilyPathOf(Guid childId) => $"{AppAreas.FamilyPath}/{childId}/plan";

    /// <summary>A child's plan and those before it, for staff who may see the child; otherwise null.</summary>
    public async Task<ChildPlans?> FindAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.AsNoTracking().Include(c => c.Centre).Include(c => c.HealthAlerts)
            .SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return null;
        }
        var zone = CentreTime.Zone(child.Centre.TimeZoneId);
        var today = TodayAt(child.Centre.TimeZoneId);
        var plans = await db.IndividualPlans.AsNoTracking().Where(p => p.ChildId == childId).ToListAsync(cancellationToken);
        var agreements = await AgreementsAsync(db, plans.Select(p => p.Id).ToList(), cancellationToken);
        var readings = await ReadingsAsync(db, plans.Select(p => p.Id).ToList(), cancellationToken);
        var staff = await StaffAsync(db, child.CentreId, today, cancellationToken);
        var replaced = plans.Select(p => p.ReplacesId).OfType<Guid>().ToHashSet();
        var views = plans
            .OrderByDescending(p => p.CreatedAtUtc)
            .Select(p => new PlanView(
                p.Id, p.ToContent(), p.MedicationExpiresOn, p.CreatedByName, TimeZoneInfo.ConvertTime(p.CreatedAtUtc, zone),
                agreements[p.Id].OrderByDescending(a => a.SignedOn).ThenByDescending(a => a.RecordedAtUtc).ToList(),
                (p.EndedAtUtc is null
                    ? staff.Select(s => ToReader(s.Id, s.FullName, readings[p.Id].FirstOrDefault(r => r.StaffMemberId == s.Id), zone))
                    : readings[p.Id].Select(r => ToReader(r.StaffMemberId, r.StaffMember.FullName, r, zone)).OrderBy(r => r.FullName, StringComparer.CurrentCultureIgnoreCase))
                .ToList(),
                Local(p.RemindedAtUtc, zone), Local(p.EndedAtUtc, zone), p.EndedByName, replaced.Contains(p.Id)))
            .ToList();
        var emails = await ReportSending.FamilyEmailsAsync(db, [childId], FamilyNews.IndividualPlan, cancellationToken);
        return new ChildPlans(
            childId, child.DisplayName, AttendanceNoticeService.GoesBy(child), child.DateOfBirth, photos?.For(currentUser.User, child.OrganisationId, child.ProfilePhotoId),
            child.CentreId, child.Centre.Name, child.Centre.Province, today, zone, ChildrenAccess.CanManage(currentUser.User, child.CentreId),
            emails[childId].Any(), PlanNeeds.Of(child.HealthAlerts), PlanNeeds.StartWith(child.HealthAlerts),
            views.SingleOrDefault(v => v.EndedAt is null), views.Where(v => v.EndedAt is not null).ToList());
    }

    /// <summary>
    /// Writes a child's first plan, or puts one in place of the plan that holds now, and asks the family
    /// to read it. When only the medication's date is different, the plan stays and just the date changes.
    /// </summary>
    /// <param name="replaces">The plan the director had before them, or null when there was none.</param>
    /// <param name="linkBase">The app's address, for the link in the email.</param>
    public async Task<PlanSaved> SaveAsync(
        Guid childId, IndividualPlanContent input, DateOnly? medicationExpiresOn, Guid? replaces, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (child, refused) = await ManagedAsync(db, childId, cancellationToken);
        if (child is null)
        {
            return new(refused);
        }
        var content = IndividualPlanRules.Tidy(input);
        if (IndividualPlanRules.Check(content, child.Centre.Province) is { } problem)
        {
            return new(problem);
        }
        if (medicationExpiresOn is not null && content.Medication is null)
        {
            return new(Words.Of("Say which medication expires on that day, and where it is kept."));
        }
        var current = await CurrentAsync(db, childId, cancellationToken);
        if (current?.Id != replaces)
        {
            return new(Words.Of(ChangedMeanwhile));
        }
        if (current is not null && current.ToContent() == content)
        {
            current.MedicationExpiresOn = medicationExpiresOn;
            if (!await SavedAsync(db, cancellationToken))
            {
                return new(Words.Of(ChangedMeanwhile));
            }
            changes?.Publish(child.CentreId);
            return new(null);
        }
        if (current is not null)
        {
            End(current);
        }
        var plan = IndividualPlan.From(content, Guid.NewGuid(), child.OrganisationId, childId, medicationExpiresOn, time.GetUtcNow(), MyName());
        plan.ReplacesId = current?.Id;
        plan.CreatedByUserId = AlagaClaims.UserIdOf(currentUser.User);
        db.IndividualPlans.Add(plan);
        if (!await SavedAsync(db, cancellationToken))
        {
            return new(Words.Of(ChangedMeanwhile));
        }
        changes?.Publish(child.CentreId);
        return new(null, await TellAsync(db, child, current is null ? PlanNews.Written : PlanNews.Changed, linkBase, cancellationToken));
    }

    /// <summary>Changes the day the medication at the centre expires. Null when it is stored; otherwise why not.</summary>
    public async Task<string?> SetExpiryAsync(Guid planId, DateOnly? expiresOn, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (plan, child, refused) = await OpenAsync(db, planId, cancellationToken);
        if (plan is null || child is null)
        {
            return refused;
        }
        if (plan.Medication is null)
        {
            return Words.Of("This plan has no medication.");
        }
        plan.MedicationExpiresOn = expiresOn;
        if (!await SavedAsync(db, cancellationToken))
        {
            return Words.Of(ChangedMeanwhile);
        }
        changes?.Publish(child.CentreId);
        return null;
    }

    /// <summary>Ends a plan the child no longer needs, and tells the family.</summary>
    public async Task<PlanSaved> EndAsync(Guid planId, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (plan, child, refused) = await OpenAsync(db, planId, cancellationToken);
        if (plan is null || child is null)
        {
            return new(refused);
        }
        End(plan);
        if (!await SavedAsync(db, cancellationToken))
        {
            return new(Words.Of(ChangedMeanwhile));
        }
        changes?.Publish(child.CentreId);
        return new(null, await TellAsync(db, child, PlanNews.Ended, linkBase, cancellationToken));
    }

    /// <summary>Reminds the family to read the plan, when nobody agreed yet or the year is nearly over. Once a day at most.</summary>
    public async Task<PlanSaved> RemindAsync(Guid planId, string? linkBase, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (plan, child, refused) = await OpenAsync(db, planId, cancellationToken);
        if (plan is null || child is null)
        {
            return new(refused);
        }
        var today = TodayAt(child.Centre.TimeZoneId);
        var agreed = IndividualPlanRules.Latest((await AgreementsAsync(db, [planId], cancellationToken))[planId]);
        if (!IndividualPlanRules.IsAwaited(agreed, today))
        {
            return new(Words.Of("A parent has agreed to this plan already."));
        }
        if (plan.RemindedAtUtc is { } reminded && CentreTime.DayAt(reminded, child.Centre.TimeZoneId) == today)
        {
            return new(Words.Of("The family was already reminded today."));
        }
        plan.RemindedAtUtc = time.GetUtcNow();
        if (!await SavedAsync(db, cancellationToken))
        {
            return new(Words.Of(ChangedMeanwhile));
        }
        return new(null, await TellAsync(db, child, agreed is null ? PlanNews.Reminder : PlanNews.Yearly, linkBase, cancellationToken));
    }

    /// <summary>Types in that a parent agreed on paper. Null when it is stored; otherwise why not.</summary>
    public async Task<string?> RecordPaperAsync(Guid planId, string? signedBy, DateOnly? signedOn, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (plan, child, refused) = await OpenAsync(db, planId, cancellationToken);
        if (plan is null || child is null)
        {
            return refused;
        }
        if (string.IsNullOrWhiteSpace(signedBy))
        {
            return Words.Of("Type the name of the parent who signed it.");
        }
        if (NameTooLong(signedBy) is { } problem)
        {
            return problem;
        }
        if (signedOn is not { } day)
        {
            return Words.Of("Choose the day it was signed.");
        }
        if (day > TodayAt(child.Centre.TimeZoneId))
        {
            return Words.Of("The day it was signed can't be in the future.");
        }
        if (day < CentreTime.DayAt(plan.CreatedAtUtc, child.Centre.TimeZoneId))
        {
            return Words.Of("This plan was written after that day. The parent has to sign it as it is now.");
        }
        var agreements = (await AgreementsAsync(db, [planId], cancellationToken))[planId];
        if (agreements.Any(a => a.SignedOn == day && a.SignedBy == signedBy.Trim()))
        {
            // The same form a second time.
            return null;
        }
        db.IndividualPlanAgreements.Add(new IndividualPlanAgreement
        {
            Id = Guid.NewGuid(),
            OrganisationId = plan.OrganisationId,
            PlanId = planId,
            SignedByName = signedBy.Trim(),
            SignedOn = day,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = MyName(),
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
        });
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(child.CentreId);
        return null;
    }

    /// <summary>A director writes down that a staff member read a plan, for one who doesn't use a tablet. Null when it is stored; otherwise why not.</summary>
    public async Task<string?> RecordReadingAsync(Guid planId, Guid staffMemberId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (plan, child, refused) = await OpenAsync(db, planId, cancellationToken);
        if (plan is null || child is null)
        {
            return refused;
        }
        if ((await StaffAsync(db, child.CentreId, TodayAt(child.Centre.TimeZoneId), cancellationToken)).All(s => s.Id != staffMemberId))
        {
            return Words.Of("That person doesn't work at this centre.");
        }
        await ReadAsync(db, plan, staffMemberId, MyName(), cancellationToken);
        changes?.Publish(child.CentreId);
        return null;
    }

    /// <summary>The plan of one of the signed-in parent's children; null when the child isn't theirs to see.</summary>
    public async Task<FamilyPlan?> ForFamilyAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return null;
        }
        var centre = link.Child.Centre;
        var zone = CentreTime.Zone(centre.TimeZoneId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var plan = await CurrentAsync(db, childId, cancellationToken);
        var agreed = plan is null ? null : IndividualPlanRules.Latest((await AgreementsAsync(db, [plan.Id], cancellationToken))[plan.Id]);
        return new FamilyPlan(
            childId, AttendanceNoticeService.GoesBy(link.Child), centre.Name, TodayAt(centre.TimeZoneId), zone, plan?.Id, plan?.ToContent(),
            plan?.MedicationExpiresOn, plan?.CreatedByName, Local(plan?.CreatedAtUtc, zone), agreed);
    }

    /// <summary>Those of the signed-in parent's children whose plan waits for a parent.</summary>
    public async Task<IReadOnlySet<Guid>> AwaitedAsync(CancellationToken cancellationToken = default)
    {
        var awaited = new HashSet<Guid>();
        if (family is null)
        {
            return awaited;
        }
        var links = await family.MyLinksAsync(childId: null, cancellationToken);
        var ids = links.Select(l => l.ChildId).ToList();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var plans = await db.IndividualPlans.AsNoTracking().Where(p => ids.Contains(p.ChildId) && p.EndedAtUtc == null)
            .Select(p => new { p.Id, p.ChildId }).ToListAsync(cancellationToken);
        var agreements = await AgreementsAsync(db, plans.Select(p => p.Id).ToList(), cancellationToken);
        foreach (var plan in plans)
        {
            var today = TodayAt(links.First(l => l.ChildId == plan.ChildId).Child.Centre.TimeZoneId);
            if (IndividualPlanRules.IsAwaited(IndividualPlanRules.Latest(agreements[plan.Id]), today))
            {
                awaited.Add(plan.ChildId);
            }
        }
        return awaited;
    }

    /// <summary>A parent agrees to their child's plan as it is, by typing their name. Null when it is stored; otherwise why not.</summary>
    /// <param name="planId">The plan they read.</param>
    public async Task<string?> AgreeAsync(Guid childId, Guid planId, string? typedName, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link || AlagaClaims.UserIdOf(currentUser.User) is not { } me)
        {
            return Words.Of(NotFound);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CurrentAsync(db, childId, cancellationToken) is not { } plan || plan.Id != planId)
        {
            return Words.Of("The centre changed or ended this plan. Here is what holds now.");
        }
        if (string.IsNullOrWhiteSpace(typedName))
        {
            return Words.Of("Type your full name to sign.");
        }
        if (NameTooLong(typedName) is { } problem)
        {
            return problem;
        }
        var today = TodayAt(link.Child.Centre.TimeZoneId);
        if ((await AgreementsAsync(db, [planId], cancellationToken))[planId].Any(a => a.RecordedBy is null && a.SignedOn == today && a.SignedBy == typedName.Trim()))
        {
            // Sent twice, it is kept once.
            return null;
        }
        db.IndividualPlanAgreements.Add(new IndividualPlanAgreement
        {
            Id = Guid.NewGuid(),
            OrganisationId = plan.OrganisationId,
            PlanId = planId,
            SignedByName = typedName.Trim(),
            SignedByRelationship = string.IsNullOrWhiteSpace(link.Relationship) ? null : Shorten(link.Relationship.Trim(), IndividualPlanAgreement.MaxRelationshipLength),
            SignedOn = today,
            SignedByUserId = me,
            RecordedAtUtc = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(link.Child.CentreId);
        return null;
    }

    /// <summary>The staff member who unlocked the tablet says that they read a plan. Null when it is stored; otherwise why not.</summary>
    /// <param name="centreId">The tablet's centre, which its session was checked for.</param>
    /// <param name="named">Whom the tablet's screen named. Its day may be older than its session, and nobody is recorded under a name they didn't see.</param>
    public async Task<string?> ReadOnTabletAsync(Guid centreId, Guid planId, Guid named, CancellationToken cancellationToken = default)
    {
        if (TabletClaims.StaffMemberIdOf(currentUser.User) is not { } me)
        {
            return Words.Of("This can't be written down here.");
        }
        if (me != named)
        {
            return Words.Of("Someone else unlocked this tablet. Check the name on the button, then press it again.");
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var plan = await db.IndividualPlans.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == planId && p.Child.CentreId == centreId && p.EndedAtUtc == null, cancellationToken);
        if (plan is null)
        {
            return Words.Of("This plan has changed. Read it as it is now.");
        }
        await ReadAsync(db, plan, me, recordedBy: null, cancellationToken);
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>The plans that hold now of a centre's children, for its tablets.</summary>
    internal static async Task<IReadOnlyList<ClassroomPlan>> ForTabletAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var plans = await db.IndividualPlans.AsNoTracking()
            .Where(p => p.Child.CentreId == centreId && p.EndedAtUtc == null)
            .ToListAsync(cancellationToken);
        var ids = plans.Select(p => p.Id).ToList();
        var agreements = await AgreementsAsync(db, ids, cancellationToken);
        var readings = (await db.IndividualPlanReadings.AsNoTracking().Where(r => ids.Contains(r.PlanId))
            .Select(r => new { r.PlanId, r.StaffMemberId }).ToListAsync(cancellationToken)).ToLookup(r => r.PlanId, r => r.StaffMemberId);
        return plans
            .Select(p => new ClassroomPlan(p.Id, p.ChildId, p.ToContent(), p.MedicationExpiresOn, IndividualPlanRules.Latest(agreements[p.Id]), readings[p.Id].ToList()))
            .ToList();
    }

    /// <summary>
    /// What is missing about the plans of a centre's children, by the children's names. The caller has
    /// checked that the person may see them.
    /// </summary>
    internal static async Task<IReadOnlyList<PlanGap>> GapsAsync(AlagaDbContext db, Guid centreId, DateOnly today, CancellationToken cancellationToken)
    {
        var children = await db.Children.AsNoTracking().Include(c => c.HealthAlerts).Include(c => c.Room)
            .Where(c => c.CentreId == centreId && (c.StartDate == null || c.StartDate <= today))
            .ToListAsync(cancellationToken);
        var plans = (await ForTabletAsync(db, centreId, cancellationToken)).ToDictionary(p => p.ChildId);
        var staff = await StaffAsync(db, centreId, today, cancellationToken);
        return children
            .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new PlanGap(c.Id, c.DisplayName, c.Room?.Name, plans.TryGetValue(c.Id, out var plan)
                ? PlanNeeds.Problems(plan, staff.Where(s => !plan.ReadBy.Contains(s.Id)).Select(s => s.FullName).ToList(), today)
                : PlanNeeds.NoPlan(c.HealthAlerts)))
            .Where(g => g.Problems.Count > 0)
            .ToList();
    }

    private async Task<PlanSent> TellAsync(AlagaDbContext db, Child child, PlanNews news, string? linkBase, CancellationToken cancellationToken) =>
        await IndividualPlanEmails.SendAsync(db, email, toFamilies, child, news, linkBase, cancellationToken);

    /// <summary>Stores that somebody read a plan. A second time changes nothing.</summary>
    private async Task ReadAsync(AlagaDbContext db, IndividualPlan plan, Guid staffMemberId, string? recordedBy, CancellationToken cancellationToken)
    {
        if (await db.IndividualPlanReadings.AnyAsync(r => r.PlanId == plan.Id && r.StaffMemberId == staffMemberId, cancellationToken))
        {
            return;
        }
        db.IndividualPlanReadings.Add(new IndividualPlanReading
        {
            Id = Guid.NewGuid(), OrganisationId = plan.OrganisationId, PlanId = plan.Id, StaffMemberId = staffMemberId,
            ReadAtUtc = time.GetUtcNow(), RecordedByName = recordedBy,
        });
        // False when it was stored from somewhere else a moment ago, which is just as good.
        await SavedAsync(db, cancellationToken);
    }

    /// <summary>A child whose plan the signed-in person may write, with the centre; or why they can't.</summary>
    private async Task<(Child? Child, string? Refused)> ManagedAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken)
    {
        var child = await db.Children.AsNoTracking().Include(c => c.Centre).SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return (null, Words.Of(NotFound));
        }
        return ChildrenAccess.CanManage(currentUser.User, child.CentreId) ? (child, null) : (null, Words.Of(NotAllowed));
    }

    /// <summary>A plan that holds now and the signed-in person may change, with its child; or why they can't.</summary>
    private async Task<(IndividualPlan? Plan, Child? Child, string? Refused)> OpenAsync(AlagaDbContext db, Guid planId, CancellationToken cancellationToken)
    {
        var plan = await db.IndividualPlans.SingleOrDefaultAsync(p => p.Id == planId, cancellationToken);
        if (plan is null)
        {
            return (null, null, Words.Of(NotFound));
        }
        var (child, refused) = await ManagedAsync(db, plan.ChildId, cancellationToken);
        return child is null ? (null, null, refused)
            : plan.EndedAtUtc is not null ? (null, null, Words.Of(ChangedMeanwhile))
            : (plan, child, null);
    }

    private static Task<IndividualPlan?> CurrentAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken) =>
        db.IndividualPlans.SingleOrDefaultAsync(p => p.ChildId == childId && p.EndedAtUtc == null, cancellationToken);

    /// <summary>Everyone who works at a centre on a day, by name: its educators, and also its cook and its volunteers.</summary>
    private static async Task<IReadOnlyList<(Guid Id, string FullName)>> StaffAsync(AlagaDbContext db, Guid centreId, DateOnly today, CancellationToken cancellationToken) =>
        (await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == centreId && (s.StartDate == null || s.StartDate <= today) && (s.EndDate == null || s.EndDate >= today))
            .Select(s => new { s.Id, s.FullName })
            .ToListAsync(cancellationToken))
        .OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
        .Select(s => (s.Id, s.FullName))
        .ToList();

    private static async Task<ILookup<Guid, IndividualPlanAgreed>> AgreementsAsync(AlagaDbContext db, IReadOnlyCollection<Guid> planIds, CancellationToken cancellationToken) =>
        (await db.IndividualPlanAgreements.AsNoTracking().Where(a => planIds.Contains(a.PlanId)).ToListAsync(cancellationToken))
        .ToLookup(a => a.PlanId, a => a.ToAgreed());

    private static async Task<ILookup<Guid, IndividualPlanReading>> ReadingsAsync(AlagaDbContext db, IReadOnlyCollection<Guid> planIds, CancellationToken cancellationToken) =>
        (await db.IndividualPlanReadings.AsNoTracking().Include(r => r.StaffMember).Where(r => planIds.Contains(r.PlanId)).ToListAsync(cancellationToken))
        .ToLookup(r => r.PlanId);

    private static PlanReader ToReader(Guid staffId, string fullName, IndividualPlanReading? reading, TimeZoneInfo zone) =>
        new(staffId, fullName, Local(reading?.ReadAtUtc, zone), reading?.RecordedByName);

    private void End(IndividualPlan plan)
    {
        plan.EndedAtUtc = time.GetUtcNow();
        plan.EndedByName = MyName();
    }

    /// <summary>Saves, or says that someone else ended or replaced the plan, or wrote one, since it was read.</summary>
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
        // 2601: SQL Server's duplicate-key error. The plan was replaced, or a first one written, a moment ago.
        catch (DbUpdateException e) when (SqlErrors.NumberOf(e) is 2601)
        {
            return false;
        }
    }

    private DateOnly TodayAt(string timeZoneId) => CentreTime.DayAt(time.GetUtcNow(), timeZoneId);

    private static DateTimeOffset? Local(DateTimeOffset? utc, TimeZoneInfo zone) => utc is { } at ? TimeZoneInfo.ConvertTime(at, zone) : null;

    private string MyName() =>
        AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } name && !string.IsNullOrWhiteSpace(name)
            ? Shorten(name.Trim(), IndividualPlanRules.MaxNameLength)
            : "A director";

    private static string? NameTooLong(string name) =>
        name.Trim().Length > IndividualPlanRules.MaxNameLength ? Words.Of("The name is longer than {0} characters.", IndividualPlanRules.MaxNameLength) : null;

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..length];
}
