namespace Muhaasib.Domain.Identity;

/// <summary>
/// Canonical Muhaasib role definitions per requirements §4.3:
/// - Owner: multiple family owners with an equal full-permission baseline across all locations.
/// - Worker: cross-shop operational staff governed by an owner-editable permission matrix.
/// </summary>
public static class StandardRoles
{
    public const string Owner = "Owner";
    public const string Worker = "Worker";

    public static readonly IReadOnlyList<string> All =
    [
        Owner,
        Worker
    ];

    public static readonly IReadOnlyList<string> DefaultWorkerPermissions =
    [
        PermissionCatalog.PosCheckout,
        PermissionCatalog.SalesDiscountApply,
        PermissionCatalog.SalesReadAnyBranch,
        PermissionCatalog.InventoryManage,
        PermissionCatalog.PurchasesManage,
        PermissionCatalog.ExpensesManage,
        PermissionCatalog.WasooliCollect
    ];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> RolePermissions =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [Owner] = PermissionCatalog.All,
            [Worker] = DefaultWorkerPermissions
        };
}
