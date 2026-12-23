using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Setup;

/// <summary>
/// What the setup pages say about a province's rules (Alberta plan, task 5). A sentence that rests on
/// Ontario's rules is for Ontario's centres. Elsewhere the page says what the field does and names no
/// rule, unless Alaga has read that province's.
/// </summary>
public static class ProvinceTexts
{
    /// <summary>What the first centre's form is for. Only Ontario's ratios follow the opening hours (O. Reg. 137/15, s. 8(4)).</summary>
    /// <param name="province">The province chosen, or empty when none is yet.</param>
    public static string FirstCentre(string province) => province == Provinces.Ontario
        ? Words.Of("Its name, time zone and opening hours. Reduced ratios at arrival and departure follow the hours.")
        : Words.Of("Its name, province, time zone and opening hours.");

    public static string OpeningHours(string province) => province == Provinces.Ontario
        ? Words.Of("The same hours every day the centre is open. Reduced ratios at arrival and departure follow them.")
        : Words.Of("The same hours every day the centre is open.");

    /// <summary>
    /// The province's rule on checking sleeping children, or null when Alaga knows of none. Ontario:
    /// O. Reg. 137/15, s. 33.1(2)(a) and (c)(vi), read on e-Laws on Dec 5, 2026: staff periodically
    /// check each sleeping child in a licensed infant or toddler age group, as often as the centre's
    /// written sleep policy says. Alberta's Child Care Licensing Handbook (September 2025) has none.
    /// </summary>
    public static string? SleepChecks(string province) => province == Provinces.Ontario
        ? Words.Of("Ontario requires checks of each sleeping child in infant and toddler groups, as often as your sleep policy says (O. Reg. 137/15, s. 33.1).")
        : null;

    /// <summary>
    /// The documents pages name what a centre publishes. Ontario's have a program statement beside
    /// the parent handbook (O. Reg. 137/15, s. 45 and 46).
    /// </summary>
    public static string NoDocuments(string province, string centreName) => province == Provinces.Ontario
        ? Words.Of("{0} hasn't published a parent handbook or program statement yet.", centreName)
        : Words.Of("{0} hasn't published any documents yet.", centreName);

    public static string ChangedDocument(string province) => province == Provinces.Ontario
        ? Words.Of("Publishing a changed handbook or program statement makes a new version, and families sign again.")
        : Words.Of("Publishing a changed document makes a new version, and families sign again.");

    /// <param name="provinces">The provinces of the centres the family's children go to.</param>
    public static string NoFamilyDocuments(IEnumerable<string> provinces) => provinces.Contains(Provinces.Ontario)
        ? Words.Of("The centre hasn't published a parent handbook or program statement here yet.")
        : Words.Of("The centre hasn't published any documents here yet.");

    /// <summary>What is behind the "Documents" link on the family's page.</summary>
    /// <param name="provinces">The provinces of the centres the family's children go to.</param>
    public static string FamilyDocuments(IEnumerable<string> provinces) => provinces.Contains(Provinces.Ontario)
        ? Words.Of("the parent handbook and program statement to read and sign.")
        : Words.Of("what the centre asks you to read and sign.");

    /// <summary>
    /// What the outings page says about consent, with the province's rule when there is one. The sources
    /// are in <see cref="Alaga.Ratios.OutingRules"/>.
    /// </summary>
    public static string Outings(string province) => province switch
    {
        Provinces.Alberta => Words.Of("Alberta lets a child go on an outing only when a parent was told about it, agreed in writing before, and hasn't taken that back (Alta. Reg. 143/2008, Schedule 1, s. 4). For a place you go to regularly, one consent is good for a year."),
        Provinces.Ontario => Words.Of("Ontario's regulation asks for no consent to an outing, but your parent handbook has to say what you do away from the centre (O. Reg. 137/15, s. 45). Alaga asks each family, and a child whose family hasn't said yes stays at the centre."),
        _ => Words.Of("Alaga asks each family, and a child whose family hasn't said yes stays at the centre."),
    };

    /// <summary>
    /// What a province asks about a centre's closed days, or null when Alaga knows of nothing. The sources
    /// are in <see cref="Alaga.Ratios.CalendarRules"/>.
    /// </summary>
    public static string? ClosedDays(string province) => province switch
    {
        Provinces.Ontario => Words.Of("Ontario asks that your parent handbook names the holidays you observe (O. Reg. 137/15, s. 45)."),
        Provinces.Alberta => Words.Of("Alberta gives the monthly advance on the Affordability Grant only when the centre has no planned closure that month (Funding Guide, June 2026)."),
        _ => null,
    };

    /// <summary>
    /// What else a closing nobody saw coming can ask for, or null. Alberta: an "unexpected program closure"
    /// must be reported (Child Care Licensing Handbook, September 2025). Ontario: an unplanned disruption that
    /// puts children at risk is a serious occurrence (<see cref="Alaga.Web.Safety.SeriousOccurrenceRules"/>).
    /// </summary>
    public static string? UnplannedClosing(string province) => province switch
    {
        Provinces.Ontario => Words.Of("If it put the children at risk, it is a serious occurrence too: report it under Safety."),
        Provinces.Alberta => Words.Of("In Alberta an unexpected closure is a reportable incident: record it under Safety as well."),
        _ => null,
    };

