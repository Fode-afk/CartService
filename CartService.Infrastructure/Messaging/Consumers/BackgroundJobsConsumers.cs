using CartService.Application.Interfaces.Jobs;
using CartService.Application.Messaging;
using Hangfire;
using MassTransit;

namespace CartService.Infrastructure.Messaging.Consumers;

public sealed class BackgroundJobsConsumers(IBackgroundJobClient backgroundJobClient) :
    IConsumer<SuspendProductCartItemsRequested>,
    IConsumer<SyncCartItemsMarketRequested>,
    IConsumer<SuspendInventoryCartItemRequested>
{
    public Task Consume(ConsumeContext<SuspendProductCartItemsRequested> context)
    {
        backgroundJobClient.Enqueue<ISuspendProductCartItemsJob>(
            job => job.Execute(context.Message.ProductId, CancellationToken.None));
        return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<SyncCartItemsMarketRequested> context)
    {
        backgroundJobClient.Enqueue<ISyncCartItemsMarketJob>(
            job => job.Execute(context.Message.ProductId, CancellationToken.None));
        return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<SuspendInventoryCartItemRequested> context)
    {
        backgroundJobClient.Enqueue<ISuspendInventoryCartItemJob>(
            job => job.Execute(context.Message.ProductVariantId, CancellationToken.None));
        return Task.CompletedTask;
    }
}