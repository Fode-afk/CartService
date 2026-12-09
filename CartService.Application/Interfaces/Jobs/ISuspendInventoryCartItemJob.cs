namespace CartService.Application.Interfaces.Jobs;

public interface ISuspendInventoryCartItemJob
{
    Task Execute(Guid variantId, CancellationToken cancellationToken = default);
}