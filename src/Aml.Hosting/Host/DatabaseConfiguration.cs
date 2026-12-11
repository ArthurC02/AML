using Aml.Infra.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Aml.Hosting.Host;

public static class DatabaseConfiguration
{
    /// <summary>Both hosts use the one schema; on the platform only the page and job tables ever get a row.</summary>
    public static SqliteDatabase AddDatabase(this IServiceCollection services, IConfiguration configuration, string defaultFile)
    {
        var db = new SqliteDatabase(configuration["Database:ConnectionString"] ?? $"Data Source={defaultFile}");
        db.Upgrade();
        services.AddSingleton(db);
        services.AddHealthChecks().AddAsyncCheck("database", async ct =>
        {
            await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = db.Sql["System.Ping"];
            await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return HealthCheckResult.Healthy();
        });
        return db;
    }
}
