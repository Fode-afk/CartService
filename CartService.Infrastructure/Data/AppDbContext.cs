using CartService.Application.Interfaces.Data;
using CartService.Domain.Models;
using CartService.Domain.Snapshots;
using CartService.Infrastructure.DomainEvents;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using migApp.Shared.Domain.Primitives;

namespace CartService.Infrastructure.Data;

internal sealed class AppDbContext(
    DbContextOptions<AppDbContext> opt,
    IDomainEventsDispatcher domainEventsDispatcher) : DbContext(opt), IAppDbContext
{
    public DbSet<Cart> Carts { get; set; }
    public DbSet<CartItem> CartItems { get; set; }

    public DbSet<ProductSnapshot> ProductSnapshots { get; set; }
    public DbSet<ProductVariantSnapshot> ProductVariantSnapshots { get; set; }
    public DbSet<ProductVariantInventorySnapshot> ProductVariantInventorySnapshots { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(Schemas.CartWrite);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        modelBuilder.Entity<OutboxMessage>()
            .ToTable("OutboxMessages", Schemas.Messaging);

        modelBuilder.Entity<OutboxState>()
            .ToTable("OutboxState", Schemas.Messaging);

        modelBuilder.Entity<InboxState>()
            .ToTable("InboxState", Schemas.Messaging);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var aggregates = TrackedAggregates();

        await domainEventsDispatcher.DispatchPreCommitDomainEventsAsync(
            CollectEvents(aggregates),
            cancellationToken);

        aggregates = TrackedAggregates();

        int result = await base.SaveChangesAsync(cancellationToken);

        try
        {
            await domainEventsDispatcher.DispatchPostCommitDomainEventsAsync(
                CollectEvents(aggregates),
                cancellationToken);
        }
        finally
        {
            foreach (var aggregate in aggregates)
                aggregate.ClearDomainEvents();
        }

        return result;
    }

    private List<AggregateRoot> TrackedAggregates() =>
        [.. ChangeTracker
            .Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Distinct()];

    private static List<IDomainEvent> CollectEvents(IEnumerable<AggregateRoot> aggregates) =>
        [.. aggregates.SelectMany(a => a.DomainEvents)];

    public void ClearChangeTracker() => ChangeTracker.Clear();
}