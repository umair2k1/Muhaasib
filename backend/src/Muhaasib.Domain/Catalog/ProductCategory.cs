namespace Muhaasib.Domain.Catalog;

public static class ProductCategory
{
    public const string NewPhone = "NewPhone";
    public const string UsedPhone = "UsedPhone";
    public const string Accessory = "Accessory";
    public static readonly IReadOnlyList<string> All = new[] { NewPhone, UsedPhone, Accessory };
    public static bool IsValid(string category) => All.Contains(category);
    public static bool IsPhysical(string category) => IsValid(category);
}
