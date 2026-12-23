using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Email;
using Alaga.Web.Localization;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.CentreCalendars;

/// <summary>What families hear about a day in the calendar.</summary>
public enum CalendarChange
{
    Added,

    /// <summary>They were told before, and it says something else now, or is about other rooms.</summary>
    Changed,

    /// <summary>They were told before, and it isn't planned any more.</summary>
    Removed,
}

/// <summary>What someone hears about a day.</summary>
/// <param name="Entry">What it says now; for one that is off, what they were told.</param>
/// <param name="Before">For a change they can read, what they were told; otherwise null.</param>
public sealed record CalendarNote(CalendarChange Change, CalendarEntry Entry, CalendarEntry? Before = null);

/// <summary>A day in the calendar as it is now, beside what families were last told of it.</summary>
/// <param name="Now">What it says now; null when it is off, or over.</param>
/// <param name="Told">What families were told; null when they know nothing of it.</param>
public sealed record CalendarNews(CalendarEntry? Now, CalendarEntry? Told, DateOnly Today)
{
    /// <summary>What is new about it for some family, or null.</summary>
    public CalendarNote? Note { get; } = (Now, Told) switch
    {
        ({ } now, null) => new(CalendarChange.Added, now),
        ({ } now, { } told) when !now.ReadsLike(told) => new(CalendarChange.Changed, now, told),
        ({ } now, { } told) when !now.IsAboutTheSameRooms(told) => new(CalendarChange.Changed, now),
        (null, { } told) when told.LastDay >= Today => new(CalendarChange.Removed, told),
        _ => null,
    };

    /// <summary>
    /// What is new about it for a child's family, or null. Those who were told hear of a change even when it
    /// is about other rooms now, or they would keep their child at home for nothing.
    /// </summary>
    public CalendarNote? For(Child child)
    {
        var (isFor, knew) = (Now is not null && CalendarService.IsFor(Now, child), Told is not null && CalendarService.IsFor(Told, child));
        return (Note, isFor, knew) switch
        {
            (null, _, _) or (_, false, false) => null,
            // Only the rooms changed, and theirs still is one.
            ({ Change: CalendarChange.Changed, Before: null }, true, true) => null,
            ({ } note, _, true) => note,
            _ => new(CalendarChange.Added, Now!),
        };
    }
}

/// <summary>What telling families gave.</summary>
/// <param name="Children">How many children it was about.</param>
/// <param name="WithoutEmail">The names of those with no parent who gets emails, for the centre to tell another way.</param>
/// <param name="Problems">Emails that didn't go out, in words.</param>
public sealed record CalendarTold(int Children, int Emails, IReadOnlyList<string> WithoutEmail, IReadOnlyList<string> Problems);

