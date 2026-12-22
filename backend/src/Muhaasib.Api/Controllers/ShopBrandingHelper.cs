using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Api.Controllers;

public record ResolvedShopBranding(
    string ShopName,
    string? Address,
    string? Phone,
    string? Email,
    string? Gstin,
    byte[]? LogoBytes = null
) : Muhaasib.Infrastructure.Printing.ShopBranding(ShopName, Address, Phone, Email, Gstin, LogoBytes);

public static class ShopBrandingHelper
{
    /// <summary>
    /// Selects the first requested branch ID that the caller is authorized to access,
    /// returning <c>null</c> (tenant-level branding) when none are authorized or omitted.
    /// </summary>
    public static Guid? ResolveAuthorizedBranchId(Guid[]? requestedBranchIds, IAccessScope scope)
    {
        if (requestedBranchIds is null || requestedBranchIds.Length == 0)
            return null;

        if (scope.AllBranches)
            return requestedBranchIds.FirstOrDefault(id => id != Guid.Empty) is var id && id != Guid.Empty ? id : null;

        foreach (var branchId in requestedBranchIds)
        {
            if (branchId != Guid.Empty && scope.BranchIds.Contains(branchId))
                return branchId;
        }

        return null;
    }

    public static async Task<ResolvedShopBranding> ResolveAsync(
        Guid? branchId,
        IAppDbContext db,
        CancellationToken ct,
        IObjectStorageService? storage = null,
        Guid? tenantId = null,
        string? mediaBucket = null)
    {
        var tx = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            if (tenantId.HasValue && tenantId.Value != Guid.Empty)
            {
                await db.ExecuteRawSqlAsync(
                    "SELECT set_config('app.tenant_id', {0}, true)",
                    new object[] { tenantId.Value.ToString() },
                    ct);
            }

            Branch? branch = null;
            if (branchId.HasValue && branchId.Value != Guid.Empty)
            {
                branch = await db.Set<Branch>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Id == branchId.Value, ct);

                if (branch != null && !tenantId.HasValue)
                {
                    tenantId = branch.TenantId;
                    await db.ExecuteRawSqlAsync(
                        "SELECT set_config('app.tenant_id', {0}, true)",
                        new object[] { tenantId.Value.ToString() },
                        ct);
                }
            }

            string? settingValueJson = null;
            if (branchId.HasValue && branchId.Value != Guid.Empty && tenantId.HasValue)
            {
                var branchProfileQuery = from s in db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
                                         where s.TenantId == tenantId.Value && s.BranchId == branchId.Value && (s.Key == "shop_profile" || s.Key == "shop_info")
                                         select s.ValueJson;
                settingValueJson = await branchProfileQuery.FirstOrDefaultAsync(ct);
            }

            if (string.IsNullOrWhiteSpace(settingValueJson) && tenantId.HasValue)
            {
                var tenantProfileQuery = from s in db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
                                         join b in db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on s.BranchId equals b.Id into branchGroup
                                         from b in branchGroup.DefaultIfEmpty()
                                         where s.TenantId == tenantId.Value && b == null && (s.Key == "shop_profile" || s.Key == "shop_info")
                                         select s.ValueJson;
                settingValueJson = await tenantProfileQuery.FirstOrDefaultAsync(ct);
            }

