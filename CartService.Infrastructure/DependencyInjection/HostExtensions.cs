using CartService.Application.Interfaces.Jobs;
using CartService.Infrastructure.Data;
using CartService.Infrastructure.Jobs;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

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

        var anonymousCleanupOptions = sp.GetRequiredService<IOptions<AnonymousCartsCleanupOptions>>().Value;
        var deletedSnapshotsOptions = sp.GetRequiredService<IOptions<DeletedSnapshotsCleanupOptions>>().Value;

        recurringJobs.AddOrUpdate<ICleanupAnonymousCartsJob>(
            "cleanup-anonymous-carts",
            job => job.Execute(CancellationToken.None),
            anonymousCleanupOptions.CronExpression);

        recurringJobs.AddOrUpdate<ICleanupDeletedSnapshotsJob>(
            "cleanup-deleted-snapshots",
            job => job.Execute(CancellationToken.None),
            deletedSnapshotsOptions.CronExpression);

        return host;
    }
}