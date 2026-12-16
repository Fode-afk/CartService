using CartService.Domain.Snapshots;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CartService.FunctionalTests.Messaging;

public abstract class MessagingTestBase(ApiFixture api) : ApiTestBase(api)
{
    private readonly ITestHarness _harness = api.Services.GetRequiredService<ITestHarness>();

    protected async Task PublishAndWaitAsync<T>(T message, Func<T, bool> isThis) where T : class
    {
        await _harness.Start();
    
        var messageId = Guid.NewGuid();
        await _harness.Bus.Publish(message, ctx => ctx.MessageId = messageId);
    
        (await _harness.Consumed.Any<T>(x => x.Context.MessageId == messageId))
            .Should().BeTrue("сообщение должно дойти до зарегистрированного consumer'а");
        
        (await _harness.Published.Any<Fault<T>>(x => isThis(x.Context.Message.Message)))
            .Should().BeFalse("consumer не должен падать");
    }

    protected static async Task EventuallyAsync(Func<Task> assertion, int timeoutSeconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);

        while (true)
        {
            try { await assertion(); return; }
            catch when (DateTime.UtcNow < deadline) { await Task.Delay(50); }
        }
    }

    protected async Task<List<ProductVariantSnapshot>> VariantSnapshotsAsync(Guid variantId)
    {
        await using var context = Db.CreateContext();
        return await context.ProductVariantSnapshots.IgnoreQueryFilters().AsNoTracking()
            .Where(v => v.ProductVariantId == variantId).ToListAsync();
    }
}