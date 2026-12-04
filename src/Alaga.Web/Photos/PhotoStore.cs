namespace Alaga.Web.Photos;

/// <summary>
/// Where photos are kept. Photos are never in the website's public folder: they are read only
/// through <see cref="PhotoLinks"/>, after the app has checked who is asking. One organisation's
/// photos are kept apart from another's by their path.
/// </summary>
public interface IPhotoStore
{
    Task SaveAsync(Guid organisationId, Guid photoId, byte[] jpeg, CancellationToken cancellationToken = default);

    /// <summary>The photo, or null if there is none.</summary>
    Task<byte[]?> ReadAsync(Guid organisationId, Guid photoId, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid organisationId, Guid photoId, CancellationToken cancellationToken = default);
}

public sealed class PhotoStoreOptions
{
    public const string Section = "Photos";

    /// <summary>
    /// The folder photos are kept in. In development it defaults to App_Data/photos under the web
    /// project; elsewhere to Alaga\photos under ProgramData, outside the site's folder so a deploy
    /// never replaces it (deploy/README.md says how to set it and give the app pool access).
    /// </summary>
    public string? Root { get; set; }
}

/// <summary>Photos as files: {Root}/{organisation id}/{photo id}.jpg.</summary>
public sealed class FileSystemPhotoStore(string root) : IPhotoStore
{
    public string Root { get; } = Path.GetFullPath(root);

    public async Task SaveAsync(Guid organisationId, Guid photoId, byte[] jpeg, CancellationToken cancellationToken = default)
    {
        var path = PathOf(organisationId, photoId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write beside it, then move into place, so a reader never sees half a photo.
        var temporary = path + ".tmp";
        await File.WriteAllBytesAsync(temporary, jpeg, cancellationToken);
        File.Move(temporary, path, overwrite: true);
    }

    public async Task<byte[]?> ReadAsync(Guid organisationId, Guid photoId, CancellationToken cancellationToken = default)
    {
        var path = PathOf(organisationId, photoId);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
    }

    public Task DeleteAsync(Guid organisationId, Guid photoId, CancellationToken cancellationToken = default)
    {
        var path = PathOf(organisationId, photoId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        return Task.CompletedTask;
    }

    // Guids format as hex digits and hyphens only, so the path can't leave the root.
    private string PathOf(Guid organisationId, Guid photoId) =>
        Path.Combine(Root, organisationId.ToString("D"), photoId.ToString("D") + ".jpg");
}
