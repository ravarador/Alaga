using Alaga.Data.Entities;

namespace Alaga.Ratios;

/// <summary>
/// Where each of the guard's rules comes from in a province: what a finding cites, so a director
/// can look it up. Ontario's are O. Reg. 137/15. Alberta's are Schedule 1 of the Early Learning and
/// Child Care Regulation (Alta. Reg. 143/2008), whose ratio sections differ by program: s. 27 for day
/// care, s. 27.1 for out-of-school care and s. 27.2 for preschool care (read Dec 22, 2026 in a copy
/// current to September 30, 2025; to be compared with the King's Printer's, docs/STATUS.md).
/// </summary>
internal sealed record RatioSources(
    string Ratio, string Reduced, string MixedAges, string Premises, string Supervisor,
    string Volunteers, string Consultants, string InfantsApart = "", string Programs = "",
    string Qualified = "", string OnDutySupervisor = "", string OnDutyFirstAid = "", string UnderEighteen = "", string Alone = "")
{
    private const string AlbertaSchedule = "Alta. Reg. 143/2008, Schedule 1, ";

    private static readonly RatioSources Ontario = new(
        Ratio: "O. Reg. 137/15, s. 8(1) and Schedule 1.",
        Reduced: "O. Reg. 137/15, s. 8(1) and (4).",
        MixedAges: "O. Reg. 137/15, s. 7(2) and s. 8(2) and (3).",
        Premises: "O. Reg. 137/15, s. 8(6).",
        Supervisor: "O. Reg. 137/15, s. 8(5).",
        Volunteers: "O. Reg. 137/15, s. 11.",
        Consultants: "O. Reg. 137/15, s. 10.");

    /// <summary>
    /// Alberta's, for a program. Only a primary staff member counts toward a day care or
    /// out-of-school ratio (s. 1, "primary staff member"); preschool care counts staff members and
    /// parent volunteers (s. 27.2(2)).
    /// </summary>
    private static RatioSources Alberta(CareProgram? program)
    {
        var section = program switch
        {
            CareProgram.OutOfSchoolCare => "s. 27.1",
            CareProgram.PreschoolCare => "s. 27.2",
            _ => "s. 27",
        };
        return new RatioSources(
            Ratio: $"{AlbertaSchedule}{(program == CareProgram.OutOfSchoolCare ? section : section + "(1)")}.",
            Reduced: $"{AlbertaSchedule}s. 27(2).",
            MixedAges: $"{AlbertaSchedule}{(program == CareProgram.PreschoolCare ? "s. 27.2(1)" : "s. 27(3)")}.",
            Premises: $"{AlbertaSchedule}s. 28(1).",
            Supervisor: $"{AlbertaSchedule}s. 27(6) and (7).",
            Volunteers: $"{AlbertaSchedule}s. 1 and {section}.",
            Consultants: $"{AlbertaSchedule}s. 1 and {section}.",
            InfantsApart: $"{AlbertaSchedule}s. 27(4).",
            Programs: $"{AlbertaSchedule}s. 1.",
            Qualified: AlbertaSchedule + program switch
            {
                CareProgram.OutOfSchoolCare => "s. 30.1(a).",
                CareProgram.PreschoolCare => "s. 30.2(1)(a).",
                _ => "s. 30(a).",
            },
            OnDutySupervisor: $"{AlbertaSchedule}s. 26(1) to (4).",
            OnDutyFirstAid: $"{AlbertaSchedule}s. 25(3).",
            UnderEighteen: $"{AlbertaSchedule}s. 25(1.1) and (1.2).",
            Alone: AlbertaSchedule + (program == CareProgram.PreschoolCare ? "ss. 25 and 30.2(2)." : "ss. 25 and 29(2)."));
    }

    /// <param name="ageGroup">The room's age group, or null for a rule about the whole centre.</param>
    public static RatioSources For(string province, AgeGroup? ageGroup = null) =>
        For(province, ageGroup is { } group ? AgeGroups.ProgramOf(group) : null);

    /// <param name="program">The program the rule is about, or null for the whole centre.</param>
    public static RatioSources For(string province, CareProgram? program) =>
        province == Provinces.Alberta ? Alberta(program) : Ontario;
}
