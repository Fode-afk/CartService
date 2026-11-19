using CartService.Api.Grpc.Mapping;
using CartService.Api.Grpc.V1.Protos;
using CartService.Application.Features.Commands.AddCartItem;
using CartService.Application.Features.Commands.ChangeCartItemQuantity;
using CartService.Application.Features.Commands.ClearCart;
using CartService.Application.Features.Commands.RemoveCartItem;
using CartService.Application.Features.Commands.RemoveUnavailableCartItems;
using CartService.Application.Features.Queries.GetCart;
using Grpc.Core;
using MediatR;
using migApp.Shared.Grpc;

namespace CartService.Api.Grpc.V1;

internal sealed class GrpcServer(ISender sender) : Protos.CartService.CartServiceBase
{
    public override async Task<CartResponse> AddCartItem(AddCartItemRequest request, ServerCallContext context)
    {
        var result = await sender.Send(new AddCartItemCommand(
            Guid.Parse(request.BuyerId),
            Guid.Parse(request.VariantId),
            request.Quantity,
            request.Market), context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> ChangeCartItemQuantity(ChangeCartItemQuantityRequest request, ServerCallContext context)
    {
        var result = await sender.Send(new ChangeCartItemQuantityCommand(
           Guid.Parse(request.BuyerId),
           Guid.Parse(request.VariantId),
           request.Quantity), context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> ClearCart(ClearCartRequest request, ServerCallContext context)
    {
        var result = await sender.Send(
            new ClearCartCommand(Guid.Parse(request.BuyerId)),
            context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> RemoveCartItem(RemoveCartItemRequest request, ServerCallContext context)
    {
        var result = await sender.Send(new RemoveCartItemCommand(
          Guid.Parse(request.BuyerId),
          Guid.Parse(request.VariantId)), context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> RemoveUnavailableCartItems(RemoveUnavailableCartItemsRequest request, ServerCallContext context)
    {
        var result = await sender.Send(
            new RemoveUnavailableCartItemsCommand(Guid.Parse(request.BuyerId)),
            context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> GetCart(GetCartRequest request, ServerCallContext context) =>
        await GetCart(request.BuyerId, context.CancellationToken);

    private async Task<CartResponse> GetCart(
        string buyerId,
        CancellationToken cancellationToken = default) =>
        (await sender.Send(new GetCartQuery(Guid.Parse(buyerId)), cancellationToken))
            .ThrowIfFailure().ToResponse();
}