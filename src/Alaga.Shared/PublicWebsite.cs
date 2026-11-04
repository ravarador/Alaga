namespace Alaga.Shared;

/// <summary>
/// Where Alaga's public website is, for an app that serves it. The web app registers one; the mobile app
/// doesn't, so its pages show no link to a website it can't open.
/// </summary>
public sealed record PublicWebsite(string HomeUrl);