    /// <summary>
    /// Why a child has an individualized plan, with the province's rule when there is one. The sources are in
    /// <see cref="Alaga.Ratios.IndividualPlanRules"/>.
    /// </summary>
    public static string IndividualPlans(string province) => province switch
    {
        Provinces.Ontario => Words.Of("Ontario asks for a plan for each child with an anaphylactic allergy or a medical need. It is made with a parent, and with a health professional if the parent wants one consulted (O. Reg. 137/15, s. 39 and 39.1)."),
        Provinces.Alberta => Words.Of("Alberta asks for a plan the parent agreed on when medication, such as an EpiPen, has to be at hand to prevent a medical emergency: staff and the child can reach it, and other children can't (Alta. Reg. 143/2008, Schedule 1, s. 10)."),
        _ => Words.Of("A plan is for a child with a severe allergy or a medical need: what staff watch for, and what they do."),
    };

    /// <summary>
    /// On the Inspection page, which of the checks of the plans are the province's and which are Alaga's own.
    /// The sources are in <see cref="Alaga.Ratios.IndividualPlanRules"/>.
    /// </summary>
    public static string IndividualPlanChecks(string province) => province switch
    {
        Provinces.Ontario => Words.Of("As of today, whatever the period. Ontario asks for the plans (O. Reg. 137/15, s. 39 and 39.1), and its licensing manual recommends a record of who read them. That a parent agreed in the last year is Alaga's own check."),
        Provinces.Alberta => Words.Of("As of today, whatever the period. Alberta asks for a plan the parent agreed on when medication has to be at hand to prevent a medical emergency (Alta. Reg. 143/2008, Schedule 1, s. 10). The other checks are Alaga's own."),
        _ => Words.Of("As of today, whatever the period. These checks are Alaga's own."),
    };

    /// <summary>
    /// The province's rule on putting the menu up, or null when Alaga knows of none. Ontario: O. Reg. 137/15,
    /// s. 43(1), read on ontario.ca on December 23, 2026, and the licensing manual, part 6, on every copy.
    /// Alberta: the Child Care Licensing Handbook for facility-based programs (September 2025), which lists
    /// what a program has to put up in a clearly visible and prominent place.
    /// </summary>
    public static string? PostedMenus(string province) => province switch
    {
        Provinces.Ontario => Words.Of("Ontario asks for the menus of this week and the next on the wall, with each substitution noted on every copy (O. Reg. 137/15, s. 43(1))."),
        Provinces.Alberta => Words.Of("Alberta's licensing handbook asks for the menu of the meals and snacks you provide, in a clearly visible place."),
        _ => null,
    };

    /// <summary>
    /// The province's rule on parents' issues and concerns, or null when Alaga knows of none. The sources are
    /// in <see cref="Alaga.Ratios.ParentConcernRules"/>.
    /// </summary>
    public static string? ParentConcerns(string province) => province == Provinces.Ontario
        ? Words.Of("Ontario asks for a written policy on parents' concerns, which says when they get a first answer, with a copy in your parent handbook (O. Reg. 137/15, s. 45 and 45.1). It asks for no log: this one shows that you do what your policy says.")
        : null;

    /// <summary>Under the concerns on the Inspection page that nobody answered in time.</summary>
    public static string LateConcerns(string province) => province == Provinces.Ontario
        ? Words.Of("As of today, whatever the period. Your own policy says when parents get a first answer (O. Reg. 137/15, s. 45.1).")
        : Words.Of("As of today, whatever the period. Your own policy says when parents get a first answer.");

    /// <summary>
    /// Whom a parent calls when a child may be harmed, rather than wait for the centre's answer. Ontario: the
    /// children's aid society where the child lives, or the police when it is urgent (ontario.ca, "Report child
    /// abuse and neglect"). Alberta: the Child Intervention Provincial Intake Line, day and night (alberta.ca,
    /// "Report child abuse"). Both read on December 23, 2026.
    /// </summary>
    public static string ChildAtRisk(string province) => province switch
    {
        Provinces.Ontario => Words.Of("If you think a child is being harmed or neglected, don't wait for an answer here: call the children's aid society where the child lives, or 911 if a child is in danger now."),
        Provinces.Alberta => Words.Of("If you think a child is being harmed or neglected, don't wait for an answer here: call Alberta's child intervention line, 1-800-638-0715, at any hour, or 911 if a child is in danger now."),
        _ => Words.Of("If you think a child is being harmed or neglected, don't wait for an answer here: call your province's child protection services, or 911 if a child is in danger now."),
    };

    /// <summary>
    /// The same for whoever runs the centre, who also reports it to the ministry: in Ontario abuse, neglect or
    /// an allegation of either is a serious occurrence (O. Reg. 137/15, s. 1(1)), in Alberta a reportable
    /// incident (<see cref="Alaga.Web.Safety.ReportableIncidentRules"/>).
    /// </summary>
    public static string ConcernOfHarm(string province) => province switch
    {
        Provinces.Ontario => Words.Of("When a parent says that a child may have been harmed or neglected, call the children's aid society right away, as everyone in Ontario must, and start a serious occurrence."),
        Provinces.Alberta => Words.Of("When a parent says that a child may have been harmed or neglected, call Alberta's child intervention line right away, 1-800-638-0715, as the law asks of everyone, and start an incident to report."),
        _ => Words.Of("When a parent says that a child may have been harmed or neglected, call your province's child protection services right away."),
    };

    /// <summary>What a room's sleep checks do on the classroom tablet, with the province's rule when there is one.</summary>
    public static string RoomSleepChecks(string province) => province == Provinces.Ontario
        ? Words.Of("While a child in this room naps, the classroom tablet asks for a check when one is due, and shows a late one. Ontario requires checks of each sleeping child in infant and toddler groups, as often as your sleep policy says (O. Reg. 137/15, s. 33.1).")
        : Words.Of("While a child in this room naps, the classroom tablet asks for a check when one is due, and shows a late one.");
}
