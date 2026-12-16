namespace CartService.Application.Dtos;

public sealed record CartDto(
    Guid CartId,
    Guid BuyerId,
    string Market,
    bool IsAnonymous,
    bool IsEmpty,
    IReadOnlyList<CartItemDto> Items);