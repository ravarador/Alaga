using System.Security.Cryptography;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Data.Tenancy;
using Alaga.Shared.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Enrollment;

/// <summary>One child waiting, as the centre sees it: their place in their age group, and how to reach the family.</summary>
/// <param name="Program">The kind of care the family wants, or null where it isn't known or the rules have no programs.</param>
public sealed record WaitlistEntry(
    Guid Id, int Position, string ChildName, DateOnly ChildDateOfBirth, DateOnly WantedStartDate, CareDays Days,
    WaitlistPriority Priority, string ParentName, string ParentEmail, string? ParentPhone, string? Notes, DateTimeOffset ReceivedAt,
    CareProgram? Program = null);

/// <summary>
/// The children waiting for one age group, in order. <see cref="AgeGroup"/> is null for children
/// no age group fits on the day they'd start.
/// </summary>
public sealed record WaitlistGroup(AgeGroup? AgeGroup, string Title, IReadOnlyList<WaitlistEntry> Entries);

/// <summary>A child taken off the waitlist, why, by whom and when.</summary>
public sealed record ClosedWaitlistEntry(
    Guid Id, string ChildName, string ParentName, DateTimeOffset ReceivedAt, DateTimeOffset ClosedAt, string Reason, string ClosedBy);

/// <summary>A centre's waitlist: the groups in age order, the children taken off it, and its written policy.</summary>
/// <param name="Programs">The kinds of care the centre's rooms give, for a province whose rules go by program (Alberta); none in Ontario.</param>
public sealed record Waitlist(
    IReadOnlyList<WaitlistGroup> Groups, IReadOnlyList<ClosedWaitlistEntry> Closed, string? Policy, DateOnly Today, string Province,
    IReadOnlyList<CareProgram> Programs);

/// <summary>
/// What the family's link shows: the centre, the start date they asked for, and the child's place.
/// No name: the link goes to whatever address the form was given, so it shows nothing typed on the
/// form but dates and the kind of care asked for. <see cref="Position"/> is null when the child is
/// no longer on the waitlist.
/// </summary>
/// <param name="Program">The kind of care asked for, at a centre that gives more than one; otherwise null.</param>
public sealed record WaitlistPosition(
    string CentreName, DateOnly WantedStartDate, string GroupTitle, int? Position, int Waiting, string? Policy, CareProgram? Program = null);

/// <summary>
/// How Alaga orders a centre's waitlist (Milestone 2.5, task 2). O. Reg. 137/15, s. 75.1(2)(a)
/// requires the centre's written policy to explain how it decides the order of offers; these are
/// the rules the screens apply, and the centre's policy should say the same:
/// <list type="number">
/// <item>Each child waits in one age group: the first group, in the regulation's order, that covers
/// their age in whole months on the day they'd start, from the ratio rules in force for the
/// centre's province that day (in Ontario, Schedule 1). A child not born yet counts as 0 months.
/// Where a province's rules go by program, as Alberta's do, only the programs the centre's rooms
/// run count (<see cref="RulesAt"/>), and the family says which of them they want: a child of five
/// can be in daycare, out-of-school care or preschool care.</item>
/// <item>Within a group, children the centre gave a priority (a sibling, a staff member's child, or
/// another reason its policy names) go first, then everyone by when they asked.</item>
/// </list>
/// Source: O. Reg. 137/15, s. 75.1, added by O. Reg. 274/16 (e-Laws, read Dec 5, 2026).
/// </summary>
public static class WaitlistRules
{
    /// <summary>
    /// Whether the province has a centre write its waitlist policy down: Ontario does (O. Reg. 137/15,
    /// s. 75.1(2)). No rule on waitlists was found in Alberta's Child Care Licensing Handbook (September
    /// 2025), so there the policy is the centre's choice.
    /// </summary>
    public static bool NeedsPolicy(string province) => province == Provinces.Ontario;

    /// <summary>What the policy is for, above the box it is written in.</summary>
    public static string PolicyHint(string province) => NeedsPolicy(province)
        ? Words.Of("Ontario requires a written policy that explains how you decide the order of offers from your waitlist, and lets families see their child's place while keeping everyone's details private (O. Reg. 137/15, s. 75.1(2)). Families see this text on the inquiry form and on their waitlist link. Say whether siblings or staff members' children go first, and that being on the waitlist costs nothing.")
        : Words.Of("Explain how you decide the order of offers from your waitlist, such as whether siblings or staff members' children go first. Families see this text on the inquiry form and on their waitlist link.");

