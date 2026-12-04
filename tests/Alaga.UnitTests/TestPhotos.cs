using System.Collections.Concurrent;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;

namespace Alaga.UnitTests;

/// <summary>Photo links and a photo store for tests that need no files or keys on disk.</summary>
internal static class TestPhotos
{
    public static PhotoLinks Links(TimeProvider? time = null) =>
        new(new EphemeralDataProtectionProvider(), time ?? TimeProvider.System);

    public sealed class MemoryStore : IPhotoStore
    {
        public ConcurrentDictionary<(Guid, Guid), byte[]> Photos { get; } = new();

        public Task SaveAsync(Guid organisationId, Guid photoId, byte[] jpeg, CancellationToken cancellationToken = default)
        {
            Photos[(organisationId, photoId)] = jpeg;
            return Task.CompletedTask;
        }

        public Task<byte[]?> ReadAsync(Guid organisationId, Guid photoId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Photos.TryGetValue((organisationId, photoId), out var jpeg) ? jpeg : null);

        public Task DeleteAsync(Guid organisationId, Guid photoId, CancellationToken cancellationToken = default)
        {
            Photos.TryRemove((organisationId, photoId), out _);
            return Task.CompletedTask;
        }
    }
}
