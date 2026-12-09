using CartService.Application.Interfaces.Jobs;
using CartService.Infrastructure.Data;
using CartService.Infrastructure.Jobs;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CartService.Infrastructure.DependencyInjection;

public static class HostExtensions
{
    public static async Task MigrateDatabaseAsync(this IHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
    }

    public static async Task SeedDatabaseAsync(this IHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await DbContextSeed.SeedAsync(db);
    }

    public static IHost RegisterRecurringJobs(this IHost host)
    {
        using var scope = host.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var recurringJobs = sp.GetRequiredService<IRecurringJobManager>();
        var cleanupOptions = sp.GetRequiredService<AnonymousCartsCleanupOptions>();

        recurringJobs.AddOrUpdate<ICleanupAnonymousCartsJob>(
            "cleanup-anonymous-carts",
            job => job.Execute(CancellationToken.None),
            cleanupOptions.CronExpression);

        recurringJobs.AddOrUpdate<ICleanupDeletedSnapshotsJob>(
            "cleanup-deleted-snapshots",
            job => job.Execute(CancellationToken.None),
            cleanupOptions.CronExpression);

        return host;
    }
}