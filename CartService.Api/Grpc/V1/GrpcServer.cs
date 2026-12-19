using CartService.Api.Grpc.Mapping;
using CartService.Application.Features.Commands.AddCartItem;
using CartService.Application.Features.Commands.ChangeCartItemQuantity;
using CartService.Application.Features.Commands.ClearCart;
using CartService.Application.Features.Commands.RemoveCartItem;
using CartService.Application.Features.Commands.RemoveUnavailableCartItems;
using CartService.Application.Features.Queries.GetCart;
using Grpc.Core;
using MediatR;
using migApp.Shared.Grpc;
using MigApp.Contracts.Cart.V1;

namespace CartService.Api.Grpc.V1;

internal sealed class GrpcServer(ISender sender) : MigApp.Contracts.Cart.V1.CartService.CartServiceBase
{
    public override async Task<CartResponse> AddCartItem(AddCartItemRequest request, ServerCallContext context)
    {
        var result = await sender.Send(new AddCartItemCommand(
            request.BuyerId.ToGuid(nameof(request.BuyerId)),
            request.VariantId.ToGuid(nameof(request.VariantId)),
            request.Quantity,
            request.Market), context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> ChangeCartItemQuantity(ChangeCartItemQuantityRequest request, ServerCallContext context)
    {
        var result = await sender.Send(new ChangeCartItemQuantityCommand(
            request.BuyerId.ToGuid(nameof(request.BuyerId)),
            request.VariantId.ToGuid(nameof(request.VariantId)),
            request.Quantity), context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> ClearCart(ClearCartRequest request, ServerCallContext context)
    {
        var result = await sender.Send(
            new ClearCartCommand(request.BuyerId.ToGuid(nameof(request.BuyerId))),
            context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> RemoveCartItem(RemoveCartItemRequest request, ServerCallContext context)
    {
        var result = await sender.Send(new RemoveCartItemCommand(
            request.BuyerId.ToGuid(nameof(request.BuyerId)),
            request.VariantId.ToGuid(nameof(request.VariantId))), context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> RemoveUnavailableCartItems(RemoveUnavailableCartItemsRequest request, ServerCallContext context)
    {
        var result = await sender.Send(
            new RemoveUnavailableCartItemsCommand(request.BuyerId.ToGuid(nameof(request.BuyerId))),
            context.CancellationToken);
        result.ThrowIfFailure();

        return await GetCart(request.BuyerId, context.CancellationToken);
    }

    public override async Task<CartResponse> GetCart(GetCartRequest request, ServerCallContext context) =>
        await GetCart(request.BuyerId, context.CancellationToken);

    private async Task<CartResponse> GetCart(
        string buyerId,
        CancellationToken cancellationToken = default) =>
        (await sender.Send(new GetCartQuery(buyerId.ToGuid(nameof(buyerId))), cancellationToken))
            .ThrowIfFailure().ToResponse();
}