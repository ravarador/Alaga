using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Printing;

namespace Alaga.Web.IndividualPlans;

/// <summary>
/// A child's individualized plan on paper (gaps in the plan, task 6), to keep with the medication and for
/// an inspector: what it says, who agreed to it, and who read it, with a place for the parent to sign while
/// nobody agreed to it as it is.
/// </summary>
public static class IndividualPlanPdfMaker
{
    /// <summary>The readers' columns: who, and when.</summary>
    private static readonly float[] Columns = [200, 304];

    public static byte[] Make(ChildPlans child, PlanView plan, DateTimeOffset madeAtUtc) =>
        Paper.Draw(Pages(child, plan, madeAtUtc), Words.Of("Individualized plan: {0}", child.ChildName), child.CentreName, madeAtUtc);

    public static IReadOnlyList<PaperPage> Pages(ChildPlans child, PlanView plan, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(plan);
        var paper = new Paper();
        paper.Add(Look.Title, Words.Of("Individualized plan: {0}", child.ChildName));
        paper.Add(Look.Text, Words.Of("{0}. Born {1}.", child.CentreName, Dates.Format(child.DateOfBirth, "MMMM d, yyyy")));
        paper.Add(Look.Strong, IndividualPlanWords.For(plan.Content));
        paper.Space(8);
        paper.AddParts(IndividualPlanWords.Parts(plan.Content, plan.MedicationExpiresOn), headings: 150);
        paper.Add(Look.Small, Words.Of("Written by {0} on {1}.", plan.WrittenBy, Dates.Format(plan.WrittenAt, "MMMM d, yyyy 'at' h:mm tt")));
        paper.Space(8);
        if (IndividualPlanRules.IsAgreed(plan.Agreed, child.Today))
        {
            paper.Add(Look.Heading, Words.Of("The parent"));
            paper.Add(Look.Text, IndividualPlanWords.Standing(plan.Agreed, child.Today));
        }
        else
        {
            paper.Add(Look.Heading, Words.Of("For the parent to sign"));
            paper.Add(Look.Text, IndividualPlanWords.Statement(child.GoesBy, plan.Content.Medication is not null));
            paper.AddBlanks(Words.Of("Name of the parent or guardian"), Words.Of("Signature"), Words.Of("Date"));
        }
        paper.Space(12);
        paper.Add(Look.Heading, Words.Of("Who has read it"));
        paper.Space(4);
        foreach (var reader in plan.Readers)
        {
            paper.AddRow([[(Look.Strong, reader.FullName), (Look.Text, ReadText(reader))]], Columns);
        }
        return paper.Finish(child.CentreName, child.TimeZone, madeAtUtc);
    }

    private static string ReadText(PlanReader reader) => (reader.ReadAt, reader.RecordedBy) switch
    {
        (null, _) => Words.Of("Not yet"),
        ({ } at, null) => Dates.Format(at, "MMMM d, yyyy"),
        ({ } at, { } by) => Words.Of("{0}, written down by {1}", Dates.Format(at, "MMMM d, yyyy"), by),
    };
}
