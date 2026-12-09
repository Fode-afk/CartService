using CartService.Application.Features.IntegrationEventHandlers.ProductVariantSnapshot;
using MassTransit;
using MediatR;
using migApp.Shared.Messaging.IntegrationEvents.ProductVariants;

namespace CartService.Infrastructure.Messaging.Consumers;

public sealed class ProductVariantSnapshotConsumers(ISender sender) :
    IConsumer<ProductVariantCreatedIntegrationEvent>,
    IConsumer<ProductVariantDeletedIntegrationEvent>
{
    public Task Consume(ConsumeContext<ProductVariantCreatedIntegrationEvent> context) =>
        sender.Send(new AddProductVariantSnapshotCommand(
            context.Message.ProductVariantId,
            context.Message.ProductId,
            context.Message.Version), context.CancellationToken);

    public Task Consume(ConsumeContext<ProductVariantDeletedIntegrationEvent> context) =>
        sender.Send(new DeleteProductVariantSnapshotCommand(
            context.Message.ProductVariantId,
            context.Message.Version), context.CancellationToken);
}