    /// <summary>The age group a child waits in, or null when none covers them on <paramref name="start"/>.</summary>
    /// <param name="wanted">
    /// The kind of care the family wants. When it has no group for a child of that age, or isn't
    /// known, the first group that covers them is used, so no child drops off the list.
    /// </param>
    public static AgeGroup? AgeGroupFor(IEnumerable<RatioRule> rules, DateOnly born, DateOnly start, CareProgram? wanted = null)
    {
        var groups = AgeGroupsCovering(rules, born, start);
        var inWanted = groups.FindIndex(g => wanted is not null && AgeGroups.ProgramOf(g) == wanted);
        return groups.Count == 0 ? null : groups[Math.Max(inWanted, 0)];
    }

    /// <summary>Every age group that covers a child on <paramref name="start"/>, in the regulation's order.</summary>
    private static List<AgeGroup> AgeGroupsCovering(IEnumerable<RatioRule> rules, DateOnly born, DateOnly start)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var months = ClassroomState.AgeInMonths(born, start);
        return rules
            .Where(r => r.RulePack.EffectiveFrom <= start && (r.RulePack.EffectiveTo is null || r.RulePack.EffectiveTo >= start))
            .GroupBy(r => r.AgeGroup)
            .Select(g => g.OrderByDescending(r => r.RulePack.EffectiveFrom).First())
            .Where(r => r.MinAgeMonths <= months && months < r.MaxAgeMonths)
            .Select(r => r.AgeGroup)
            .Order()
            .ToList();
    }

    /// <summary>
    /// Whether a family should choose another kind of care: the one they chose takes no child of
    /// that age on the day they'd start, and another the centre gives does.
    /// </summary>
    public static bool AnotherProgramFits(IEnumerable<RatioRule> rules, CareProgram chosen, DateOnly born, DateOnly start)
    {
        var programs = AgeGroupsCovering(rules, born, start).Select(AgeGroups.ProgramOf).ToList();
        return programs.Count > 0 && !programs.Contains(chosen);
    }

    /// <summary>The kinds of care in a centre's rules (<see cref="RulesAt"/>), in the regulation's order; none in Ontario.</summary>
    public static IReadOnlyList<CareProgram> ProgramsIn(IEnumerable<RatioRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return [.. rules.Select(r => AgeGroups.ProgramOf(r.AgeGroup)).OfType<CareProgram>().Distinct().Order()];
    }

    /// <summary>
    /// What a kind of care is, for a family choosing one, in the words of Alberta's Child Care
    /// Licensing Handbook (September 2025), "Daycare", "Out-of-school care", "Preschool care" and
    /// "Preschool child".
    /// </summary>
    public static string Describe(CareProgram program) => program switch
    {
        CareProgram.DayCare => Words.Of("4 or more hours in a row each day, for children who haven't started Grade 1."),
        CareProgram.OutOfSchoolCare => Words.Of("Before and after school, at lunch and when schools are closed, for children in kindergarten or school."),
        CareProgram.PreschoolCare => Words.Of("Less than 4 hours a day, for children from 19 months who haven't started Grade 1."),
        _ => throw new ArgumentOutOfRangeException(nameof(program), program, null),
    };

    /// <summary>
    /// The rules that place children at a centre: its province's, without those of programs none of
    /// its rooms run, so a daycare's waitlist has no out-of-school care group. A centre with no
    /// rooms yet counts as a daycare. Ontario's rules have no programs, so all of them apply.
    /// </summary>
    /// <param name="rooms">The age groups of the centre's rooms.</param>
    public static List<RatioRule> RulesAt(IEnumerable<RatioRule> provinceRules, IEnumerable<AgeGroup> rooms)
    {
        ArgumentNullException.ThrowIfNull(provinceRules);
        ArgumentNullException.ThrowIfNull(rooms);
        var programs = rooms.Select(AgeGroups.ProgramOf).OfType<CareProgram>().ToHashSet();
        if (programs.Count == 0)
        {
            programs.Add(CareProgram.DayCare);
        }
        return [.. provinceRules.Where(r => AgeGroups.ProgramOf(r.AgeGroup) is not { } program || programs.Contains(program))];
    }

    /// <summary>Children in waitlist order: a priority first, then by when they asked.</summary>
    public static IEnumerable<Inquiry> InOrder(IEnumerable<Inquiry> waiting) =>
        waiting
            .OrderBy(i => i.Priority == WaitlistPriority.None ? 1 : 0)
            .ThenBy(i => i.ReceivedAtUtc)
            .ThenBy(i => i.Id);

    /// <summary>A group's heading: "Toddler", or "No age group" for a child none covers.</summary>
    public static string Title(AgeGroup? ageGroup)
    {
        if (ageGroup is not { } group)
        {
            return Words.Of("No age group");
        }
        return AgeGroupNames.Title(group);
    }

    /// <summary>
    /// The heading at a centre with several kinds of care: "Daycare: 4 years and older". The names
    /// of the other programs' groups already say which they are.
    /// </summary>
    public static string TitleWithProgram(AgeGroup? ageGroup) =>
        ageGroup is { } group && AgeGroups.ProgramOf(group) == CareProgram.DayCare
            ? Words.Of("{0}: {1}", AgeGroupNames.Program(CareProgram.DayCare), AgeGroupNames.Describe(group))
            : Title(ageGroup);

    /// <summary>The priority as the centre reads it.</summary>
    public static string Describe(WaitlistPriority priority) => priority switch
    {
        WaitlistPriority.None => Words.Of("[waitlist priority] None"),
        WaitlistPriority.Sibling => Words.Of("Sibling at the centre"),
        WaitlistPriority.StaffChild => Words.Of("Staff member's child"),
        WaitlistPriority.Other => Words.Of("Other, as the policy says"),
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, null),
    };
}

