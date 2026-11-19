using CartService.Application.Interfaces.Data;
using CartService.Application.Interfaces.Metrics;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Application.Features.IntegrationEventHandlers.Cart.CreateCart;

public sealed class CreateCartCommandHandler(
    IAppDbContext context,
    ICartMetrics metrics,
    ILogger<CreateCartCommandHandler> logger,
    TimeProvider timeProvider) : IRequestHandler<CreateCartCommand>
{
    public async Task Handle(CreateCartCommand request, CancellationToken cancellationToken)
    {
        var exists = await context.Carts.AnyAsync(c => c.BuyerId == request.BuyerId, cancellationToken);

        if (exists)
            return;

        var marketResult = Market.Create(request.Market);
        if (marketResult.IsFailure)
        {
            logger.LogWarning(
               "Failed to create Market from code {MarketCode}. Error: {Error}",
               request.Market,
               marketResult.Error);
            return;
        }

        var cart = Domain.Models.Cart.Create(
            request.BuyerId,
            marketResult.Value,
            isAnonymous: false,
            timeProvider.GetUtcNow());

        context.Carts.Add(cart);

        await context.SaveChangesAsync(cancellationToken);

        metrics.RecordCartCreated();
    }
}