            Tenant? tenant = null;
            if (tenantId.HasValue)
            {
                tenant = await db.Set<Tenant>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct);
            }

            string? shopName = null;
            string? address = null;
            string? phone = null;
            string? email = null;
            string? gstin = null;
            byte[]? logoBytes = null;

            if (!string.IsNullOrWhiteSpace(settingValueJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(settingValueJson);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("shopName", out var sn) || root.TryGetProperty("name", out sn))
                    {
                        shopName = sn.GetString();
                    }
                    if (root.TryGetProperty("address", out var addr))
                    {
                        address = addr.GetString();
                    }
                    if (root.TryGetProperty("phone", out var ph))
                    {
                        phone = ph.GetString();
                    }
                    if (root.TryGetProperty("email", out var em))
                    {
                        email = em.GetString();
                    }
                    if (root.TryGetProperty("gstin", out var gs))
                    {
                        gstin = gs.GetString();
                    }
                    if (root.TryGetProperty("logo", out var logoProp) || root.TryGetProperty("logoBase64", out logoProp))
                    {
                        var logoStr = logoProp.GetString();
                        if (!string.IsNullOrWhiteSpace(logoStr))
                        {
                            try
                            {
                                if (logoStr.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
                                {
                                    var commaIdx = logoStr.IndexOf(',');
                                    if (commaIdx >= 0) logoStr = logoStr[(commaIdx + 1)..];
                                }
                                var raw = Convert.FromBase64String(logoStr);
                                using var img = Image.Load(raw);
                                using var ms = new MemoryStream();
                                await img.SaveAsPngAsync(ms, ct);
                                logoBytes = ms.ToArray();
                            }
                            catch
                            {
                                // fallback on invalid base64
                            }
                        }
                    }
                }
                catch
                {
                    // Graceful fallback on JSON parse issues
                }
            }

            // Check object storage for tenant-uploaded logo if not already extracted from profile
            if (logoBytes == null && tenantId.HasValue && storage != null)
            {
                try
                {
                    var logoKeyQuery = from s in db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
                                       join b in db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on s.BranchId equals b.Id into branchGroup
                                       from b in branchGroup.DefaultIfEmpty()
                                       where s.TenantId == tenantId.Value && b == null && s.Key == "branding.logo_key"
                                       select s.ValueJson;
                    var logoSettingJson = await logoKeyQuery.FirstOrDefaultAsync(ct);

                    string? logoKey = null;
                    if (!string.IsNullOrWhiteSpace(logoSettingJson))
                    {
                        try
                        {
                            logoKey = JsonSerializer.Deserialize<string>(logoSettingJson);
                        }
                        catch
                        {
                            logoKey = logoSettingJson.Trim('"');
                        }
                    }

                    if (string.IsNullOrWhiteSpace(logoKey) && !string.IsNullOrWhiteSpace(settingValueJson))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(settingValueJson);
                            if (doc.RootElement.TryGetProperty("logoUrl", out var lu))
                            {
                                var luStr = lu.GetString();
                                var resolvedMediaBucket = string.IsNullOrWhiteSpace(mediaBucket)
                                    ? "muhaasib-media"
                                    : mediaBucket;
                                var resolvedMediaPrefix = $"{resolvedMediaBucket}/";
                                if (!string.IsNullOrWhiteSpace(luStr))
                                {
                                    logoKey = luStr.StartsWith(resolvedMediaPrefix, StringComparison.OrdinalIgnoreCase)
                                        ? luStr[resolvedMediaPrefix.Length..]
                                        : luStr.StartsWith("muhaasib-media/", StringComparison.OrdinalIgnoreCase)
                                            ? luStr["muhaasib-media/".Length..]
                                            : luStr.StartsWith("storeos-media/", StringComparison.OrdinalIgnoreCase)
                                                ? luStr["storeos-media/".Length..]
                                                : luStr;
                                }
                            }
                        }
                        catch
                        {
                            // fallback on invalid logoUrl
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(logoKey))
                    {
                        var resolvedMediaBucket = string.IsNullOrWhiteSpace(mediaBucket)
                            ? "muhaasib-media"
                            : mediaBucket;
                        var stored = await storage.GetAsync(resolvedMediaBucket, logoKey, ct);
                        if (stored is null && !string.Equals(resolvedMediaBucket, "muhaasib-media", StringComparison.OrdinalIgnoreCase))
                        {
                            stored = await storage.GetAsync("muhaasib-media", logoKey, ct);
                        }
                        stored ??= await storage.GetAsync("storeos-media", logoKey, ct);
                        if (stored != null && stored.Content.Length > 0)
                        {
                            using var img = Image.Load(stored.Content);
                            using var ms = new MemoryStream();
                            await img.SaveAsPngAsync(ms, ct);
                            logoBytes = ms.ToArray();
                        }
                    }
                }
                catch
                {
                    // Graceful fallback if storage is offline or key missing
                }
            }

            var resolvedShopName = !string.IsNullOrWhiteSpace(shopName)
                ? shopName
                : (!string.IsNullOrWhiteSpace(branch?.Name)
                    ? branch.Name
                    : (!string.IsNullOrWhiteSpace(tenant?.Name) ? tenant.Name : "Muhaasib"));

            return new ResolvedShopBranding(
                ShopName: resolvedShopName,
                Address: !string.IsNullOrWhiteSpace(address) ? address : branch?.Address,
                Phone: !string.IsNullOrWhiteSpace(phone) ? phone : branch?.Phone,
                Email: !string.IsNullOrWhiteSpace(email) ? email : branch?.Email,
                Gstin: !string.IsNullOrWhiteSpace(gstin) ? gstin : branch?.Gstin,
                LogoBytes: logoBytes
            );
        }
        finally
        {
            if (tx != null)
            {
                await tx.DisposeAsync();
            }
        }
    }
}
