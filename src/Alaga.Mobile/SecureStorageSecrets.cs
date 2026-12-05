using Alaga.Shared.Classroom;

namespace Alaga.Mobile;

/// <summary>
/// The device's secure storage (Android's EncryptedSharedPreferences, through MAUI's SecureStorage).
/// MAUI's documentation says reading can throw when the device's keys changed or the data is
/// damaged, and advises removing the values so they can be set again: the tablet then needs a
/// director to register it again, as a new one would.
/// </summary>
public sealed class SecureStorageSecrets : IDeviceSecrets
{
    public async Task<string?> GetAsync(string key)
    {
        try
        {
            return await SecureStorage.Default.GetAsync(key);
        }
        catch (Exception)
        {
            SecureStorage.Default.RemoveAll();
            return null;
        }
    }

    public Task SetAsync(string key, string value) => SecureStorage.Default.SetAsync(key, value);

    public Task RemoveAsync(string key)
    {
        SecureStorage.Default.Remove(key);
        return Task.CompletedTask;
    }
}
