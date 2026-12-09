using CartService.Application.Features.IntegrationEventHandlers.ProductSnapshot;
using MassTransit;
using MediatR;
using migApp.Shared.Messaging.IntegrationEvents.Products;

namespace CartService.Infrastructure.Messaging.Consumers;

public sealed class ProductSnapshotConsumers(ISender sender) :
    IConsumer<ProductCreatedIntegrationEvent>,
    IConsumer<ProductArchivedIntegrationEvent>,
    IConsumer<ProductBlockedIntegrationEvent>,
    IConsumer<ProductDeletedIntegrationEvent>,
    IConsumer<ProductMarketsChangedIntegrationEvent>,
    IConsumer<ProductPublishedIntegrationEvent>,
    IConsumer<ProductPublishRejectedIntegrationEvent>,
    IConsumer<ProductPublishSubmissionWithdrawnIntegrationEvent>,
    IConsumer<ProductRestoredIntegrationEvent>,
    IConsumer<ProductSubmittedForPublishIntegrationEvent>,
    IConsumer<ProductSuspendedIntegrationEvent>,
    IConsumer<ProductUnblockedIntegrationEvent>,
    IConsumer<ProductUnpublishedIntegrationEvent>,
    IConsumer<ProductUnsuspendedIntegrationEvent>
{
    public Task Consume(ConsumeContext<ProductCreatedIntegrationEvent> context) =>
        sender.Send(new AddProductSnapshotCommand(
            context.Message.ProductId,
            context.Message.VendorId, 
            context.Message.IsVisiblePublicly,
            context.Message.Version), context.CancellationToken);

    public Task Consume(ConsumeContext<ProductArchivedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId,
            context.Message.IsVisiblePublicly, 
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductBlockedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId, 
            context.Message.IsVisiblePublicly, 
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductDeletedIntegrationEvent> context) =>
        sender.Send(new DeleteProductSnapshotCommand(context.Message.ProductId, context.Message.Version), context.CancellationToken);

    public Task Consume(ConsumeContext<ProductMarketsChangedIntegrationEvent> context) =>
        sender.Send(new UpdateProductSnapshotMarketsCommand(
            context.Message.ProductId,
            context.Message.Markets,
            context.Message.Version), context.CancellationToken);

    public Task Consume(ConsumeContext<ProductPublishedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId,
            context.Message.IsVisiblePublicly,
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductPublishRejectedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId, 
            context.Message.IsVisiblePublicly, 
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductPublishSubmissionWithdrawnIntegrationEvent> context) =>
        Update(
            context.Message.ProductId, 
            context.Message.IsVisiblePublicly,
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductRestoredIntegrationEvent> context) =>
        Update(
            context.Message.ProductId,
            context.Message.IsVisiblePublicly, 
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductSubmittedForPublishIntegrationEvent> context) =>
        Update(
            context.Message.ProductId, 
            context.Message.IsVisiblePublicly,
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductSuspendedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId, 
            context.Message.IsVisiblePublicly, 
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductUnblockedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId,
            context.Message.IsVisiblePublicly, 
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductUnpublishedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId,
            context.Message.IsVisiblePublicly,
            context.Message.Version, context.CancellationToken);

    public Task Consume(ConsumeContext<ProductUnsuspendedIntegrationEvent> context) =>
        Update(
            context.Message.ProductId,
            context.Message.IsVisiblePublicly,
            context.Message.Version, context.CancellationToken);

    private Task Update(Guid id, bool isVisiblePublicly, long version, CancellationToken cancellationToken) =>
        sender.Send(new UpdateProductSnapshotCommand(id, isVisiblePublicly, version), cancellationToken);
}
