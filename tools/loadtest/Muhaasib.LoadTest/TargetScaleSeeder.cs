using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Provisioning;
using Npgsql;
using NpgsqlTypes;

namespace Muhaasib.LoadTest;

public sealed record SeededSku(
    Guid ProductId,
    Guid VariantId,
    string Sku,
    string Barcode,
    string SearchTerm,
    decimal SellPrice,
    decimal PurchasePrice,
    bool IsZeroStock);

public sealed record SeededDevice(
    int Index,
    Guid UserId,
    string Email,
    string DeviceId,
    Guid BranchId,
    string BranchCode,
    bool IsOwner,
    string AccessToken);

public sealed record SeededEnvironment(
    Guid TenantId,
    string Subdomain,
    IReadOnlyList<Guid> ShopBranchIds,
    Guid GodownBranchId,
    IReadOnlyList<SeededDevice> Devices,
    IReadOnlyList<SeededSku> Skus,
    IReadOnlyList<Guid> CustomerIds,
    IReadOnlyList<Guid> SupplierIds,
    string OwnerPassword);

public static class TargetScaleSeeder
{
    private static readonly string[] Categories =
    [
        "Smartphones",
        "Audio",
        "Chargers",
        "Cables",
        "Cases",
        "ScreenGuards",
        "Tablets",
        "Wearables",
        "Accessories",
        "Networking"
    ];

