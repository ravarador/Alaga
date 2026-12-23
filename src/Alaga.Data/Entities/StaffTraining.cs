using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// What a centre says about one of the policies and procedures its staff are trained on (gaps in the
/// plan, task 1): the day it last changed, from which day training counts, how often it is repeated, or
/// that the centre has no such policy. Rows are never changed or deleted: what the centre says next is a
/// new row, and for each policy the latest one stands. Alaga keeps no copy of the policy itself.
/// </summary>
public class CentrePolicy : ITenantOwned
{
    public const int MaxKeyLength = 40;

    public const int MaxTitleLength = 120;

    public const int MaxNoteLength = 300;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>Which policy it is: one on the province's list (<c>TrainingRules</c>), or one the centre added, with a key of its own.</summary>
    public string PolicyKey { get; set; } = "";

    /// <summary>The name of a policy the centre added, or null for one on the province's list, whose name Alaga knows in both languages.</summary>
    public string? Title { get; set; }

    /// <summary>False when the centre has no such policy, for example one about a waiting list it doesn't keep.</summary>
    public bool IsUsed { get; set; }

    /// <summary>The day the centre last changed the policy, if it said so.</summary>
    public DateOnly? ChangedOn { get; set; }

    /// <summary>
    /// Training before this day no longer counts: the day of the last change that staff had to be trained
    /// on. Null when all training counts.
    /// </summary>
    public DateOnly? TrainedSince { get; set; }

    /// <summary>After how many months the centre repeats the training, or null when only a change asks for it again.</summary>
    public int? RepeatMonths { get; set; }

    /// <summary>What changed, or why the centre has no such policy.</summary>
    public string? Note { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public string RecordedByName { get; set; } = "";
}

/// <summary>
/// A time a centre trained some of its staff on some of its policies, such as a staff meeting or a new
/// person's orientation (gaps in the plan, task 1). Everyone in it (<see cref="StaffTrainingPerson"/>) was
/// trained on every policy in it. Never changed or deleted; one recorded by mistake is taken back once.
/// </summary>
/// <remarks>
/// From January 1, 2027, an Ontario licensee's staff training policies "must provide for training in
/// respect of each policy and procedure" it has to have under the regulation (O. Reg. 137/15, s. 58(1.1),
/// added by O. Reg. 197/26, s. 16; read on ontario.ca on December 23, 2026). The regulation doesn't say how
/// often, and asks for no record of who was trained: this is the centre's own evidence.
/// </remarks>
public class StaffTraining : ITenantOwned
{
    /// <summary>Room for every policy on a province's list and some fifty of the centre's own.</summary>
    public const int MaxPoliciesLength = 3000;

    public const int MaxHowLength = 200;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The day of the training, local to the centre.</summary>
    public DateOnly HeldOn { get; set; }

    /// <summary>How it was done, for example "Staff meeting, read and discussed".</summary>
    public string? How { get; set; }

    /// <summary>The keys of the policies it covered, with a space between them.</summary>
    public string Policies { get; set; } = "";

    public DateTimeOffset RecordedAtUtc { get; set; }

    public string RecordedByName { get; set; } = "";

    public DateTimeOffset? TakenBackAtUtc { get; set; }

    public string? TakenBackByName { get; set; }

    /// <summary>The policies in a row's <see cref="Policies"/>.</summary>
    public static IReadOnlyList<string> KeysIn(string policies) => policies.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Someone who was trained in a <see cref="StaffTraining"/>. Never changed or deleted.</summary>
public class StaffTrainingPerson : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    /// <summary>The training's centre, which someone may have left since for another one.</summary>
    public Guid CentreId { get; set; }

    public Guid TrainingId { get; set; }

    public Guid StaffMemberId { get; set; }
}
