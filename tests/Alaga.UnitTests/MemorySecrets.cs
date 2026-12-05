using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>The device's secure storage (Milestone 1.7, task 3), in memory.</summary>
public sealed class MemorySecrets : IDeviceSecrets
{
    public Dictionary<string, string> Values { get; } = [];

    public Task<string?> GetAsync(string key) => Task.FromResult(Values.GetValueOrDefault(key));

    public Task SetAsync(string key, string value)
    {
        Values[key] = value;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key)
    {
        Values.Remove(key);
        return Task.CompletedTask;
    }
}
