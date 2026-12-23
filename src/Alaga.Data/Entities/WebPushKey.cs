namespace Alaga.Data.Entities;

/// <summary>
/// The site's own key for notifications (gaps in the plan, task 4), which it makes the first time it needs
/// one. Browsers take notifications only from the key they were turned on with, so it stays. It is kept
/// encrypted with the web server's data protection keys: the database alone can't send to anyone. At most
/// one row, with id <see cref="SingleId"/>. Belongs to no organisation: the key is the whole site's.
/// </summary>
public class WebPushKey
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    public required byte[] ProtectedPrivateKey { get; set; }

    public DateTimeOffset MadeAtUtc { get; set; }
}
