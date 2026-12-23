using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Printing;

namespace Alaga.Web.Menus;

/// <summary>
/// The list of allergies and food restrictions to put up (gaps in the plan, task 10): every child of the
/// centre, room by room, in letters that can be read on a wall, a severe allergy in bold.
/// </summary>
public static class AllergyListPdfMaker
{
    /// <summary>The columns: the child, and what they are allergic to or don't get.</summary>
    private static readonly float[] Columns = [200, 304];

    public static byte[] Make(AllergyListView list, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(list);
        return Paper.Draw(Pages(list, madeAtUtc), Words.Of("Allergies and food restrictions"), list.CentreName, madeAtUtc);
    }

    public static IReadOnlyList<PaperPage> Pages(AllergyListView list, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(list);
        var paper = new Paper();
        paper.Add(Look.Title, Words.Of("Allergies and food restrictions"));
        paper.Add(Look.Text, Words.Of("{0}. The whole centre is on this list, because children change rooms.", list.CentreName));
        foreach (var room in list.Children.GroupBy(c => c.RoomName))
        {
            paper.Space(12);
            paper.Add(Look.Title, room.Key ?? Words.Of("No room yet"));
            foreach (var child in room)
            {
                var rows = child.Items
                    .Select((item, i) => new[] { (Look.Heading, i == 0 ? child.Name : ""), (item.IsSevere ? Look.Heading : Look.Large, AllergyListWords.Describe(item)) })
                    .ToList();
                if (AllergyListWords.Starts(child) is { } starts)
                {
                    rows.Add([(Look.Text, starts), (Look.Text, "")]);
                }
                paper.AddRow(rows, Columns);
            }
        }
        return paper.Finish(list.CentreName, CentreTime.Zone(list.TimeZoneId), madeAtUtc);
    }
}
