using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory.Discrepancies;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.Dashboard;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Inventory;

[Collection("postgres")]
public class PendingStockDiscrepancyIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _workerId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();

    private Guid _zeroStockProductId;
    private Guid _noInventoryRowProductId;
    private Guid _partialStockProductId;
    private string _ownerToken = string.Empty;
    private string _workerToken = string.Empty;
    private readonly string _deviceId = "dev-disc-" + Guid.NewGuid().ToString("N")[..8];

    public PendingStockDiscrepancyIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("Password123!");
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Discrepancy Test Tenant", subdomain: "disc-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "DS1", "Main Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var zeroProd = Product.Create(_tenantId, "USB Cable", "Accessories", 300m, 150m, 18m, "85444299");
        var noRowProd = Product.Create(_tenantId, "Screen Guard", "Accessories", 200m, 80m, 18m, "70071900");
        var partialProd = Product.Create(_tenantId, "Power Bank", "Accessories", 1500m, 900m, 18m, "85076000");
        db.Products.AddRange(zeroProd, noRowProd, partialProd);
        await db.SaveChangesAsync();

        _zeroStockProductId = zeroProd.Id;
        _noInventoryRowProductId = noRowProd.Id;
        _partialStockProductId = partialProd.Id;

        var zeroInv = BranchInventory.Create(_tenantId, _branchId, _zeroStockProductId);
        // Stock starts at 0
        var partialInv = BranchInventory.Create(_tenantId, _branchId, _partialStockProductId);
        partialInv.IncreaseStock(2, 900m);
        db.BranchInventories.AddRange(zeroInv, partialInv);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Cashier", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.AddRange(ownerRole, workerRole);
        db.RolePermissions.Add(RolePermission.Create(_workerRoleId, PermissionCatalog.PosCheckout));

        var owner = User.Create(_tenantId, $"owner-{_tenantId:N}@disc.test", passwordHash, "Disc Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker = User.Create(_tenantId, $"worker-{_tenantId:N}@disc.test", passwordHash, "Disc Worker");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerId);
        db.Users.AddRange(owner, worker);

        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_workerId, _workerRoleId, _branchId));
        db.UserBranches.AddRange(
            UserBranch.Create(_ownerId, _branchId, isDefault: true),
            UserBranch.Create(_workerId, _branchId, isDefault: true));

        var device = Device.CreateApprovedBootstrap(_tenantId, _deviceId, "Counter Phone", DevicePlatform.Android, _ownerId, TimeProvider.System.GetUtcNow());
        db.Devices.Add(device);

        await db.SaveChangesAsync();

        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, NULL);", conn);
            cmd.Parameters.AddWithValue("uId", _ownerId);
            cmd.Parameters.AddWithValue("rId", _ownerRoleId);
            await cmd.ExecuteNonQueryAsync();
        }

        await _fixture.ApplyPostMigrateAsync();

        _ownerToken = await LoginAsync($"owner-{_tenantId:N}@disc.test", "Password123!");
        _workerToken = await LoginAsync($"worker-{_tenantId:N}@disc.test", "Password123!");
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT public.delete_tenant_data_for_restore(@tid); DELETE FROM public.tenants WHERE id = @tid;";
        cmd.Parameters.AddWithValue("tid", _tenantId);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<string> LoginAsync(string email, string password)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email, password, tenantSubdomain = "disc-" + _tenantId.ToString("N")[..8] })
        };
        req.Headers.Add("X-Device-Id", _deviceId);
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private HttpRequestMessage CreateAuthedRequest(HttpMethod method, string url, string token, object? body = null, bool idempotent = false, bool offlineSync = false, string? operationId = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", _deviceId);
        if (idempotent)
            req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        if (offlineSync)
            req.Headers.Add("X-Offline-Sync", "true");
        if (operationId is not null)
            req.Headers.Add("X-Operation-Id", operationId);
        if (body is not null)
            req.Content = JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task EndToEnd_ZeroStockAndPartialAndOfflineSync_DiscrepancyLifecycle_AndReports()
    {
        // 1. Online zero-stock sale (product has branch_inventory row with stock_qty = 0)
        var opId1 = "op-online-" + Guid.NewGuid().ToString("N")[..8];
        var zeroSaleReq = CreateAuthedRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _workerToken,
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_zeroStockProductId, 2, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Walk In 1",
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 600m) },
                Description: "Zero stock online"),
            idempotent: true,
            operationId: opId1);
        var zeroSaleRes = await _client.SendAsync(zeroSaleReq);
        zeroSaleRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var zeroSale = await zeroSaleRes.Content.ReadFromJsonAsync<CheckoutResult>();
        zeroSale!.HasStockDiscrepancies.Should().BeTrue();
        zeroSale.PendingStockDiscrepancies.Should().HaveCount(1);
        zeroSale.PendingStockDiscrepancies![0].AvailableQtyBeforeSale.Should().Be(0);
        zeroSale.PendingStockDiscrepancies[0].ShortageQty.Should().Be(2);
        zeroSale.PendingStockDiscrepancies[0].IsOfflineSync.Should().BeFalse();

        var discId1 = zeroSale.PendingStockDiscrepancies[0].DiscrepancyId;

        // 2. Offline sync stock collision on partial stock (2 available, 5 requested -> clamps to 0, shortage 3)
        var opId2 = "op-offline-" + Guid.NewGuid().ToString("N")[..8];
        var offlineSaleReq = CreateAuthedRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _workerToken,
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_partialStockProductId, 5, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Offline Buyer",
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 7500m) },
                Description: "Offline sync collision"),
            idempotent: true,
            offlineSync: true,
            operationId: opId2);
        var offlineSaleRes = await _client.SendAsync(offlineSaleReq);
        offlineSaleRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var offlineSale = await offlineSaleRes.Content.ReadFromJsonAsync<CheckoutResult>();
        offlineSale!.HasStockDiscrepancies.Should().BeTrue();
        offlineSale.PendingStockDiscrepancies.Should().HaveCount(1);
        offlineSale.PendingStockDiscrepancies![0].AvailableQtyBeforeSale.Should().Be(2);
        offlineSale.PendingStockDiscrepancies[0].ShortageQty.Should().Be(3);
        offlineSale.PendingStockDiscrepancies[0].IsOfflineSync.Should().BeTrue();

        var discId2 = offlineSale.PendingStockDiscrepancies[0].DiscrepancyId;

        // 3. Sale when NO branch_inventory row exists yet -> succeeds, shortage = qty, does not create negative stock
        var noRowSaleReq = CreateAuthedRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _workerToken,
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_noInventoryRowProductId, 1, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "No Row Buyer",
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 200m) },
                Description: "No inventory row yet"),
            idempotent: true);
        var noRowSaleRes = await _client.SendAsync(noRowSaleReq);
        noRowSaleRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var noRowSale = await noRowSaleRes.Content.ReadFromJsonAsync<CheckoutResult>();
        noRowSale!.HasStockDiscrepancies.Should().BeTrue();
        var discId3 = noRowSale.PendingStockDiscrepancies![0].DiscrepancyId;

        // 4. Verify operational list + filters
        var listRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Get,
            "/api/inventory/discrepancies?status=Pending",
            _ownerToken));
        listRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = await listRes.Content.ReadFromJsonAsync<PagedResult<PendingStockDiscrepancyDto>>();
        list!.TotalCount.Should().Be(3);

        var offlineListRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Get,
            "/api/inventory/discrepancies?isOfflineSync=true",
            _ownerToken));
        var offlineList = await offlineListRes.Content.ReadFromJsonAsync<PagedResult<PendingStockDiscrepancyDto>>();
        offlineList!.TotalCount.Should().Be(1);
        offlineList.Items[0].Id.Should().Be(discId2);
        offlineList.Items[0].DeviceId.Should().Be(_deviceId);
        offlineList.Items[0].OperationId.Should().Be(opId2);

        // 5. Verify unresolved discrepancies appear in daily closing report and dashboard
        var dailyRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Get,
            $"/api/reports/daily-sales?branchIds={_branchId}",
            _ownerToken));
        dailyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var daily = await dailyRes.Content.ReadFromJsonAsync<DailySalesReportDto>();
        daily!.PendingStockDiscrepancyCount.Should().Be(3);
        daily.PendingStockDiscrepancies.Should().HaveCount(3);

        var dashRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Get,
            $"/api/reports/dashboard?branchIds={_branchId}",
            _ownerToken));
        dashRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var dash = await dashRes.Content.ReadFromJsonAsync<DashboardDto>();
        dash!.PendingStockDiscrepancyCount.Should().Be(3);

        // 6. Worker without inventory:adjustments cannot resolve
        var forbiddenRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            $"/api/inventory/discrepancies/{discId1}/resolve",
            _workerToken,
            new { resolutionType = StockDiscrepancyResolutionType.StockAdjustment, notes = "Attempt", adjustmentQty = 2 },
            idempotent: true));
        forbiddenRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 7. Owner resolves discId1 via StockAdjustment (+2 units)
        var resolve1Res = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            $"/api/inventory/discrepancies/{discId1}/resolve",
            _ownerToken,
            new { resolutionType = StockDiscrepancyResolutionType.StockAdjustment, notes = "Found 2 cables in store room", adjustmentQty = 2 },
            idempotent: true));
        resolve1Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var resolved1 = await resolve1Res.Content.ReadFromJsonAsync<PendingStockDiscrepancyDto>();
        resolved1!.Status.Should().Be(StockDiscrepancyStatus.Resolved);
        resolved1.ResolvedBy.Should().Be(_ownerId);
        resolved1.ResolvedAt.Should().NotBeNull();
        resolved1.ResolutionType.Should().Be(StockDiscrepancyResolutionType.StockAdjustment);
        resolved1.AdjustmentQty.Should().Be(2);
        resolved1.AdjustmentReferenceId.Should().Be(discId1.ToString());

        // 8. Double resolve returns 409 discrepancy_already_resolved
        var doubleResolveRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            $"/api/inventory/discrepancies/{discId1}/resolve",
            _ownerToken,
            new { resolutionType = StockDiscrepancyResolutionType.DocumentedResolution, notes = "Again" },
            idempotent: true));
        doubleResolveRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 9. Owner resolves discId2 via DocumentedResolution (no stock change)
        var resolve2Res = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            $"/api/inventory/discrepancies/{discId2}/resolve",
            _ownerToken,
            new { resolutionType = StockDiscrepancyResolutionType.DocumentedResolution, notes = "Already accounted via purchase entry" },
            idempotent: true));
        resolve2Res.StatusCode.Should().Be(HttpStatusCode.OK);

        // 10. Verify DB stock balances are non-negative and match expected adjustments, and only discId3 remains unresolved in reports
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var zeroInvAfter = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.BranchId == _branchId && bi.ProductId == _zeroStockProductId);
            zeroInvAfter.StockQty.Should().Be(2); // Increased by +2 adjustment

            var partialInvAfter = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.BranchId == _branchId && bi.ProductId == _partialStockProductId);
            partialInvAfter.StockQty.Should().Be(0); // Clamped at 0, unchanged by DocumentedResolution
        }

        var dailyAfterRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Get,
            $"/api/reports/daily-sales?branchIds={_branchId}",
            _ownerToken));
        var dailyAfter = await dailyAfterRes.Content.ReadFromJsonAsync<DailySalesReportDto>();
        dailyAfter!.PendingStockDiscrepancyCount.Should().Be(1);
        dailyAfter.PendingStockDiscrepancies!.Single().DiscrepancyId.Should().Be(discId3);
    }

    [Fact]
    public async Task VoidingZeroStockSale_DoesNotCreatePhantomStock_AndOverflowPageReturnsEmpty_AndResolutionSeedsNewRowCost()
    {
        // 1. Pagination overflow returns empty page (never wraps to page 1)
        var overflowRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Get,
            "/api/inventory/discrepancies?page=214748366&pageSize=20",
            _ownerToken));
        overflowRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var overflowPage = await overflowRes.Content.ReadFromJsonAsync<PagedResult<PendingStockDiscrepancyDto>>();
        overflowPage!.Items.Should().BeEmpty();

        // 2. Zero-stock sale followed by Void must leave stock at 0 (never invent stock!)
        var saleRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _workerToken,
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_zeroStockProductId, 2, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Void Zero Buyer",
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 600m) },
                Description: "Zero stock to void"),
            idempotent: true));
        saleRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var sale = await saleRes.Content.ReadFromJsonAsync<CheckoutResult>();

        var voidRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            $"/api/sales/{sale!.SaleId}/void",
            _ownerToken,
            new { reason = "Entered in error" },
            idempotent: true));
        voidRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var invAfterVoid = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.BranchId == _branchId && bi.ProductId == _zeroStockProductId);
            invAfterVoid.StockQty.Should().Be(0);

            // Seed a non-zero pooled cost for _noInventoryRowProductId
            db.InventoryCostPools.Add(InventoryCostPool.Create(_tenantId, _noInventoryRowProductId, null, 85m, 0, TimeProvider.System.GetUtcNow()));
            await db.SaveChangesAsync();
        }

        // 3. Sale on branch with NO inventory row captures pooled cost (85.00), and resolving creates row with that cost basis
        var noRowSaleRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _workerToken,
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_noInventoryRowProductId, 1, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Cost Seed Buyer",
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 200m) },
                Description: "No row with pooled cost"),
            idempotent: true));
        noRowSaleRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var noRowSale = await noRowSaleRes.Content.ReadFromJsonAsync<CheckoutResult>();
        var discId = noRowSale!.PendingStockDiscrepancies!.Single().DiscrepancyId;

        var resolveRes = await _client.SendAsync(CreateAuthedRequest(
            HttpMethod.Post,
            $"/api/inventory/discrepancies/{discId}/resolve",
            _ownerToken,
            new { resolutionType = StockDiscrepancyResolutionType.StockAdjustment, notes = "Verified stock arrival", adjustmentQty = 1 },
            idempotent: true));
        resolveRes.StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var seededInv = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.BranchId == _branchId && bi.ProductId == _noInventoryRowProductId);
            seededInv.StockQty.Should().Be(1);
            seededInv.CostPrice.Should().Be(85m);
        }
    }
}