/// <summary>
/// The family's private link to their child's place on the waitlist (s. 75.1(2)(b): families can
/// see their child's position without seeing anyone else's details). The link holds a random
/// secret; only its SHA-256 is kept, so the database alone can't make a link.
/// </summary>
public static class WaitlistLinks
{
    public const int SecretBytes = 32;

    /// <summary>A new secret for the link, and the hash to keep.</summary>
    public static (string Token, byte[] Hash) Create()
    {
        var secret = RandomNumberGenerator.GetBytes(SecretBytes);
        return (Convert.ToBase64String(secret).TrimEnd('=').Replace('+', '-').Replace('/', '_'), SHA256.HashData(secret));
    }

    /// <summary>The hash for a link's token, or null when the token isn't one of ours.</summary>
    public static byte[]? HashOf(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length != 43 || token.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        {
            return null;
        }
        try
        {
            var secret = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=");
            return secret.Length == SecretBytes ? SHA256.HashData(secret) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string Path(string token) => $"/waitlist/{token}";

    public static string Build(string baseUri, string token)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        return baseUri.TrimEnd('/') + Path(token);
    }
}

/// <summary>
/// A centre's ranked waitlist (Milestone 2.5, task 2). Every inquiry still open is a child waiting;
/// the centre's managers (<see cref="SetupAccess.CanManageEnrollment"/>) see the list by age group,
/// give a child a priority, take a child off with a reason (and put them back), and write the
/// centre's waitlist policy, which families see on the inquiry form and on their link. Waiting
/// costs nothing: s. 75.1(1) forbids a fee or deposit for the waitlist, and Alaga has none.
/// Every change is audited under the signed-in person.
/// </summary>
public sealed class WaitlistService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    DbContextOptions<AlagaDbContext> options,
    CurrentUser currentUser,
    TimeProvider time)
{
    public const string NotAllowed = "You can't change this centre's waitlist.";

    public const string NotFound = "That child isn't on this centre's list any more. Reload the page.";

    /// <summary>A centre's waitlist, with positions counted within each age group.</summary>
    public async Task<Waitlist> LoadAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        Require(centreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return new Waitlist([], [], null, DateOnly.MinValue, "", []);
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var inquiries = await db.Inquiries.AsNoTracking().Where(i => i.CentreId == centreId).ToListAsync(cancellationToken);
        var rules = await RulesAsync(db, centre, cancellationToken);
        var programs = WaitlistRules.ProgramsIn(rules);

        var groups = Grouped(inquiries.Where(i => i.ClosedAtUtc is null), rules)
            .Select(g => new WaitlistGroup(
                g.AgeGroup, programs.Count > 1 ? WaitlistRules.TitleWithProgram(g.AgeGroup) : WaitlistRules.Title(g.AgeGroup),
                g.Children.Select((i, n) => new WaitlistEntry(
                    i.Id, n + 1, $"{i.ChildFirstName} {i.ChildLastName}", i.ChildDateOfBirth, i.WantedStartDate, i.Days, i.Priority,
                    i.ParentName, i.ParentEmail, i.ParentPhone, i.Notes, TimeZoneInfo.ConvertTime(i.ReceivedAtUtc, zone), i.Program)).ToList()))
            .ToList();
        var closed = inquiries
            .Where(i => i.ClosedAtUtc is not null)
            .OrderByDescending(i => i.ClosedAtUtc)
            .Select(i => new ClosedWaitlistEntry(
                i.Id, $"{i.ChildFirstName} {i.ChildLastName}", i.ParentName, TimeZoneInfo.ConvertTime(i.ReceivedAtUtc, zone),
                TimeZoneInfo.ConvertTime(i.ClosedAtUtc!.Value, zone), i.ClosedReason!, i.ClosedByName!))
            .ToList();
        return new Waitlist(groups, closed, centre.WaitlistPolicy,
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime), centre.Province, programs);
    }

    /// <summary>Gives a waiting child a priority, or takes it away with <see cref="WaitlistPriority.None"/>.</summary>
    public async Task<string?> SetPriorityAsync(Guid inquiryId, WaitlistPriority priority, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(priority))
        {
            return Words.Of("Choose a priority from the list.");
        }
        return await ChangeAsync(inquiryId, i =>
        {
            if (i.ClosedAtUtc is not null)
            {
                return Words.Of(NotFound);
            }
            i.Priority = priority;
            return null;
        }, cancellationToken);
    }

    /// <summary>
    /// Changes the kind of care a waiting child is for, when the family chose the wrong one or changed
    /// their mind: one the centre's rooms give. The child then waits in that program's age group, in
    /// the place their inquiry's date gives them.
    /// </summary>
    public async Task<string?> SetProgramAsync(Guid inquiryId, CareProgram program, CancellationToken cancellationToken = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var centre = await db.Inquiries.AsNoTracking().Where(i => i.Id == inquiryId).Select(i => i.Centre).SingleOrDefaultAsync(cancellationToken);
            if (centre is not null && !WaitlistRules.ProgramsIn(await RulesAsync(db, centre, cancellationToken)).Contains(program))
            {
                return Words.Of("Choose a kind of care from the list.");
            }
        }
        return await ChangeAsync(inquiryId, i =>
        {
            if (i.ClosedAtUtc is not null)
            {
                return Words.Of(NotFound);
            }
            i.Program = program;
            return null;
        }, cancellationToken);
    }

    /// <summary>Takes a child off the waitlist, for example once the family no longer needs care.</summary>
    public async Task<string?> CloseAsync(Guid inquiryId, string? reason, CancellationToken cancellationToken = default)
    {
        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return Words.Of("Say why the child is coming off the waitlist.");
        }
        if (trimmed.Length > Inquiry.MaxReasonLength)
        {
            return Words.Of("The reason can be at most {0} characters.", Inquiry.MaxReasonLength);
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = name.Length > 200 ? name[..200] : name;
        return await ChangeAsync(inquiryId, i =>
        {
            if (i.ClosedAtUtc is not null)
            {
                return Words.Of("That child is already off the waitlist.");
            }
            i.ClosedAtUtc = time.GetUtcNow();
            i.ClosedReason = trimmed;
            i.ClosedByName = name.Length > 0 ? name : "The centre";
            return null;
        }, cancellationToken);
    }

    public const string AcceptedPlace = "That child accepted a place, so they can't go back on the waitlist.";

    /// <summary>
    /// Puts a child back on the waitlist in the place their inquiry's date gives them, unless they
    /// accepted a place (task 3).
    /// </summary>
    public async Task<string?> ReopenAsync(Guid inquiryId, CancellationToken cancellationToken = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            if (await db.PlaceOffers.AnyAsync(o => o.InquiryId == inquiryId && o.Answer == OfferAnswer.Accepted, cancellationToken))
            {
                return Words.Of(AcceptedPlace);
            }
        }
        return await ChangeAsync(inquiryId, i =>
        {
            if (i.ClosedAtUtc is null)
            {
                return Words.Of("That child is already on the waitlist.");
            }
            i.ClosedAtUtc = null;
            i.ClosedReason = null;
            i.ClosedByName = null;
            return null;
        }, cancellationToken);
    }

    /// <summary>Saves the centre's written waitlist policy; blank removes it.</summary>
    public async Task<string?> SavePolicyAsync(Guid centreId, string? policy, CancellationToken cancellationToken = default)
    {
        Require(centreId);
        var trimmed = string.IsNullOrWhiteSpace(policy) ? null : policy.Trim();
        if (trimmed is { Length: > Centre.MaxWaitlistPolicyLength })
        {
            return Words.Of("The policy can be at most {0} characters.", Centre.MaxWaitlistPolicyLength);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return Words.Of(NotAllowed);
        }
        centre.WaitlistPolicy = trimmed;
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// What a family's link shows, or null when the link isn't one of ours. Signed out: the link
    /// itself is the family's key, so this reads across organisations and shows only their child.
    /// </summary>
    public async Task<WaitlistPosition?> PositionAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (WaitlistLinks.HashOf(token) is not { } hash)
        {
            return null;
        }
        await using var db = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time);
        var inquiry = await db.Inquiries.AsNoTracking().Include(i => i.Centre)
            .SingleOrDefaultAsync(i => i.PositionLinkHash == hash, cancellationToken);
        if (inquiry is null)
        {
            return null;
        }
        var rules = await RulesAsync(db, inquiry.Centre, cancellationToken);
        var ageGroup = WaitlistRules.AgeGroupFor(rules, inquiry.ChildDateOfBirth, inquiry.WantedStartDate, inquiry.Program);
        var waiting = await db.Inquiries.AsNoTracking()
            .Where(i => i.CentreId == inquiry.CentreId && i.ClosedAtUtc == null)
            .ToListAsync(cancellationToken);
        var group = Grouped(waiting, rules).FirstOrDefault(g => g.AgeGroup == ageGroup).Children ?? [];
        var index = group.FindIndex(i => i.Id == inquiry.Id);
        return new WaitlistPosition(
            inquiry.Centre.Name, inquiry.WantedStartDate, WaitlistRules.Title(ageGroup),
            index < 0 ? null : index + 1, group.Count, inquiry.Centre.WaitlistPolicy,
            WaitlistRules.ProgramsIn(rules).Count > 1 ? inquiry.Program : null);
    }

    private async Task<string?> ChangeAsync(Guid inquiryId, Func<Inquiry, string?> change, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var inquiry = await db.Inquiries.SingleOrDefaultAsync(i => i.Id == inquiryId, cancellationToken);
        if (inquiry is null)
        {
            return Words.Of(NotFound);
        }
        if (!SetupAccess.CanManageEnrollment(currentUser.User, inquiry.CentreId))
        {
            return Words.Of(NotAllowed);
        }
        if (change(inquiry) is { } problem)
        {
            return problem;
        }
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    private void Require(Guid centreId)
    {
        if (!SetupAccess.CanManageEnrollment(currentUser.User, centreId))
        {
            throw new InvalidOperationException(NotAllowed);
        }
    }

    /// <summary>The rules that place children at a centre: <see cref="WaitlistRules.RulesAt"/>, with the rooms it has now.</summary>
    internal static async Task<List<RatioRule>> RulesAsync(AlagaDbContext db, Centre centre, CancellationToken cancellationToken)
    {
        var rules = await db.RatioRules.AsNoTracking().Include(r => r.RulePack)
            .Where(r => r.RulePack.Province == centre.Province)
            .ToListAsync(cancellationToken);
        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.CentreId == centre.Id)
            .Select(r => r.AgeGroup).Distinct()
            .ToListAsync(cancellationToken);
        return WaitlistRules.RulesAt(rules, rooms);
    }

    /// <summary>Waiting children by age group, in age-group order (none fits last), each group in waitlist order.</summary>
    private static List<(AgeGroup? AgeGroup, List<Inquiry> Children)> Grouped(IEnumerable<Inquiry> waiting, IReadOnlyList<RatioRule> rules) =>
        waiting
            .GroupBy(i => WaitlistRules.AgeGroupFor(rules, i.ChildDateOfBirth, i.WantedStartDate, i.Program))
            .OrderBy(g => g.Key is null ? 1 : 0)
            .ThenBy(g => g.Key)
            .Select(g => (g.Key, WaitlistRules.InOrder(g).ToList()))
            .ToList();
}
