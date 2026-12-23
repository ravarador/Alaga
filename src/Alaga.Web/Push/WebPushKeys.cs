using System.Security.Cryptography;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Reports;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Push;

/// <summary>
/// The site's own key for notifications (<see cref="WebPushKey"/>), read once and made when there is none:
/// nothing to set up on the server.
/// </summary>
public sealed class WebPushKeys(IServiceScopeFactory scopes, IDataProtectionProvider protection, IConfiguration configuration, ILogger<WebPushKeys> logger) : IDisposable
{
    private readonly IDataProtector protector = protection.CreateProtector("Alaga.WebPush.PrivateKey");
    private readonly SemaphoreSlim reading = new(1, 1);
    private WebPushIdentity? identity;

    public async Task<WebPushIdentity> IdentityAsync(CancellationToken cancellationToken = default)
    {
        if (identity is { } known)
        {
            return known;
        }
        await reading.WaitAsync(cancellationToken);
        try
        {
            if (identity is null)
            {
                var (key, madeAtUtc) = await PrivateKeyAsync(cancellationToken);
                identity = new WebPushIdentity(key, configuration[ScheduledReportSender.PublicBaseUrlSetting] is { Length: > 0 } site ? site : "https://localhost", madeAtUtc);
            }
            return identity;
        }
        finally
        {
            reading.Release();
        }
    }

    private async Task<(byte[] Key, DateTimeOffset MadeAtUtc)> PrivateKeyAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>();
        AlagaDbContext Open() => new(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, TimeProvider.System);

        await using var db = Open();
        var stored = await db.WebPushKeys.SingleOrDefaultAsync(cancellationToken);
        if (stored is not null && Read(stored) is { } key)
        {
            return (key, stored.MadeAtUtc);
        }

        var made = WebPushIdentity.NewKey();
        if (stored is null)
        {
            stored = new WebPushKey { ProtectedPrivateKey = [] };
            db.WebPushKeys.Add(stored);
        }
        stored.ProtectedPrivateKey = protector.Protect(made);
        stored.MadeAtUtc = DateTimeOffset.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (made, stored.MadeAtUtc);
        }
        catch (DbUpdateException)
        {
            // Another server made one at the same moment: that one counts.
            await using var again = Open();
            var theirs = await again.WebPushKeys.AsNoTracking().SingleAsync(cancellationToken);
            if (Read(theirs) is not { } other)
            {
                throw;
            }
            return (other, theirs.MadeAtUtc);
        }
    }

    /// <summary>
    /// Null when this server can't read it: the server's data protection keys are lost, as when the site
    /// moved, or when this is a copy of the database on another machine, which then reaches nobody's phone. A
    /// new key takes its place, and what was turned on before comes off the list as something is sent to it.
    /// </summary>
    private byte[]? Read(WebPushKey stored)
    {
        try
        {
            return protector.Unprotect(stored.ProtectedPrivateKey);
        }
        catch (CryptographicException e)
        {
            logger.LogWarning(e, "The key for families' notifications can't be read on this server; a new one takes its place");
            return null;
        }
    }

    public void Dispose()
    {
        identity?.Dispose();
        reading.Dispose();
    }
}
