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
            recurringJobId: "cleanup-anonymous-carts",
            methodCall: job => job.Execute(CancellationToken.None),
            cronExpression: cleanupOptions.CronExpression);

        return host;
    }
}