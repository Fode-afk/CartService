namespace CartService.Application.Interfaces.Jobs;

public interface ISyncCartItemsMarketJob
{
    Task Execute(Guid productId, CancellationToken cancellationToken = default);
}