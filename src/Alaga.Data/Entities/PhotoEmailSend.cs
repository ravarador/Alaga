using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// An email to a child's guardians that new photos of the child were shared (Milestone 1.5,
/// task 3). At most one goes for a child in an hour: the send waits an hour after the last, and
/// each send names the one before it (<see cref="PreviousSendId"/>, unique per child), so two
/// servers can't both send the next one.
/// </summary>
public class PhotoEmailSend : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    public DateTimeOffset SentAtUtc { get; set; }

    /// <summary>Photos received by the server up to this instant are covered; later ones go in the next email.</summary>
    public DateTimeOffset UpToUtc { get; set; }

    /// <summary>The child's send before this one, or null for the child's first.</summary>
    public Guid? PreviousSendId { get; set; }

    /// <summary>How many new photos it told the family about.</summary>
    public int PhotoCount { get; set; }

    /// <summary>How many guardians' addresses it went to.</summary>
    public int EmailCount { get; set; }
}
