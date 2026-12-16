using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace CartService.Infrastructure.Messaging;

internal static class ConcurrencyRetryConfiguration
{
    public static void UseConcurrencyRetry(this IConsumePipeConfigurator configurator) =>
        configurator.UseMessageRetry(r =>
        {
            r.Handle<DbUpdateConcurrencyException>();
            r.Intervals(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(150));
        });
}