/// <summary>
/// Tells families about days in the calendar (gaps in the plan, task 7): one email to each parent with all
/// that is about their children, in their language, and a notification on their phone. A closed day, an
/// early closing or a day without school always reaches them, because they need other care then. An event
/// is like an announcement, and goes to those who didn't turn those off.
/// </summary>
public static class CalendarEmails
{
    public static async Task<CalendarTold> SendAsync(
        AlagaDbContext db, IEmailSender email, FamilyPushQueue? toFamilies, Centre centre, IReadOnlyList<CalendarRoom> rooms, IReadOnlyList<CalendarNews> news,
        DateOnly today, string? words, string? linkBase, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(centre);
        ArgumentNullException.ThrowIfNull(news);
        var children = (await db.Children.AsNoTracking().Where(c => c.CentreId == centre.Id).ToListAsync(cancellationToken))
            .Select(c => (Child: c, News: news.Select(n => n.For(c)).OfType<CalendarNote>().ToList()))
            .Where(c => c.News.Count > 0)
            .OrderBy(c => c.Child.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var ids = children.Select(c => c.Child.Id).ToList();
        var everyone = await ReportSending.FamilyEmailsAsync(db, ids, FamilyNews.Closing, cancellationToken);
        var forEvents = await ReportSending.FamilyEmailsAsync(db, ids, FamilyNews.Announcement, cancellationToken);
        Notify(toFamilies, centre, rooms, children, today);

        var link = linkBase is null ? null : linkBase.TrimEnd('/') + CalendarService.FamilyPath;
        var sent = 0;
        var problems = new List<string>();
        // One email for each address, with what is about any of the children it is for.
        foreach (var to in children
                     .SelectMany(c => everyone[c.Child.Id].Select(r => (Recipient: r, c.News, HearsEvents: forEvents[c.Child.Id].Contains(r))))
                     .GroupBy(r => r.Recipient.Email, StringComparer.OrdinalIgnoreCase))
        {
            var theirs = InOrder(to.SelectMany(r => r.News.Where(n => r.HearsEvents || !IsEvent(n))));
            if (theirs.Count == 0)
            {
                continue;
            }
            var recipient = to.First().Recipient;
            try
            {
                await email.SendAsync(Languages.In(recipient.Language, () => Email(recipient.Email, centre.Name, rooms, theirs, today, words, link)), cancellationToken);
                sent++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One bad address or a mail server hiccup mustn't stop the other families' emails.
                problems.Add(Words.Of("The email to {0} didn't go out.", recipient.Email));
            }
        }
        return new CalendarTold(children.Count, sent, children.Where(c => !everyone[c.Child.Id].Any()).Select(c => c.Child.DisplayName).ToList(), problems);
    }

    /// <summary>One notification about the children who hear of the same days.</summary>
    private static void Notify(
        FamilyPushQueue? toFamilies, Centre centre, IReadOnlyList<CalendarRoom> rooms, IReadOnlyList<(Child Child, List<CalendarNote> News)> children, DateOnly today)
    {
        foreach (var group in children.GroupBy(c => string.Join(',', c.News.Select(n => $"{n.Change} {n.Entry.Id}"))))
        {
            var all = group.First().News;
            var closings = all.Where(n => !IsEvent(n)).ToList();
            // The events are on the page it opens, too.
            var (kind, about) = closings.Count > 0 ? (FamilyNews.Closing, closings) : (FamilyNews.Announcement, all);
            var tag = $"calendar-{Guid.NewGuid():N}";
            toFamilies?.Enqueue(FamilyPush.About(centre.OrganisationId, kind, group.Select(c => c.Child.Id).ToList(), () => new FamilyNote(
                centre.Name, about.Count == 1 ? Line(about[0], rooms, today) : Words.Of("The calendar has {0} new days or changes.", about.Count),
                CalendarService.FamilyPath, tag)));
        }
    }

    /// <summary>
    /// Whether it is only about an event, before and after a change. An event that is now a closed day, or was
    /// one, isn't.
    /// </summary>
    private static bool IsEvent(CalendarNote note) => note.Entry.Kind == CalendarKind.Event && note.Before is null or { Kind: CalendarKind.Event };

    /// <summary>What a parent hears, once for all their children: "it changed" says more than "it is there" to one who has a child in both rooms.</summary>
    private static List<CalendarNote> InOrder(IEnumerable<CalendarNote> notes) =>
        [.. notes.GroupBy(n => n.Entry.Id).Select(g => g.MaxBy(n => n.Change)!).OrderBy(n => n.Entry.FirstDay).ThenBy(n => n.Entry.Kind).ThenBy(n => n.Entry.StartsAt)];

    /// <summary>A day with what is new about it: "Changed: Closed on Friday, January 2: Staff training (Only for: Toddlers)".</summary>
    public static string Line(CalendarNote news, IReadOnlyList<CalendarRoom> rooms, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(news);
        var line = Said(news.Entry, rooms, today);
        return news.Change switch
        {
            CalendarChange.Changed => Words.Of("Changed: {0}", line),
            CalendarChange.Removed => Words.Of("No longer planned: {0}", line),
            _ => line,
        };
    }

    /// <summary>What was said before a change, "Before: Closed on Friday, January 2: Staff training", or null when it reads the same.</summary>
    public static string? BeforeLine(CalendarNote news, IReadOnlyList<CalendarRoom> rooms, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(news);
        return news.Before is { } before && Said(before, rooms, today) is var was && was != Said(news.Entry, rooms, today) ? Words.Of("Before: {0}", was) : null;
    }

    private static string Said(CalendarEntry entry, IReadOnlyList<CalendarRoom> rooms, DateOnly today) =>
        CalendarWords.WithRooms(CalendarWords.Line(entry, today), entry, rooms.Select(r => (r.Id, r.Name)));

    public static EmailMessage Email(
        string to, string centreName, IReadOnlyList<CalendarRoom> rooms, IReadOnlyList<CalendarNote> news, DateOnly today, string? words, string? link)
    {
        ArgumentNullException.ThrowIfNull(news);
        var lines = new List<string> { Words.Of("This is new in the calendar of {0}:", centreName) };
        foreach (var item in news)
        {
            lines.AddRange(["", Line(item, rooms, today)]);
            if (BeforeLine(item, rooms, today) is { } before)
            {
                lines.Add(before);
            }
            if (item is { Entry.Note: { } note, Change: not CalendarChange.Removed })
            {
                lines.Add(note);
            }
        }
        if (words is not null)
        {
            lines.AddRange(["", words]);
        }
        lines.AddRange(["", link is null ? Words.Of("All closed days and events are in Alaga, under My children.") : Words.Of("See all closed days and events in Alaga:")]);
        return new EmailMessage(
            to, news.Count == 1 ? Words.Of("{0}: {1}", centreName, Line(news[0], rooms, today)) : Words.Of("Closed days and events at {0}", centreName),
            string.Join("\n", lines), link);
    }
}
