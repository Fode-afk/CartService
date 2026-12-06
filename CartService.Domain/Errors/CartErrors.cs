using migApp.Shared.Results;

namespace CartService.Domain.Errors;

public static class CartErrors
{
    public static Error DistinctItemsLimitReached(int maxDistinctItems) =>
        Error.FailedPrecondition(CartErrorCodes.DistinctItemsLimitReached,
            $"Distinct items limit: {maxDistinctItems} reached.",
            ErrorMetadata.Max(maxDistinctItems));

    public static Error NotFound() =>
        Error.NotFound(CartErrorCodes.NotFound,
            "Cart not found.");

    public static Error NotAvailableInMarket() =>
        Error.FailedPrecondition(CartErrorCodes.NotAvailableInMarket,
            "Product is not available in user's market.");

    public static Error Conflict() =>
        Error.Aborted(CartErrorCodes.Conflict,
            "Conflict during save changes.");

    public static Error NotAnonymous() =>
        Error.FailedPrecondition(CartErrorCodes.NotAnonymous,
            "Cart is not anonymous.");
}

public static class CartErrorCodes
{
    public const string DistinctItemsLimitReached = "Cart.DistinctItemsLimitReached";
    public const string NotFound = "Cart.NotFound";
    public const string NotAvailableInMarket = "Cart.NotAvailableInMarket";
    public const string Conflict = "Cart.Conflict";
    public const string NotAnonymous = "Cart.NotAnonymous";
    public const string InvalidId = "Cart.InvalidId";
}
