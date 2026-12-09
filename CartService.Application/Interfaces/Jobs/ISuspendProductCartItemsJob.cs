namespace CartService.Application.Interfaces.Jobs;

public interface ISuspendProductCartItemsJob
{
    Task Execute(Guid productId, CancellationToken cancellationToken = default);
}