using CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot.UpdateProductSnapshotMarkets;
using MassTransit;
using MediatR;
using migApp.Shared.Messaging.IntegrationEvents.Products;

namespace CartService.Infrastructure.Messaging.Consumers.Product;

public sealed class ProductMarketsChangedIntegrationEventConsumer(ISender sender) : IConsumer<ProductMarketsChangedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<ProductMarketsChangedIntegrationEvent> context) =>
        await sender.Send(new UpdateProductSnapshotMarketsCommand(
            context.Message.ProductId,
            context.Message.Markets,
            context.Message.Version), context.CancellationToken);
}