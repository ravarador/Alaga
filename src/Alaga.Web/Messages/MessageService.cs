using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Classroom;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Messages;

/// <summary>
/// Messages between a child's family and the centre (Milestone 1.5, task 1). There is one
/// conversation per child. A guardian who may see the child (<see cref="FamilyService"/>) writes
/// from the family pages; the centre's staff who see children at the centre, or a classroom tablet
/// of that centre, read and reply. A reply from the centre goes to the child's guardians by email
/// too, and as a notification on their phones. Open tablets are told at once, so a family's message shows without a reload, and app tablets
/// get a push notification. Messages are never changed or deleted (the database refuses), and
/// every change is in the audit log.
/// </summary>
public sealed class MessageService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    CurrentUser currentUser,
    TimeProvider time,
    FamilyService family,
    IEmailSender email,
    IConfiguration configuration,
    ILogger<MessageService> logger,
    ClassroomChanges? changes = null,
    TabletPushQueue? push = null,
    FamilyPushQueue? toFamilies = null)
{
    public const string CantSee = "That child's messages aren't yours to see.";

    /// <summary>The family's messages page for a child.</summary>
    public static string FamilyMessagesPath(Guid childId) => $"/app/family/{childId}/messages";

    /// <summary>The child's conversation as their guardian sees it, oldest first; null when the child isn't theirs.</summary>
    public async Task<FamilyConversation?> ForFamilyAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if (await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var me = AlagaClaims.UserIdOf(currentUser.User);
        var messages = await db.Messages.AsNoTracking()
            .Where(m => m.Thread.ChildId == childId)
            .OrderBy(m => m.SentAtUtc).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.SentAtUtc, m.FromFamily, m.SenderName, m.Text, m.SenderUserId })
            .ToListAsync(cancellationToken);
        var zone = CentreTime.Zone(link.Child.Centre.TimeZoneId);
        return new FamilyConversation(
            link.Child.DisplayName, link.Child.Centre.Name,
            [.. messages.Select(m => new FamilyMessage(
                m.FromFamily, m.FromFamily && me is not null && m.SenderUserId == me, m.SenderName, m.Text,
                TimeZoneInfo.ConvertTime(m.SentAtUtc, zone)))]);
    }

    /// <summary>A guardian writes to the centre about their child. Null when sent; otherwise why not.</summary>
    public async Task<string?> SendFromFamilyAsync(Guid childId, string? text, CancellationToken cancellationToken = default)
    {
        if (Check(text) is { } problem)
        {
            return problem;
        }
        if (await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return Words.Of(CantSee);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await AddAsync(db, link.Child, new Message
        {
            Id = Guid.NewGuid(), OrganisationId = link.OrganisationId, FromFamily = true,
            SenderUserId = AlagaClaims.UserIdOf(currentUser.User),
            SenderName = Shorten(link.Contact.FullName), Text = text!.Trim(),
        }, cancellationToken);
        changes?.Publish(link.Child.CentreId);
        // App tablets that are closed or locked hear it as a push notification (Milestone 1.7, task 6).
        push?.Enqueue(new CentrePush(link.OrganisationId, link.Child.CentreId, TabletPushing.FamilyMessage));
        return null;
    }

    /// <summary>
    /// The child's conversation as the centre sees it, oldest first, or null when the signed-in
    /// person or tablet doesn't see children at the child's centre. Opening it marks the family's
    /// messages read for the centre.
    /// </summary>
    public async Task<IReadOnlyList<ConversationMessage>?> ForCentreAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreChildAsync(db, childId, cancellationToken) is not { } child)
        {
            return null;
        }
        var thread = await db.MessageThreads.SingleOrDefaultAsync(t => t.ChildId == childId, cancellationToken);
        if (thread is null)
        {
            return [];
        }
        var messages = await MessagesAsync(db, childId, cancellationToken);
        var lastFromFamily = messages.Where(m => m.FromFamily).Select(m => (DateTimeOffset?)m.SentAtUtc).Max();
        if (lastFromFamily is { } latest && (thread.CentreReadAtUtc is null || thread.CentreReadAtUtc < latest))
        {
            // Read up to the latest family message, by the times messages were stored.
            thread.CentreReadAtUtc = latest;
            await db.SaveChangesAsync(cancellationToken);
            changes?.Publish(child.CentreId);
        }
        return messages;
    }

    /// <summary>
    /// Someone at the centre replies to the child's family, who get it by email too. Null when
    /// sent; otherwise why not. An email that doesn't go out doesn't undo the message: the family
    /// still sees it on their page.
    /// </summary>
    public async Task<string?> SendFromCentreAsync(Guid childId, string? text, CancellationToken cancellationToken = default)
    {
        if (Check(text) is { } problem)
        {
            return problem;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreChildAsync(db, childId, cancellationToken) is not { } child)
        {
            return Words.Of(CantSee);
        }
        var user = currentUser.User;
        var message = new Message
        {
            Id = Guid.NewGuid(), OrganisationId = child.OrganisationId, FromFamily = false,
            SenderUserId = AlagaClaims.UserIdOf(user), TabletId = TabletClaims.TabletIdOf(user),
            SenderStaffMemberId = TabletClaims.StaffMemberIdOf(user),
            SenderName = Shorten(AlagaClaims.DisplayNameOf(user) is { Length: > 0 } name ? name : child.Centre.Name),
            Text = text!.Trim(),
        };
        await AddAsync(db, child, message, cancellationToken);
        changes?.Publish(child.CentreId);
        toFamilies?.Enqueue(FamilyPush.About(child.OrganisationId, FamilyNews.Message, childId, () => new FamilyNote(
            child.Centre.Name, Words.Of("New message about {0}", ShortName(child)), FamilyMessagesPath(childId), $"message-{childId:N}")));

        var to = FamilyRecipient.Distinct((await ReportSending.FamilyEmailsAsync(db, [childId], FamilyNews.Message, cancellationToken))[childId]);
        var linkBase = configuration[ScheduledReportSender.PublicBaseUrlSetting];
        var link = string.IsNullOrWhiteSpace(linkBase) ? null : linkBase.TrimEnd('/') + FamilyMessagesPath(childId);
        var zone = CentreTime.Zone(child.Centre.TimeZoneId);
        foreach (var recipient in to)
        {
            try
            {
                await email.SendAsync(
                    Alaga.Web.Localization.Languages.In(recipient.Language, () => Email(recipient.Email, ShortName(child), child.Centre.Name, message, zone, link)),
                    cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning(e, "A message email to a guardian of child {ChildId} didn't go out", childId);
            }
        }
        return null;
    }

    /// <summary>How many family messages each child at the centre has that the centre hasn't opened.</summary>
    internal static async Task<Dictionary<Guid, int>> UnreadAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        await db.MessageThreads.AsNoTracking()
            // The child's centre now: the conversation goes with a child who moves (Milestone 4.3, task 3).
            .Where(t => db.Children.Any(c => c.Id == t.ChildId && c.CentreId == centreId))
            .Select(t => new
            {
                t.ChildId,
                Count = t.Messages.Count(m => m.FromFamily && (t.CentreReadAtUtc == null || m.SentAtUtc > t.CentreReadAtUtc)),
            })
            .Where(t => t.Count > 0)
            .ToDictionaryAsync(t => t.ChildId, t => t.Count, cancellationToken);

    /// <summary>The email to a guardian when the centre replies: who wrote, what, and the link to answer.</summary>
    public static EmailMessage Email(string to, string childName, string centreName, Message message, TimeZoneInfo zone, string? link)
    {
        ArgumentNullException.ThrowIfNull(message);
        var at = TimeZoneInfo.ConvertTime(message.SentAtUtc, zone);
        var lines = new List<string>
        {
            Words.Of("{0} at {1} wrote about {2}:", message.SenderName, centreName, childName),
            "",
            message.Text,
            "",
            Words.Of("Sent at {0}.", Dates.Format(at, "h:mm tt 'on' dddd, MMMM d")),
            link is null
                ? Words.Of("To answer, open Alaga and choose Messages on your child's page.")
                : Words.Of("To answer, open the conversation in Alaga:"),
        };
        return new EmailMessage(to, Words.Of("New message from {0} about {1}", centreName, childName), string.Join("\n", lines), link);
    }

    /// <summary>Why a message can't be sent as written, or null.</summary>
    public static string? Check(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return Words.Of("Write a message first.");
        }
        return trimmed.Length > Message.MaxTextLength
            ? Words.Of("The message is too long. Keep it under {0} characters.", Message.MaxTextLength)
            : null;
    }

    private async Task AddAsync(AlagaDbContext db, Child child, Message message, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var thread = await db.MessageThreads.SingleOrDefaultAsync(t => t.ChildId == child.Id, cancellationToken);
        if (thread is null)
        {
            thread = new MessageThread
            {
                Id = Guid.NewGuid(), OrganisationId = child.OrganisationId, CentreId = child.CentreId, ChildId = child.Id, CreatedAtUtc = now,
            };
            db.MessageThreads.Add(thread);
        }
        message.ThreadId = thread.Id;
        message.SentAtUtc = now;
        db.Messages.Add(message);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            // The child's first two messages came at once: the other made the conversation. Add to it.
            db.ChangeTracker.Clear();
            // Setting only ThreadId would add this one's own conversation again: the message still points at it.
            message.Thread = await db.MessageThreads.SingleAsync(t => t.ChildId == child.Id, cancellationToken);
            db.Messages.Add(message);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task<List<ConversationMessage>> MessagesAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken) =>
        await db.Messages.AsNoTracking()
            .Where(m => m.Thread.ChildId == childId)
            .OrderBy(m => m.SentAtUtc).ThenBy(m => m.Id)
            .Select(m => new ConversationMessage(m.Id, m.SentAtUtc, m.FromFamily, m.SenderName, m.Text))
            .ToListAsync(cancellationToken);

    /// <summary>The child, with their centre, when the signed-in person or tablet sees children at that centre.</summary>
    private async Task<Child?> CentreChildAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken)
    {
        var child = await db.Children.AsNoTracking().Include(c => c.Centre).SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        var user = currentUser.User;
        return child is not null && (ChildrenAccess.CanSee(user, child.CentreId) || TabletClaims.CentreIdOf(user) == child.CentreId)
            ? child
            : null;
    }

    private static string ShortName(Child child) => string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName;

    private static string Shorten(string text) => text.Length <= Message.MaxNameLength ? text : text[..Message.MaxNameLength];
}

/// <summary>A child's conversation as their family sees it: times are the centre's local times.</summary>
public sealed record FamilyConversation(string ChildName, string CentreName, IReadOnlyList<FamilyMessage> Messages);

/// <summary>One message as a family sees it; <paramref name="IsMine"/> when the signed-in parent wrote it.</summary>
public sealed record FamilyMessage(bool FromFamily, bool IsMine, string SenderName, string Text, DateTimeOffset At);
