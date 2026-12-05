namespace Alaga.Web.Photos;

/// <summary>
/// Who may see a room photo outside the centre (Milestone 1.4, task 3). The product plan's rule
/// ("Alaga — Product & Build Plan.md", Privacy, "Photo consent"): a group photo reaches only the
/// families of the children in it, and never if a pictured child lacks consent. Consent is read
/// when the photo is viewed, so a family that later declines takes their child's photos away
/// from every family, and "no answer yet" counts as no consent.
/// </summary>
public static class PhotoSharing
{
    /// <summary>
    /// True when the family of <paramref name="childId"/> may see a photo of
    /// <paramref name="taggedChildIds"/>: their child is in it, and every child in it has consent.
    /// </summary>
    public static bool IsSharedWithFamilyOf(Guid childId, IReadOnlyCollection<Guid> taggedChildIds, IReadOnlySet<Guid> withConsent)
    {
        ArgumentNullException.ThrowIfNull(taggedChildIds);
        ArgumentNullException.ThrowIfNull(withConsent);
        return taggedChildIds.Contains(childId) && taggedChildIds.All(withConsent.Contains);
    }
}
