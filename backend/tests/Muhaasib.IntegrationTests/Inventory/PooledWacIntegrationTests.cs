using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory.Queries;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;
using Muhaasib.Application.Inventory.Transfers.TransferOut;
using Muhaasib.Application.Purchasing.StockIn;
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
public class PooledWacIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private Guid _productId;
    private Guid _variantId;

    public PooledWacIntegrationTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("WAC Test Tenant", subdomain: "wac-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "WA1", "Main Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "WB1", "Warehouse");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        var product = Product.Create(_tenantId, "Pressure Cooker", "Kitchen", 1000m, 450m, 18m, "76151011");
        db.Products.Add(product);
        _productId = product.Id;

        var variant = ProductVariant.Create(_tenantId, _productId, "PC-5L-SS", "5L Stainless", 1000m, 450m, isDefault: true);
        db.ProductVariants.Add(variant);
        _variantId = variant.Id;

        var role = Role.Create(_tenantId, "Owner");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);

        foreach (var perm in new[] { "purchases:manage", "inventory:manage", "inventory:view", "pos:checkout", "reports:view" })
        {
            db.RolePermissions.Add(RolePermission.Create(_roleId, perm));
        }

        var user = User.Create(_tenantId, "owner@wactest.com", passwordHash, "Owner User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _userId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_userId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_userId, _branchBId, isDefault: false));
        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "wac-device", "WAC Device", DevicePlatform.Web, _userId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, NULL);", conn);
        cmd.Parameters.AddWithValue("uId", _userId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        await cmd.ExecuteNonQueryAsync();

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM idempotency_keys WHERE tenant_id = @tId; " +
            "DELETE FROM customer_payments WHERE tenant_id = @tId; " +
            "DELETE FROM sale_items WHERE tenant_id = @tId; " +
            "DELETE FROM sales WHERE tenant_id = @tId; " +
            "DELETE FROM invoice_sequences WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfer_discrepancies WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfer_receipts WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfers WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_pools WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_movements WHERE tenant_id = @tId; " +
            "DELETE FROM branch_inventory WHERE tenant_id = @tId; " +
            "DELETE FROM purchases WHERE tenant_id = @tId; " +
            "DELETE FROM purchase_invoices WHERE tenant_id = @tId; " +
            "DELETE FROM product_variants WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
            "DELETE FROM user_role_assignments WHERE user_id = @uId; " +
            "DELETE FROM user_branches WHERE user_id = @uId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE id = @uId; " +
            "DELETE FROM role_permissions WHERE role_id = @rId; " +
            "DELETE FROM roles WHERE id = @rId; " +
            "DELETE FROM branches WHERE tenant_id = @tId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("uId", _userId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken()
    {
        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwtService.IssueAccessToken(
            _userId, _tenantId, allBranches: true, Array.Empty<Guid>(),
            new[] { "purchases:manage", "inventory:manage", "inventory:view", "pos:checkout", "reports:view" },
            tokenVersion: 1, deviceId: "wac-device");
        return token;
    }

    private HttpRequestMessage CreateAuthedPost<T>(string url, Guid branchId, T body, string token)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", branchId.ToString());
        req.Content = JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task PooledWac_EndToEnd_Purchases_Transfers_Sales_And_ValuationReport()
    {
        var token = IssueToken();

        // 1. Purchase 1 at Branch A: 10 units @ ₹500 -> pooled WAC = ₹500.00
        var p1Cmd = new StockInCommand(
            ProductId: _productId,
            Qty: 10,
            PurchaseRate: 500m,
            SupplierId: null,
            SupplierName: "Supplier One",
            SupplierPhone: null,
            SupplierAddress: null,
            PurchaseDate: new DateOnly(2026, 12, 18),
            SupplierInvoiceNo: "INV-WAC-01",
            Imeis: null,
            ProductVariantId: _variantId);

        var p1Resp = await _client.SendAsync(CreateAuthedPost("/api/purchases", _branchAId, p1Cmd, token));
        p1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var p1Result = await p1Resp.Content.ReadFromJsonAsync<StockInResult>();
        p1Result!.PooledAverageCost.Should().Be(500.00m);
        p1Result.RecognizedUnitCost.Should().Be(500.00m);

        // 2. Purchase 2 at Branch B (different branch!) with landed cost:
        //    10 units @ ₹580 + ₹250 freight - ₹50 discount = ₹6,000 -> ₹600/unit
        //    Business-wide pooled WAC = (10*500 + 6000) / 20 = ₹550.00
        var p2Cmd = new StockInCommand(
            ProductId: _productId,
            Qty: 10,
            PurchaseRate: 580m,
            SupplierId: null,
            SupplierName: "Supplier Two",
            SupplierPhone: null,
            SupplierAddress: null,
            PurchaseDate: new DateOnly(2026, 12, 18),
            SupplierInvoiceNo: "INV-WAC-02",
            Imeis: null,
            ProductVariantId: _variantId,
            Freight: 250m,
            PurchaseDiscount: 50m);

        var p2Resp = await _client.SendAsync(CreateAuthedPost("/api/purchases", _branchBId, p2Cmd, token));
        p2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var p2Result = await p2Resp.Content.ReadFromJsonAsync<StockInResult>();
        p2Result!.PooledAverageCost.Should().Be(550.00m);
        p2Result.RecognizedUnitCost.Should().Be(600.00m);

        // 3. Transfer 4 units from Branch B to Branch A: must preserve ₹550.00 without recalculating WAC
        var transferOutCmd = new TransferOutCommand(
            ToBranchId: _branchAId,
            ProductId: _productId,
            Qty: 4,
            ProductVariantId: _variantId);

        var tOutResp = await _client.SendAsync(CreateAuthedPost("/api/inventory/transfers", _branchBId, transferOutCmd, token));
        tOutResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var transferPayload = await tOutResp.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var transferId = transferPayload.GetProperty("id").GetGuid();

        var receiveResp = await _client.SendAsync(
            CreateAuthedPost($"/api/inventory/transfers/{transferId}/receive", _branchAId, new { }, token));
        receiveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Sale of 2 units at Branch A: cost basis must be ₹550.00
        var checkoutCmd = new CheckoutCommand(
            Lines: new[]
            {
                new CheckoutCartLine(_productId, 2, null, false, null, _variantId)
            },
            CustomerId: null,
            WalkInCustomerName: "Walk-in",
            InvoiceDiscount: 0m,
            InvoiceType: InvoiceType.TaxInvoice,
            Payments: new[]
            {
                new CheckoutPayment(PaymentMode.Cash, 2000m)
            },
            Description: null);

        var saleReq = CreateAuthedPost("/api/pos/checkout", _branchAId, checkoutCmd, token);
        saleReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var saleResp = await _client.SendAsync(saleReq);
        saleResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var saleResult = await saleResp.Content.ReadFromJsonAsync<CheckoutResult>();

        // 5. Mutate catalogue purchase price AFTER sale — must NEVER affect historical SaleItem.PurchasePriceSnapshot or pooled WAC
        var ownerOptions = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var ownerDb = new MuhaasibDbContext(ownerOptions, new NullAccessScope()))
        {
            var variant = await ownerDb.ProductVariants.IgnoreQueryFilters().FirstAsync(v => v.Id == _variantId);
            variant.UpdatePricing(1200m, 999m);
            await ownerDb.SaveChangesAsync();

            var pool = await ownerDb.InventoryCostPools.IgnoreQueryFilters().FirstAsync(cp => cp.TenantId == _tenantId && cp.ProductVariantId == _variantId);
            pool.AverageUnitCost.Should().Be(550.00m);
            pool.TotalQty.Should().Be(18); // 20 purchased - 2 sold

            var histories = await ownerDb.InventoryCostHistories
                .IgnoreQueryFilters()
                .Where(h => h.TenantId == _tenantId && h.ProductVariantId == _variantId)
                .OrderBy(h => h.CreatedAt)
                .ToListAsync();
            histories.Should().HaveCount(2); // Only the 2 purchases, NOT the transfer or sale
            histories[0].NewAvgCost.Should().Be(500.00m);
            histories[1].PreviousAvgCost.Should().Be(500.00m);
            histories[1].NewAvgCost.Should().Be(550.00m);
            histories[1].Freight.Should().Be(250.00m);
            histories[1].PurchaseDiscount.Should().Be(50.00m);

            var transfer = await ownerDb.InventoryTransfers.IgnoreQueryFilters().FirstAsync(t => t.Id == transferId);
            transfer.UnitCost.Should().Be(550.00m);

            var saleItem = await ownerDb.SaleItems.IgnoreQueryFilters().FirstAsync(si => si.SaleId == saleResult!.SaleId);
            saleItem.PurchasePriceSnapshot.Should().Be(550.00m);
        }

        // 6. Valuation report: 18 units remaining × ₹550.00 = ₹9,900.00
        var valReq = new HttpRequestMessage(HttpMethod.Get, "/api/inventory/valuation");
        valReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var valResp = await _client.SendAsync(valReq);
        valResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var valuation = await valResp.Content.ReadFromJsonAsync<ValuationDto>();
        valuation!.CostValuation.Should().Be(9900.00m);
        valuation.Variants.Should().ContainSingle(v =>
            v.ProductVariantId == _variantId &&
            v.TotalQty == 18 &&
            v.PooledAverageCost == 550.00m &&
            v.CostValuation == 9900.00m);
    }
}
