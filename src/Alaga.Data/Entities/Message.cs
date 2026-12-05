using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// The conversation between a child's family and the centre (Milestone 1.5, task 1): one per
/// child, made with its first message. Each of the child's guardians writes in it from the family
/// pages; the centre's staff read and reply on the tablet or in the office, and both sides see the
/// same messages. It records how far the centre has read, for the unread marker on the tablet.
/// </summary>
public class MessageThread : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The child the conversation is about. One conversation per child.</summary>
    public Guid ChildId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>When someone at the centre last opened the conversation: family messages after it are unread.</summary>
    public DateTimeOffset? CentreReadAtUtc { get; set; }

    public List<Message> Messages { get; set; } = [];
}

/// <summary>
/// One message in a <see cref="MessageThread"/>, from a guardian or from the centre. Append-only:
/// a message is never changed or deleted once sent.
/// </summary>
public class Message : ITenantOwned
{
    public const int MaxTextLength = 2000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ThreadId { get; set; }

    public MessageThread Thread { get; set; } = null!;

    public DateTimeOffset SentAtUtc { get; set; }

    /// <summary>True when a guardian wrote it; false when someone at the centre did.</summary>
    public bool FromFamily { get; set; }

    /// <summary>The account that sent it: the guardian's, or a staff member's own login; none for a tablet.</summary>
    public Guid? SenderUserId { get; set; }

    /// <summary>The classroom tablet it was sent from, if any.</summary>
    public Guid? TabletId { get; set; }

    /// <summary>The staff member who unlocked that tablet, if any.</summary>
    public Guid? SenderStaffMemberId { get; set; }

    /// <summary>Who wrote it, as shown to the other side, kept as it was.</summary>
    public required string SenderName { get; set; }

    public required string Text { get; set; }
}
