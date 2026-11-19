using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using migApp.Shared.Domain.ValueObjects;

namespace CartService.Infrastructure.Data.Converters;

internal sealed class MarketConverter() : ValueConverter<Market, string>(
    m => m.Code,
    s => Market.Create(s).Value);
