namespace Muhaasib.Domain.Inventory;

public static class ImeiStatus
{
    public const string InStock = "InStock";
    public const string Sold = "Sold";
    public const string ReturnedToSupplier = "ReturnedToSupplier";
    public const string InTransit = "InTransit";
    public const string Damaged = "Damaged";
    public const string Shortage = "Shortage";
    public static readonly IReadOnlyList<string> All = new[] { InStock, Sold, ReturnedToSupplier, InTransit, Damaged, Shortage };
}
