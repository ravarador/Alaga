using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.Data;

/// <summary>
/// Which version of the ASP.NET Core Identity tables the Alaga database uses.
/// Version 3 is the one with the passkeys table.
/// </summary>
/// <remarks>
/// Identity reads the version from <see cref="IdentityOptions"/> in the app's services when it
/// builds the database model, not from the context itself. So every app that opens
/// <see cref="AlagaDbContext"/> must call <see cref="AddAlagaIdentitySchema"/>, or its model won't
/// match the migrations. The context refuses to build a model without it.
/// </remarks>
public static class IdentitySchema
{
    public static readonly Version Version = IdentitySchemaVersions.Version3;

    public static IServiceCollection AddAlagaIdentitySchema(this IServiceCollection services) =>
        services.Configure<IdentityOptions>(options => options.Stores.SchemaVersion = Version);
}
