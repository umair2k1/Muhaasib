using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Products;
using Muhaasib.Application.Catalog.Products.AddProductVariant;
using Muhaasib.Application.Catalog.Products.CreateProduct;
using Muhaasib.Application.Inventory.Adjustments;
using Muhaasib.Application.Inventory.StockCounts;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;
using Muhaasib.Application.Inventory.Transfers.TransferOut;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Savings;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Inventory;

[Collection("postgres")]
public class WeightDecimalUomTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private string _tokenA = string.Empty;
    private string _tokenB = string.Empty;

    public WeightDecimalUomTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Weight UoM Tenant", subdomain: "uom-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "WA1", "Shop A");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "WB1", "Shop B");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _roleId);
        db.Roles.Add(ownerRole);

        var owner = User.Create(_tenantId, "owner@uom.test", passwordHash, "Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        db.Users.Add(owner);
        db.UserBranches.Add(UserBranch.Create(_ownerId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_ownerId, _branchBId, isDefault: false));

        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantId, "dev-uom-1", "Owner Phone", DevicePlatform.Android, _ownerId, TimeProvider.System.GetUtcNow()));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@u, @r, NULL);", conn))
        {
            cmd.Parameters.AddWithValue("u", _ownerId);
            cmd.Parameters.AddWithValue("r", _roleId);
            await cmd.ExecuteNonQueryAsync();
        }

        await _fixture.ApplyPostMigrateAsync();

        _tokenA = IssueToken(_ownerId, _branchAId);
        _tokenB = IssueToken(_ownerId, _branchBId);
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            DELETE FROM public.inventory_transfer_discrepancies WHERE tenant_id = @tid;
            DELETE FROM public.inventory_transfer_receipts WHERE tenant_id = @tid;
            DELETE FROM public.inventory_transfers WHERE tenant_id = @tid;
            DELETE FROM public.stock_count_lines WHERE tenant_id = @tid;
            DELETE FROM public.stock_count_sessions WHERE tenant_id = @tid;
            DELETE FROM public.pending_stock_discrepancies WHERE tenant_id = @tid;
            DELETE FROM public.inventory_cost_history WHERE tenant_id = @tid;
            DELETE FROM public.inventory_cost_pools WHERE tenant_id = @tid;
            DELETE FROM public.inventory_movements WHERE tenant_id = @tid;
            DELETE FROM public.purchases WHERE tenant_id = @tid;
            DELETE FROM public.purchase_invoices WHERE tenant_id = @tid;
            DELETE FROM public.customer_payments WHERE tenant_id = @tid;
            DELETE FROM public.sale_items WHERE tenant_id = @tid;
            DELETE FROM public.sales WHERE tenant_id = @tid;
            DELETE FROM public.invoice_sequences WHERE tenant_id = @tid;
            DELETE FROM public.branch_inventory WHERE tenant_id = @tid;
            DELETE FROM public.product_variants WHERE tenant_id = @tid;
            DELETE FROM public.products WHERE tenant_id = @tid;
            DELETE FROM public.audit_log WHERE tenant_id = @tid;
            DELETE FROM public.idempotency_keys WHERE tenant_id = @tid;
            DELETE FROM public.devices WHERE tenant_id = @tid;
            DELETE FROM public.user_role_assignments WHERE user_id = @uid;
            DELETE FROM public.user_branches WHERE user_id = @uid;
            DELETE FROM public.refresh_tokens WHERE user_id = @uid;
            DELETE FROM public.users WHERE tenant_id = @tid;
            DELETE FROM public.role_permissions WHERE role_id = @rid;
            DELETE FROM public.roles WHERE tenant_id = @tid;
            DELETE FROM public.branches WHERE tenant_id = @tid;
            DELETE FROM public.tenants WHERE id = @tid;
        ";
        cmd.Parameters.AddWithValue("tid", _tenantId);
        cmd.Parameters.AddWithValue("uid", _ownerId);
        cmd.Parameters.AddWithValue("rid", _roleId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken(Guid userId, Guid branchId)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwt.IssueAccessToken(
            userId, _tenantId, allBranches: true, new[] { branchId },
            PermissionCatalog.All, tokenVersion: 1, deviceId: "dev-uom-1");
        return token;
    }

    private HttpRequestMessage Authed(HttpMethod method, string url, string token, object? body = null, bool idempotent = true, Guid? branchId = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Device-Id", "dev-uom-1");
        if (branchId.HasValue)
        {
            req.Headers.Add("X-Branch-Id", branchId.Value.ToString());
        }
        if (idempotent)
        {
            req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    [Fact]
    public async Task EndToEnd_FractionalWeight_DualUnit_Wac_Transfer_Count_Discrepancy_And_Pdf()
    {
        // 1. Create a weight-based SKU (kg, decimal allowed, secondary unit bag = 25 kg)
        Guid riceProductId;
        using (var req = Authed(HttpMethod.Post, "/api/products", _tokenA, new CreateProductCommand(
            Name: "Basmati Rice",
            Category: "Grocery",
            SellPrice: 120m,
            PurchasePrice: 80m,
            GstRate: 5m,
            HsnCode: "1006",
            UnitOfMeasure: "kg",
            AllowDecimalQty: true,
            SecondaryUnitOfMeasure: "bag",
            SecondaryToBaseFactor: 25m)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
            riceProductId = json.GetProperty("id").GetGuid();
        }

        // Verify product GET returns UoM metadata
        using (var req = Authed(HttpMethod.Get, $"/api/products/{riceProductId}", _tokenA, idempotent: false))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var dto = await resp.Content.ReadFromJsonAsync<ProductDto>();
            dto!.UnitOfMeasure.Should().Be("kg");
            dto.AllowDecimalQty.Should().BeTrue();
            dto.SecondaryUnitOfMeasure.Should().Be("bag");
            dto.SecondaryToBaseFactor.Should().Be(25m);
        }

        // 2. Serialized product rejects decimal qty via API (422) AND DB check constraint
        using (var req = Authed(HttpMethod.Post, "/api/products", _tokenA, new CreateProductCommand(
            Name: "Serialized AC",
            Category: "Appliances",
            SellPrice: 30000m,
            PurchasePrice: 25000m,
            GstRate: 18m,
            HsnCode: "8415",
            IsSerialized: true,
            UnitOfMeasure: "pcs",
            AllowDecimalQty: true)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            var err = await resp.Content.ReadFromJsonAsync<JsonElement>();
            err.GetProperty("code").GetString().Should().Be("serialized_product_decimal_not_allowed");
        }

        // DB CHECK constraint guard directly on PostgreSQL
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO public.products (id, tenant_id, name, category, sell_price, purchase_price, gst_rate, is_taxable, is_active, is_serialized, requires_serial_for_warranty, unit_of_measure, allow_decimal_qty)
                VALUES (@id, @tenant, 'Bad Serialized', 'Appliances', 100, 50, 18, true, true, true, true, 'pcs', true)";
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("tenant", _tenantId);
            var act = () => cmd.ExecuteNonQueryAsync();
            await act.Should().ThrowAsync<PostgresException>().Where(ex => ex.SqlState == "23514");
        }

        // 3. Variant override: sealed 5kg pack variant on rice product (non-decimal pack)
        Guid packVariantId;
        using (var req = Authed(HttpMethod.Post, $"/api/products/{riceProductId}/variants", _tokenA, new AddProductVariantCommand(
            ProductId: riceProductId,
            Sku: "RICE-5KG-PACK",
            Name: "5kg Sealed Pack",
            SellPrice: 580m,
            PurchasePrice: 440m,
            UnitOfMeasure: "pack",
            AllowDecimalQty: false)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
            packVariantId = json.GetProperty("id").GetGuid();
        }

        // Count variant rejects fractional qty (1.5 pack)
        using (var req = Authed(HttpMethod.Post, "/api/pos/checkout", _tokenA, new CheckoutCommand(
            Lines: new[] { new CheckoutCartLine(riceProductId, 1.5m, null, false, null, ProductVariantId: packVariantId) },
            CustomerId: null, WalkInCustomerName: "Walk-in", InvoiceDiscount: 0m, InvoiceType: "TaxInvoice",
            Payments: new[] { new CheckoutPayment("Cash", 870m) }, Description: null)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            var err = await resp.Content.ReadFromJsonAsync<JsonElement>();
            err.GetProperty("code").GetString().Should().Be("integer_quantity_required");
        }

        // 4. Fractional StockIn (12.5 kg with landed cost -> 1100 / 12.5 = 88.00/kg)
        var today = DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime);
        using (var req = Authed(HttpMethod.Post, "/api/purchases", _tokenA, new StockInCommand(
            ProductId: riceProductId,
            Qty: 12.5m,
            PurchaseRate: 80m,
            SupplierId: null, SupplierName: "Rice Mill", SupplierPhone: null, SupplierAddress: null,
            PurchaseDate: today, SupplierInvoiceNo: "MILL-1", Imeis: null,
            Freight: 150m, PurchaseDiscount: 50m)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var result = await resp.Content.ReadFromJsonAsync<StockInResult>();
            result!.NewStockQty.Should().Be(12.5m);
            result.RecognizedUnitCost.Should().Be(88m);
            result.PooledAverageCost.Should().Be(88m);
        }

        // 5. Reject >3 decimal places on checkout (never silently truncate)
        using (var req = Authed(HttpMethod.Post, "/api/pos/checkout", _tokenA, new CheckoutCommand(
            Lines: new[] { new CheckoutCartLine(riceProductId, 0.5m, null, false, null, Unit: "g") },
            CustomerId: null, WalkInCustomerName: "Walk-in", InvoiceDiscount: 0m, InvoiceType: "TaxInvoice",
            Payments: new[] { new CheckoutPayment("Cash", 1m) }, Description: null)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            var err = await resp.Content.ReadFromJsonAsync<JsonElement>();
            err.GetProperty("code").GetString().Should().Be("invalid_quantity_precision");
        }

        // 6. Checkout using metric conversion: 500 g of kg SKU -> 0.500 kg deducted, Rs. 60.00 total
        Guid saleId;
        using (var req = Authed(HttpMethod.Post, "/api/pos/checkout", _tokenA, new CheckoutCommand(
            Lines: new[] { new CheckoutCartLine(riceProductId, 500m, null, false, null, Unit: "g") },
            CustomerId: null, WalkInCustomerName: "Walk-in", InvoiceDiscount: 0m, InvoiceType: "TaxInvoice",
            Payments: new[] { new CheckoutPayment("Cash", 60m) }, Description: null)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            var checkout = await resp.Content.ReadFromJsonAsync<CheckoutResult>();
            checkout!.GrandTotal.Should().Be(60m);
            saleId = checkout.SaleId;
        }

        // Verify sale detail retains base qty (0.5) AND entered display (500 g)
        using (var req = Authed(HttpMethod.Get, $"/api/sales/{saleId}", _tokenA, idempotent: false))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var detail = await resp.Content.ReadFromJsonAsync<SaleDetailDto>();
            detail!.Items[0].Qty.Should().Be(0.5m);
            detail.Items[0].UnitOfMeasure.Should().Be("kg");
            detail.Items[0].EnteredQty.Should().Be(500m);
            detail.Items[0].EnteredUnit.Should().Be("g");
        }

        // Verify invoice PDF renders cleanly with fractional/converted qty
        using (var req = Authed(HttpMethod.Get, $"/api/sales/{saleId}/invoice.pdf", _tokenA, idempotent: false))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            bytes.Length.Should().BeGreaterThan(500);
        }

        // 7. Fractional transfer dispatch (3.0 kg) & partial receipt (2.25 received, 0.5 damaged, 0.25 short)
        // Tests upgraded PostgreSQL release_branch_in_transit_stock(..., numeric) function!
        Guid transferId;
        using (var req = Authed(HttpMethod.Post, "/api/inventory/transfers", _tokenA, new TransferOutCommand(
            ToBranchId: _branchBId, ProductId: riceProductId, Qty: 3m, DispatchImmediately: true)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
            transferId = json.GetProperty("id").GetGuid();
        }

        using (var req = Authed(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive", _tokenB, new
        {
            ReceivedQty = 2.25m,
            DamagedQty = 0.5m,
            ShortQty = 0.25m,
            DiscrepancyReason = "Bag tear and spillage"
        }, branchId: _branchBId))
        {
            var resp = await _client.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            resp.StatusCode.Should().Be(HttpStatusCode.OK, because: body);
            var rec = JsonSerializer.Deserialize<ReceiveTransferResultDto>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            rec!.ReceivedQty.Should().Be(2.25m);
            rec.DamagedQty.Should().Be(0.5m);
            rec.ShortQty.Should().Be(0.25m);
            rec.RemainingInTransitQty.Should().Be(0m);
        }

        // 8. Fractional adjustment (-0.25 kg) & zero-stock discrepancy (sell 10 kg when Shop A has 8.75 kg)
        using (var req = Authed(HttpMethod.Post, "/api/inventory/adjustments", _tokenA, new AdjustStockCommand(
            ProductId: riceProductId, QtyDelta: -0.25m, Reason: "Weighing loss")))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var adj = await resp.Content.ReadFromJsonAsync<AdjustStockResult>();
            adj!.NewStockQty.Should().Be(8.75m);
        }

        using (var req = Authed(HttpMethod.Post, "/api/pos/checkout", _tokenA, new CheckoutCommand(
            Lines: new[] { new CheckoutCartLine(riceProductId, 10.125m, null, false, null) },
            CustomerId: null, WalkInCustomerName: "Walk-in", InvoiceDiscount: 0m, InvoiceType: "TaxInvoice",
            Payments: new[] { new CheckoutPayment("Cash", 1215m) }, Description: null)))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            var checkout = await resp.Content.ReadFromJsonAsync<CheckoutResult>();
            checkout!.HasStockDiscrepancies.Should().BeTrue();
            var discrepancies = checkout.PendingStockDiscrepancies!;
            discrepancies.Single().ShortageQty.Should().Be(1.375m);
            discrepancies.Single().AvailableQtyBeforeSale.Should().Be(8.75m);
        }

        // 9. Stock count with fractional counted qty (1.75 kg vs 0 system)
        using (var req = Authed(HttpMethod.Post, "/api/inventory/counts", _tokenA, new CreateStockCountCommand(
            Notes: "Monthly weigh-in",
            SnapshotAllBranchItems: false,
            Lines: new[] { new CreateStockCountLineInput(riceProductId, null, 1.75m, "Found sack") })))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            var count = await resp.Content.ReadFromJsonAsync<StockCountSessionDto>();
            count!.Lines.Single().CountedQty.Should().Be(1.75m);
            count.Summary.NetVarianceQty.Should().Be(1.75m);
        }
    }
}
