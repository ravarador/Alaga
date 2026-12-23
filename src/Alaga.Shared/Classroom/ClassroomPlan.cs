using Alaga.Ratios;

namespace Alaga.Shared.Classroom;

/// <summary>A child's individualized plan as a classroom tablet knows it (gaps in the plan, task 6).</summary>
/// <param name="MedicationExpiresOn">The last day the medication at the centre is good for, or null.</param>
/// <param name="Agreed">The parent's agreement that counts, or null when nobody agreed yet: staff follow the plan either way.</param>
/// <param name="ReadBy">The staff members who read it as it is now.</param>
public sealed record ClassroomPlan(
    Guid Id, Guid ChildId, IndividualPlanContent Content, DateOnly? MedicationExpiresOn, IndividualPlanAgreed? Agreed, IReadOnlyList<Guid> ReadBy);
