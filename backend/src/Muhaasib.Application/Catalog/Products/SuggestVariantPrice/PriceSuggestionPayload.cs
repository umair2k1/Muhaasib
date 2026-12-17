namespace Muhaasib.Application.Catalog.Products.SuggestVariantPrice;

public record PriceSuggestionPayload(
    decimal? SellPrice,
    decimal? WholesalePrice,
    decimal? MinimumSellingPrice);
