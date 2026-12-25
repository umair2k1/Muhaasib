namespace Muhaasib.Domain.Inventory;

public readonly record struct StockValuationLine(string Category, decimal Qty, decimal PurchasePrice, decimal SellPrice);
