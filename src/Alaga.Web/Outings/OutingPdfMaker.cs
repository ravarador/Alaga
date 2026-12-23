using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Printing;

namespace Alaga.Web.Outings;

/// <summary>
/// An outing on paper (gaps in the plan, task 5): the list of every child's answer, for an inspector and
/// for the centre's own file, and a form to sign for each family still to answer, a page each.
/// </summary>
/// <remarks>
/// The form has what Alberta's licensing handbook asks of a consent to an off-site activity: the child's
/// name, what they do and how long it takes, the transportation, the supervision, how to reach the program,
/// and the parent's name, signature and date (Child care licensing handbook, facility-based programs).
/// </remarks>
public static class OutingPdfMaker
{
    /// <summary>The list's columns: the child, the answer, and who signed.</summary>
    private static readonly float[] Columns = [150, 124, 230];

    /// <summary>The list of consents: what the families were told, and each child's answer.</summary>
    public static byte[] List(OutingView outing, DateTimeOffset madeAtUtc) =>
        Paper.Draw(ListPages(outing, madeAtUtc), Words.Of("Outing: {0}", OutingWords.Title(outing.Plan)), outing.CentreName, madeAtUtc);

    /// <summary>A form for each family the centre still waits for.</summary>
    public static byte[] Forms(OutingView outing, DateTimeOffset madeAtUtc) =>
        Paper.Draw(FormPages(outing, madeAtUtc), Words.Of("Consent for an outing: {0}", OutingWords.Title(outing.Plan)), outing.CentreName, madeAtUtc);

    public static IReadOnlyList<PaperPage> ListPages(OutingView outing, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(outing);
        var paper = new Paper();
        paper.Add(Look.Title, Words.Of("Outing: {0}", OutingWords.Title(outing.Plan)));
        paper.Add(Look.Text, Where(outing));
        if (OutingText.Ended(outing) is { } ended)
        {
            paper.Add(Look.Strong, ended);
        }
        paper.Space(8);
        paper.Add(Look.Heading, Words.Of("What the families were told"));
        paper.AddParts(OutingWords.Parts(outing.Plan));
        paper.Add(Look.Small, Words.Of("Planned by {0} on {1}.", outing.PlannedBy, Dates.Format(outing.PlannedAt, "MMMM d, yyyy 'at' h:mm tt")));
        paper.Space(8);
        paper.Add(Look.Heading, Words.Of("The children"));
        paper.Add(Look.Text, outing.CountsText);
        if (!outing.IsOpen)
        {
            paper.Add(Look.Small, Words.Of("Only children whose family answered are listed. The others stayed at the centre."));
        }
        paper.Space(4);
        var day = !outing.IsOpen && outing.EndedAt is { } at ? DateOnly.FromDateTime(at.DateTime) : outing.Today;
        foreach (var child in outing.Children)
        {
            var rows = new List<(Look, string)[]>
            {
                new[]
                {
                    (Look.Strong, child.Name),
                    (Look.Text, OutingWords.Standing(outing.Plan.Kind, child.Answer, day)),
                    (Look.Text, child.Answer is { } answer ? OutingWords.Signed(answer) : ""),
                },
            };
            // An answer that was changed is part of the record.
            rows.AddRange(child.Answers.Skip(1).Select(before => new[]
            {
                (Look.Small, ""),
                (Look.Small, before.MayGo ? Words.Of("Before that: may go") : Words.Of("Before that: stays at the centre")),
                (Look.Small, OutingWords.Signed(before)),
            }));
            paper.AddRow(rows, Columns);
        }
        return paper.Finish(outing.CentreName, outing.TimeZone, madeAtUtc);
    }

    public static IReadOnlyList<PaperPage> FormPages(OutingView outing, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(outing);
        var paper = new Paper();
        foreach (var (child, isFirst) in outing.Children.Where(c => c.IsAwaited).Select((c, i) => (c, i == 0)))
        {
            if (!isFirst)
            {
                paper.NewPage();
            }
            paper.Add(Look.Title, Words.Of("Consent for an outing"));
            paper.Add(Look.Text, Where(outing));
            paper.Space(8);
            paper.Add(Look.Strong, Words.Of("Child: {0}", child.Name));
            paper.Space(4);
            paper.AddParts(OutingWords.Parts(outing.Plan));
            paper.Space(10);
            paper.Add(Look.Text, Words.Of("I have read what is planned."));
            paper.Space(4);
            paper.AddChoice(Words.Of("Yes, {0} may go.", child.Name));
            paper.AddChoice(Words.Of("No, {0} stays at the centre.", child.Name));
            if (outing.Plan.Kind == OutingKind.Regular)
            {
                paper.Space(4);
                paper.Add(Look.Text, Words.Of("A yes is good for a year from the day I sign. I can take it back at any time."));
            }
            paper.Space(14);
            paper.AddBlanks(Words.Of("Name of the parent or guardian"), Words.Of("Signature"), Words.Of("Date"));
            paper.Space(8);
            paper.Add(Look.Small, Words.Of("Please give this back to the centre before the children leave. A child whose family hasn't said yes stays at the centre."));
        }
        return paper.Finish(outing.CentreName, outing.TimeZone, madeAtUtc);
    }

    private static string Where(OutingView outing) => Words.Of("{0}: {1}", outing.CentreName, string.Join(", ", outing.Rooms.Select(r => r.Name)));
}