    public static async Task<SeededEnvironment> SeedAsync(
        string ownerConnectionString,
        LoadTestOptions options,
        CancellationToken ct)
    {
        var clock = TimeProvider.System.GetUtcNow();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subdomain = $"loadtest-{suffix}";
        var ownerEmail = $"owner@{subdomain}.example";
        var ownerPassword = GenerateRandomPassword();

        var dbOptions = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(ownerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(dbOptions, new NullAccessScope());

        var prov = new ProvisioningService(db);
        var provResult = await prov.ProvisionAsync(new ProvisionRequest(
            Name: $"Muhaasib LoadTest {suffix}",
            Subdomain: subdomain,
            OwnerEmail: ownerEmail,
            OwnerName: "LoadTest Owner",
            BranchCode: "S1",
            BranchName: "Shop 1",
            Gstin: "27AAAAA0000A1Z5",
            Timezone: "Asia/Kolkata",
            OwnerPassword: ownerPassword), ct);

        if (!provResult.Success)
            throw new InvalidOperationException($"Provisioning failed: {provResult.Error}");

        var tenantId = provResult.TenantId;
        var ownerUserId = provResult.OwnerUserId;
        var shopType = await db.LocationTypes.IgnoreQueryFilters()
            .FirstAsync(lt => lt.TenantId == tenantId && lt.Code == LocationTypeCodes.Shop, ct);
        var godownType = await db.LocationTypes.IgnoreQueryFilters()
            .FirstAsync(lt => lt.TenantId == tenantId && lt.Code == LocationTypeCodes.Godown, ct);

        var shopBranches = new List<(Guid Id, string Code)> { (provResult.BranchId, "S1") };
        for (int i = 2; i <= options.ShopCount; i++)
        {
            var code = $"S{i}";
            var branch = Branch.Create(
                tenantId, code, $"Shop {i}",
                locationType: LocationTypeCodes.Shop,
                maintainsCashBalance: shopType.MaintainsCashBalance,
                holdsInventory: shopType.HoldsInventory,
                locationTypeId: shopType.Id);
            await db.Branches.AddAsync(branch, ct);
            shopBranches.Add((branch.Id, code));
        }

        var godown = Branch.Create(
            tenantId, "GD1", "Central Godown",
            locationType: LocationTypeCodes.Godown,
            maintainsCashBalance: godownType.MaintainsCashBalance,
            holdsInventory: godownType.HoldsInventory,
            locationTypeId: godownType.Id);
        await db.Branches.AddAsync(godown, ct);

        var categoryEntities = Categories
            .Select(name => ProductCategory.Create(tenantId, name, $"{name} catalog", clock))
            .ToList();
        await db.ProductCategories.AddRangeAsync(categoryEntities, ct);

        var workerRole = await db.Roles.IgnoreQueryFilters()
            .FirstAsync(r => r.TenantId == tenantId && r.Name == StandardRoles.Worker, ct);

        var hasher = new Argon2PasswordHasher();
        var workerPasswordHash = hasher.Hash(ownerPassword);

        var allLocationIds = shopBranches.Select(s => s.Id).Append(godown.Id).ToList();

        // Owner also gets UserBranch entries for all shops + godown
        foreach (var locId in allLocationIds.Skip(1))
        {
            await db.UserBranches.AddAsync(UserBranch.Create(ownerUserId, locId, isDefault: false), ct);
        }

        var deviceUsers = new List<(int Index, Guid UserId, string Email, Guid BranchId, string BranchCode, bool IsOwner)>
        {
            (0, ownerUserId, ownerEmail, shopBranches[0].Id, shopBranches[0].Code, true)
        };

        for (int i = 1; i < options.DeviceCount; i++)
        {
            var assignedShop = shopBranches[i % shopBranches.Count];
            var email = $"worker{i}@{subdomain}.example";
            var user = User.Create(tenantId, email, workerPasswordHash, $"Worker {i}");
            await db.Users.AddAsync(user, ct);

            for (int b = 0; b < allLocationIds.Count; b++)
            {
                await db.UserBranches.AddAsync(
                    UserBranch.Create(user.Id, allLocationIds[b], isDefault: allLocationIds[b] == assignedShop.Id), ct);
            }

            deviceUsers.Add((i, user.Id, email, assignedShop.Id, assignedShop.Code, false));
        }

        var enrolledDevices = new List<(int Index, string DeviceId)>();
        foreach (var du in deviceUsers)
        {
            var devId = $"LOAD-DEV-{du.Index + 1:D2}";
            var dev = Device.RequestEnrollment(tenantId, devId, $"LoadTest Device {du.Index + 1}", "android", du.UserId, clock);
            dev.Approve(ownerUserId, approverDeviceId: "LOAD-BOOTSTRAP", clock);
            await db.Devices.AddAsync(dev, ct);
            enrolledDevices.Add((du.Index, devId));
        }

        await db.SaveChangesAsync(ct);

        // Assign tenant-wide Worker role via raw SQL (composite key nullable branch_id)
        foreach (var du in deviceUsers.Where(d => !d.IsOwner))
        {
            await db.ExecuteRawSqlAsync(
                "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
                new object[] { du.UserId, workerRole.Id }, ct);
        }

        // Bulk seed catalog, stock, cost pools, customers, and suppliers via Npgsql binary COPY.
        var skus = new List<SeededSku>(options.SkuCount);
        var customerIds = new List<Guid>(options.CustomerCount);
        var supplierIds = new List<Guid>(options.SupplierCount);
        var zeroStockStart = Math.Max(0, options.SkuCount - 50);

        await using var conn = new NpgsqlConnection(ownerConnectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // 1. Products
        var productRows = new List<(Guid ProductId, Guid VariantId, string Name, string Category, Guid CategoryId, string Sku, string Barcode, decimal SellPrice, decimal PurchasePrice, bool IsZeroStock)>(options.SkuCount);
        for (int i = 0; i < options.SkuCount; i++)
        {
            var cat = categoryEntities[i % categoryEntities.Count];
            var basePrice = 100m + ((i % 250) * 15m);
            var purchasePrice = decimal.Round(basePrice * 0.72m, 2);
            var skuCode = $"SKU-{i + 1:D5}";
            var barcode = $"8901234{i + 1:D6}";
            var name = $"{cat.Name} Model {i + 1:D5}";
            bool isZeroStock = i >= zeroStockStart;
            var pid = Guid.NewGuid();
            var vid = Guid.NewGuid();

            productRows.Add((pid, vid, name, cat.Name, cat.Id, skuCode, barcode, basePrice, purchasePrice, isZeroStock));
            skus.Add(new SeededSku(pid, vid, skuCode, barcode, $"Model {i + 1:D5}", basePrice, purchasePrice, isZeroStock));
        }

        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY products (id, tenant_id, name, category_id, category, sell_price, purchase_price, gst_rate, is_taxable, hsn_code, attribute_values, is_active, is_serialized, requires_serial_for_warranty, created_at) FROM STDIN (FORMAT BINARY)", ct))
        {
            foreach (var r in productRows)
            {
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(r.ProductId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.Name, NpgsqlDbType.Text, ct);
                await writer.WriteAsync(r.CategoryId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.Category, NpgsqlDbType.Varchar, ct);
                await writer.WriteAsync(r.SellPrice, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync(r.PurchasePrice, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync(18m, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync(true, NpgsqlDbType.Boolean, ct);
                await writer.WriteAsync("8517", NpgsqlDbType.Text, ct);
                await writer.WriteAsync("{}", NpgsqlDbType.Jsonb, ct);
                await writer.WriteAsync(true, NpgsqlDbType.Boolean, ct);
                await writer.WriteAsync(false, NpgsqlDbType.Boolean, ct);
                await writer.WriteAsync(false, NpgsqlDbType.Boolean, ct);
                await writer.WriteAsync(clock, NpgsqlDbType.TimestampTz, ct);
            }
            await writer.CompleteAsync(ct);
        }

        // 2. Variants
        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY product_variants (id, tenant_id, product_id, sku, name, sell_price, purchase_price, attribute_values, is_default, is_active, created_at) FROM STDIN (FORMAT BINARY)", ct))
        {
            foreach (var r in productRows)
            {
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(r.VariantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.ProductId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.Sku, NpgsqlDbType.Varchar, ct);
                await writer.WriteAsync("Standard", NpgsqlDbType.Varchar, ct);
                await writer.WriteAsync(r.SellPrice, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync(r.PurchasePrice, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync("{}", NpgsqlDbType.Jsonb, ct);
                await writer.WriteAsync(true, NpgsqlDbType.Boolean, ct);
                await writer.WriteAsync(true, NpgsqlDbType.Boolean, ct);
                await writer.WriteAsync(clock, NpgsqlDbType.TimestampTz, ct);
            }
            await writer.CompleteAsync(ct);
        }

        // 3. Barcodes
        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY product_barcodes (id, tenant_id, product_id, product_variant_id, barcode, normalized_barcode, barcode_type, format, is_primary, created_at, created_by_user_id) FROM STDIN (FORMAT BINARY)", ct))
        {
            foreach (var r in productRows)
            {
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(Guid.NewGuid(), NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.ProductId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.VariantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.Barcode, NpgsqlDbType.Varchar, ct);
                await writer.WriteAsync(r.Barcode, NpgsqlDbType.Varchar, ct);
                await writer.WriteAsync(BarcodeTypes.Manufacturer, NpgsqlDbType.Varchar, ct);
                await writer.WriteAsync(BarcodeFormats.Ean13, NpgsqlDbType.Varchar, ct);
                await writer.WriteAsync(true, NpgsqlDbType.Boolean, ct);
                await writer.WriteAsync(clock, NpgsqlDbType.TimestampTz, ct);
                await writer.WriteAsync(ownerUserId, NpgsqlDbType.Uuid, ct);
            }
            await writer.CompleteAsync(ct);
        }

        // 4. Branch inventory (all shops + godown)
        const int initialQtyPerLocation = 500;
        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY branch_inventory (id, tenant_id, branch_id, product_id, product_variant_id, stock_qty, in_transit_qty, damaged_qty, cost_price, low_stock_threshold) FROM STDIN (FORMAT BINARY)", ct))
        {
            foreach (var r in productRows)
            {
                int qty = r.IsZeroStock ? 0 : initialQtyPerLocation;
                foreach (var locId in allLocationIds)
                {
                    await writer.StartRowAsync(ct);
                    await writer.WriteAsync(Guid.NewGuid(), NpgsqlDbType.Uuid, ct);
                    await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                    await writer.WriteAsync(locId, NpgsqlDbType.Uuid, ct);
                    await writer.WriteAsync(r.ProductId, NpgsqlDbType.Uuid, ct);
                    await writer.WriteAsync(r.VariantId, NpgsqlDbType.Uuid, ct);
                    await writer.WriteAsync(qty, NpgsqlDbType.Integer, ct);
                    await writer.WriteAsync(0, NpgsqlDbType.Integer, ct);
                    await writer.WriteAsync(0, NpgsqlDbType.Integer, ct);
                    await writer.WriteAsync(r.PurchasePrice, NpgsqlDbType.Numeric, ct);
                    await writer.WriteAsync(3, NpgsqlDbType.Integer, ct);
                }
            }
            await writer.CompleteAsync(ct);
        }

        // 5. Inventory cost pools (business-wide pooled WAC)
        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY inventory_cost_pools (id, tenant_id, product_id, product_variant_id, total_qty, average_unit_cost, last_recognized_unit_cost, updated_at) FROM STDIN (FORMAT BINARY)", ct))
        {
            foreach (var r in productRows)
            {
                int pooledQty = r.IsZeroStock ? 0 : initialQtyPerLocation * allLocationIds.Count;
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(Guid.NewGuid(), NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.ProductId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(r.VariantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(pooledQty, NpgsqlDbType.Integer, ct);
                await writer.WriteAsync(r.PurchasePrice, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync(r.PurchasePrice, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync(clock, NpgsqlDbType.TimestampTz, ct);
            }
            await writer.CompleteAsync(ct);
        }

        // 6. Customers
        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY customers (id, tenant_id, name, phone, labels, total_purchases, created_at) FROM STDIN (FORMAT BINARY)", ct))
        {
            for (int i = 0; i < options.CustomerCount; i++)
            {
                var cid = Guid.NewGuid();
                customerIds.Add(cid);
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(cid, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync($"Customer {i + 1:D4}", NpgsqlDbType.Text, ct);
                await writer.WriteAsync($"98000{i + 1:D5}", NpgsqlDbType.Text, ct);
                await writer.WriteAsync("[]", NpgsqlDbType.Jsonb, ct);
                await writer.WriteAsync(0m, NpgsqlDbType.Numeric, ct);
                await writer.WriteAsync(clock, NpgsqlDbType.TimestampTz, ct);
            }
            await writer.CompleteAsync(ct);
        }

        // 7. Suppliers
        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY suppliers (id, tenant_id, name, phone, brand_or_category, created_at) FROM STDIN (FORMAT BINARY)", ct))
        {
            for (int i = 0; i < options.SupplierCount; i++)
            {
                var sid = Guid.NewGuid();
                supplierIds.Add(sid);
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(sid, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, ct);
                await writer.WriteAsync($"Supplier {i + 1:D2}", NpgsqlDbType.Text, ct);
                await writer.WriteAsync($"97000{i + 1:D5}", NpgsqlDbType.Text, ct);
                await writer.WriteAsync(Categories[i % Categories.Length], NpgsqlDbType.Text, ct);
                await writer.WriteAsync(clock, NpgsqlDbType.TimestampTz, ct);
            }
            await writer.CompleteAsync(ct);
        }

        await tx.CommitAsync(ct);

        // Update PostgreSQL planner statistics so benchmark queries reflect production-like plans.
        await using (var analyzeCmd = new NpgsqlCommand("ANALYZE;", conn))
        {
            await analyzeCmd.ExecuteNonQueryAsync(ct);
        }

        // Mint real signed JWTs matching JwtTokenService.IssueAccessToken claims.
        var devLookup = enrolledDevices.ToDictionary(d => d.Index, d => d.DeviceId);
        var devices = deviceUsers.Select(du =>
        {
            var deviceId = devLookup[du.Index];
            var perms = du.IsOwner ? PermissionCatalog.All : StandardRoles.DefaultWorkerPermissions;
            var token = MintJwt(options, du.UserId, tenantId, perms, tokenVersion: 1, du.IsOwner, deviceId, clock);
            return new SeededDevice(du.Index, du.UserId, du.Email, deviceId, du.BranchId, du.BranchCode, du.IsOwner, token);
        }).ToList();

        return new SeededEnvironment(
            TenantId: tenantId,
            Subdomain: subdomain,
            ShopBranchIds: shopBranches.Select(s => s.Id).ToList(),
            GodownBranchId: godown.Id,
            Devices: devices,
            Skus: skus,
            CustomerIds: customerIds,
            SupplierIds: supplierIds,
            OwnerPassword: ownerPassword);
    }

    private static string MintJwt(
        LoadTestOptions options,
        Guid userId,
        Guid tenantId,
        IEnumerable<string> permissions,
        int tokenVersion,
        bool isOwner,
        string deviceId,
        DateTimeOffset now)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new("sub", userId.ToString()),
            new("tenant_id", tenantId.ToString()),
            new("all_branches", "true"),
            new("is_owner", isOwner ? "true" : "false"),
            new("token_version", tokenVersion.ToString()),
            new("device_id", deviceId)
        };
        foreach (var perm in permissions)
            claims.Add(new Claim("perm", perm));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.JwtSigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: options.JwtIssuer,
            audience: options.JwtAudience,
            claims: claims,
            expires: now.AddHours(2).UtcDateTime,
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static string GenerateRandomPassword()
    {
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(18);
        return $"Lt!{Convert.ToBase64String(bytes)}9a";
    }
}
