using Alaga.Web.Photos;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.1, task 5: photos as files, each organisation's in its own folder.</summary>
public sealed class PhotoStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "alaga-photo-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task APhoto_IsKeptUnderItsOrganisation_AndReadsBack_AndIsDeleted()
    {
        var store = new FileSystemPhotoStore(root);
        var organisation = Guid.NewGuid();
        var photo = Guid.NewGuid();

        await store.SaveAsync(organisation, photo, [1, 2, 3]);

        var path = Path.Combine(root, organisation.ToString(), photo + ".jpg");
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        Assert.Equal([1, 2, 3], await store.ReadAsync(organisation, photo));

        await store.DeleteAsync(organisation, photo);

        Assert.False(File.Exists(path));
        Assert.Null(await store.ReadAsync(organisation, photo));
    }

    [Fact]
    public async Task AnotherOrganisationsId_FindsNothing()
    {
        var store = new FileSystemPhotoStore(root);
        var photo = Guid.NewGuid();
        await store.SaveAsync(Guid.NewGuid(), photo, [1]);

        Assert.Null(await store.ReadAsync(Guid.NewGuid(), photo));
    }

    [Fact]
    public async Task DeletingAPhotoThatIsntThere_IsFine()
    {
        await new FileSystemPhotoStore(root).DeleteAsync(Guid.NewGuid(), Guid.NewGuid());
    }
}
