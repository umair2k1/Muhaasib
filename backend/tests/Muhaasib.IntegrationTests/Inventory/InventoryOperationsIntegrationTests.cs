using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Muhaasib.Application.Inventory.Damaged;
using Muhaasib.Application.Inventory.Queries;
using Muhaasib.Application.Inventory.StockCounts;
using Muhaasib.Application.Inventory.Thresholds;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.RefundSale;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Inventory;

[Collection("postgres")]
public class InventoryOperationsIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();

    private Guid _productAId;
    private Guid _productBId;
    private Guid _productCId;

    public InventoryOperationsIntegrationTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("InvOps Test Tenant", subdomain: "invops-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "IO1", "Main Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var prodA = Product.Create(_tenantId, "Mixer Grinder", "Appliances", 3000m, 2000m, 18m, "85094010");
        var prodB = Product.Create(_tenantId, "Ceiling Fan", "Electrical", 2500m, 1500m, 18m, "84145120");
        var prodC = Product.Create(_tenantId, "Steam Iron", "Appliances", 1500m, 1000m, 18m, "85164000");
        db.Products.AddRange(prodA, prodB, prodC);
        await db.SaveChangesAsync();

        _productAId = prodA.Id;
        _productBId = prodB.Id;
        _productCId = prodC.Id;

        var invA = BranchInventory.Create(_tenantId, _branchId, _productAId);
        invA.IncreaseStock(10, 2000m);
        var invB = BranchInventory.Create(_tenantId, _branchId, _productBId);
        invB.IncreaseStock(8, 1500m);
        var invC = BranchInventory.Create(_tenantId, _branchId, _productCId);
        invC.IncreaseStock(5, 1000m);
        db.BranchInventories.AddRange(invA, invB, invC);

        db.InventoryMovements.AddRange(
            InventoryMovement.Create(_tenantId, _branchId, _productAId, null, MovementType.Purchase, 10, 2000m, "Seed", "seed-a", null),
            InventoryMovement.Create(_tenantId, _branchId, _productBId, null, MovementType.Purchase, 8, 1500m, "Seed", "seed-b", null),
            InventoryMovement.Create(_tenantId, _branchId, _productCId, null, MovementType.Purchase, 5, 1000m, "Seed", "seed-c", null));

        var role = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);

        var user = User.Create(_tenantId, $"owner-{_tenantId:N}@invops.test", passwordHash, "InvOps Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _userId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_userId, _branchId, isDefault: true));
        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "test-device-invops", "Test Device", DevicePlatform.Web, _userId, TimeProvider.System.GetUtcNow()));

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
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            DELETE FROM public.inventory_movements WHERE tenant_id = @tid;
            DELETE FROM public.stock_count_lines WHERE tenant_id = @tid;
            DELETE FROM public.stock_count_sessions WHERE tenant_id = @tid;
            DELETE FROM public.customer_payments WHERE tenant_id = @tid;
            DELETE FROM public.pending_stock_discrepancies WHERE tenant_id = @tid;
            DELETE FROM public.credit_note_items WHERE tenant_id = @tid;
            DELETE FROM public.credit_notes WHERE tenant_id = @tid;
            DELETE FROM public.sale_items WHERE tenant_id = @tid;
            DELETE FROM public.sales WHERE tenant_id = @tid;
            DELETE FROM public.invoice_sequences WHERE tenant_id = @tid;
            DELETE FROM public.branch_inventory WHERE tenant_id = @tid;
            DELETE FROM public.inventory_cost_pools WHERE tenant_id = @tid;
            DELETE FROM public.products WHERE tenant_id = @tid;
            DELETE FROM public.audit_log WHERE tenant_id = @tid;
            DELETE FROM public.idempotency_keys WHERE tenant_id = @tid;
            DELETE FROM public.devices WHERE tenant_id = @tid;
            DELETE FROM public.user_role_assignments WHERE user_id = @uid;
            DELETE FROM public.user_branches WHERE user_id = @uid;
            DELETE FROM public.refresh_tokens WHERE user_id = @uid;
            DELETE FROM public.users WHERE tenant_id = @tid;
            DELETE FROM public.roles WHERE tenant_id = @tid;
            DELETE FROM public.branches WHERE tenant_id = @tid;
            DELETE FROM public.tenants WHERE id = @tid;
        ";
        cmd.Parameters.AddWithValue("tid", _tenantId);
        cmd.Parameters.AddWithValue("uid", _userId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<HttpClient> AuthenticateAsync()
    {
        var loginResp = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            Email = $"owner-{_tenantId:N}@invops.test",
            Password = "Password123!",
            DeviceId = "test-device-invops"
        });
        loginResp.EnsureSuccessStatusCode();
        var doc = await loginResp.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var token = doc.GetProperty("accessToken").GetString()!;

        var authed = _factory.CreateClient();
        authed.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        authed.DefaultRequestHeaders.Add("X-Branch-Id", _branchId.ToString());
        authed.DefaultRequestHeaders.Add("X-Device-Id", "test-device-invops");
        return authed;
    }

    [Fact]
    public async Task StockCount_Create_EnterCounts_VarianceReport_Reconcile_PostsAtomicAdjustments()
    {
        using var client = await AuthenticateAsync();

        // 1. Create count session snapshotting all branch items
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/counts")
        {
            Content = JsonContent.Create(new CreateStockCountCommand(Notes: "Year-end audit", SnapshotAllBranchItems: true))
        };
        createReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var createResp = await client.SendAsync(createReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<StockCountSessionDto>();
        created.Should().NotBeNull();
        created!.Status.Should().Be(StockCountStatus.Draft);
        created.Lines.Should().HaveCount(3);

        // 2. Enter counted quantities: A shortage (-2: 10->8), B surplus (+3: 8->11), C match (5->5)
        using var upsertReq = new HttpRequestMessage(HttpMethod.Put, $"/api/inventory/counts/{created.Id}/lines")
        {
            Content = JsonContent.Create(new
            {
                Lines = new[]
                {
                    new CreateStockCountLineInput(_productAId, null, 8, "2 missing"),
                    new CreateStockCountLineInput(_productBId, null, 11, "3 found"),
                    new CreateStockCountLineInput(_productCId, null, 5, "Exact match")
                }
            })
        };
        upsertReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var upsertResp = await client.SendAsync(upsertReq);
        upsertResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await upsertResp.Content.ReadFromJsonAsync<StockCountSessionDto>();
        updated!.Summary.TotalLines.Should().Be(3);
        updated.Summary.MatchedLines.Should().Be(1);
        updated.Summary.ShortageLines.Should().Be(1);
        updated.Summary.SurplusLines.Should().Be(1);
        updated.Summary.TotalShortageQty.Should().Be(-2);
        updated.Summary.TotalSurplusQty.Should().Be(3);
        updated.Summary.NetVarianceQty.Should().Be(1);
        // Variance value: (-2 * 2000) + (3 * 1500) = -4000 + 4500 = +500
        updated.Summary.TotalVarianceValue.Should().Be(500m);

        // 3. Reconcile atomically with idempotency key
        var idemKey = Guid.NewGuid().ToString();
        using var reconcileReq = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/counts/{created.Id}/reconcile");
        reconcileReq.Headers.Add("Idempotency-Key", idemKey);
        var reconcileResp = await client.SendAsync(reconcileReq);
        reconcileResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reconciled = await reconcileResp.Content.ReadFromJsonAsync<StockCountSessionDto>();
        reconciled!.Status.Should().Be(StockCountStatus.Reconciled);
        reconciled.ReconciledAt.Should().NotBeNull();

        // 4. Verify balances in DB
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var invRows = await db.BranchInventories.IgnoreQueryFilters()
            .Where(bi => bi.TenantId == _tenantId && bi.BranchId == _branchId)
            .ToDictionaryAsync(bi => bi.ProductId, bi => bi.StockQty);

        invRows[_productAId].Should().Be(8);
        invRows[_productBId].Should().Be(11);
        invRows[_productCId].Should().Be(5);

        var countMovements = await db.InventoryMovements.IgnoreQueryFilters()
            .Where(m => m.TenantId == _tenantId && m.MovementType == MovementType.StockCountAdjustment && m.RefId == created.Id.ToString())
            .ToListAsync();
        countMovements.Should().HaveCount(2);
        countMovements.Single(m => m.ProductId == _productAId).QtyDelta.Should().Be(-2);
        countMovements.Single(m => m.ProductId == _productBId).QtyDelta.Should().Be(3);

        // 5. Re-reconciling with different key fails with 422 stock_count_not_draft
        using var secondReq = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/counts/{created.Id}/reconcile");
        secondReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var secondResp = await client.SendAsync(secondReq);
        secondResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task DamagedStock_ExcludedFromSellable_And_RefundDamaged_RoutesToDamagedBucket()
    {
        using var client = await AuthenticateAsync();

        // 1. Move 3 units of product C (5 sellable) to damaged -> 2 sellable, 3 damaged
        using var moveReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/damaged")
        {
            Content = JsonContent.Create(new RecordDamagedStockCommand(_productCId, 3, "Water damage", DamagedStockAction.MoveFromSellable))
        };
        moveReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var moveResp = await client.SendAsync(moveReq);
        moveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var moveResult = await moveResp.Content.ReadFromJsonAsync<RecordDamagedStockResult>();
        moveResult!.NewStockQty.Should().Be(2);
        moveResult.NewDamagedQty.Should().Be(3);

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        // 2. POS checkout for 3 units must NOT consume damaged stock:
        //    per req §5.7, it clamps sellable stock at 0, leaves damaged_qty = 3 untouched, and records shortage = 1.
        using var oversellReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout")
        {
            Content = JsonContent.Create(new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_productCId, 3, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Walk-in",
                InvoiceDiscount: 0m,
                InvoiceType: "TaxInvoice",
                Payments: new[] { new CheckoutPayment("Cash", 4500m) },
                Description: null))
        };
        oversellReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var oversellResp = await client.SendAsync(oversellReq);
        oversellResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var oversellResult = await oversellResp.Content.ReadFromJsonAsync<CheckoutResult>();
        oversellResult!.HasStockDiscrepancies.Should().BeTrue();
        oversellResult.PendingStockDiscrepancies.Should().ContainSingle(d => d.ShortageQty == 1 && d.AvailableQtyBeforeSale == 2);

        var invAfterOversell = await db.BranchInventories.IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchId && bi.ProductId == _productCId);
        invAfterOversell.StockQty.Should().Be(0);
        invAfterOversell.DamagedQty.Should().Be(3);

        // Restore 2 sellable units via adjustment for step 3 (leaves 2 sellable, 3 damaged)
        using var restoreReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/adjustments")
        {
            Content = JsonContent.Create(new Muhaasib.Application.Inventory.Adjustments.AdjustStockCommand(_productCId, 2, "Restock for refund test"))
        };
        restoreReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var restoreResp = await client.SendAsync(restoreReq);
        restoreResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Sell 1 unit normally (leaves 1 sellable, 3 damaged)
        using var saleReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout")
        {
            Content = JsonContent.Create(new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_productCId, 1, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Walk-in",
                InvoiceDiscount: 0m,
                InvoiceType: "TaxInvoice",
                Payments: new[] { new CheckoutPayment("Cash", 1500m) },
                Description: null))
        };
        saleReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var saleResp = await client.SendAsync(saleReq);
        saleResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var saleResult = await saleResp.Content.ReadFromJsonAsync<CheckoutResult>();
        var saleId = saleResult!.SaleId;

        var saleItemId = await db.SaleItems.IgnoreQueryFilters()
            .Where(si => si.SaleId == saleId)
            .Select(si => si.Id)
            .FirstAsync();

        // 4. Refund that line marked as DAMAGED -> damaged goes 3->4, sellable stays 1
        var refundResp = await client.PostAsJsonAsync($"/api/sales/{saleId}/refund",
            new RefundSaleCommand(
                SaleId: saleId,
                SaleItemIds: new[] { saleItemId },
                Reason: "Returned cracked",
                RefundAmount: 1500m,
                DamagedSaleItemIds: new[] { saleItemId }));
        refundResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var invAfter = await db.BranchInventories.IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchId && bi.ProductId == _productCId);
        invAfter.StockQty.Should().Be(1);
        invAfter.DamagedQty.Should().Be(4);

        var refundMovement = await db.InventoryMovements.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.TenantId == _tenantId && m.ProductId == _productCId && m.MovementType == MovementType.SaleRefundDamaged);
        refundMovement.Should().NotBeNull();
        refundMovement!.QtyDelta.Should().Be(1);

        // 5. Write-off 5 damaged when only 4 exist must fail
        using var writeOffReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/damaged")
        {
            Content = JsonContent.Create(new RecordDamagedStockCommand(_productCId, -5, "Scrap", DamagedStockAction.AdjustDamaged))
        };
        writeOffReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var overWriteOff = await client.SendAsync(writeOffReq);
        overWriteOff.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task LowStockThreshold_Edit_SurfacesInLowStockAndDailySalesReport()
    {
        using var client = await AuthenticateAsync();

        // Raise threshold for product C (5 units in stock) to 6 -> triggers LowStock alert
        using var thresholdReq = new HttpRequestMessage(HttpMethod.Put, "/api/inventory/low-stock-threshold")
        {
            Content = JsonContent.Create(new UpdateLowStockThresholdCommand(_productCId, 6))
        };
        thresholdReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var thresholdResp = await client.SendAsync(thresholdReq);
        thresholdResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var thresholdResult = await thresholdResp.Content.ReadFromJsonAsync<UpdateLowStockThresholdResult>();
        thresholdResult!.LowStockThreshold.Should().Be(6);

        var lowStockResp = await client.GetAsync("/api/inventory/low-stock");
        lowStockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var lowStockItems = await lowStockResp.Content.ReadFromJsonAsync<List<InventoryLineDto>>();
        lowStockItems.Should().ContainSingle(i => i.ProductId == _productCId && i.LowStockThreshold == 6 && i.StockStatus == "LowStock");

        // Verify day-end report surfaces LowStockAlerts
        var today = DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(5.5));
        var reportResp = await client.GetAsync($"/api/reports/daily-sales?date={today:yyyy-MM-dd}");
        reportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await reportResp.Content.ReadFromJsonAsync<DailySalesReportDto>();
        report!.Inventory.LowStockCount.Should().BeGreaterThanOrEqualTo(1);
        report.LowStockAlerts.Should().NotBeNull();
        report.LowStockAlerts!.Should().ContainSingle(a => a.ProductId == _productCId && a.LowStockThreshold == 6 && a.StockStatus == "LowStock");
    }

    [Fact]
    public async Task StockCount_EmptyDraft_AddLine_CancelIdempotent_And_StaleSnapshotRejected()
    {
        using var client = await AuthenticateAsync();

        // 1. Empty draft -> add line (tests ValueGeneratedNever on StockCountLine.Id)
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/counts")
        {
            Content = JsonContent.Create(new CreateStockCountCommand(Notes: "Empty draft", SnapshotAllBranchItems: false))
        };
        createReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var createResp = await client.SendAsync(createReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var draft = await createResp.Content.ReadFromJsonAsync<StockCountSessionDto>();
        draft!.Lines.Should().BeEmpty();

        using var addLineReq = new HttpRequestMessage(HttpMethod.Put, $"/api/inventory/counts/{draft.Id}/lines")
        {
            Content = JsonContent.Create(new { Lines = new[] { new CreateStockCountLineInput(_productAId, null, 9, "First line") } })
        };
        addLineReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var addLineResp = await client.SendAsync(addLineReq);
        addLineResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var withLine = await addLineResp.Content.ReadFromJsonAsync<StockCountSessionDto>();
        withLine!.Lines.Should().ContainSingle(l => l.ProductId == _productAId && l.CountedQty == 9 && l.SystemQty == 10);

        // 2. Live stock changes (sale of 1 unit of A) -> reconcile must reject as 409 stock_count_stale
        using var saleReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout")
        {
            Content = JsonContent.Create(new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_productAId, 1, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Walk-in",
                InvoiceDiscount: 0m,
                InvoiceType: "TaxInvoice",
                Payments: new[] { new CheckoutPayment("Cash", 3000m) },
                Description: null))
        };
        saleReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await client.SendAsync(saleReq)).StatusCode.Should().Be(HttpStatusCode.Created);

        using var staleReconcileReq = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/counts/{draft.Id}/reconcile");
        staleReconcileReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await client.SendAsync(staleReconcileReq)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 3. Cancel with idempotency key and replay succeeds with 200 OK
        var cancelKey = Guid.NewGuid().ToString();
        using var cancelReq1 = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/counts/{draft.Id}/cancel")
        {
            Content = JsonContent.Create(new { Reason = "Stock moved during count" })
        };
        cancelReq1.Headers.Add("Idempotency-Key", cancelKey);
        var cancelResp1 = await client.SendAsync(cancelReq1);
        cancelResp1.StatusCode.Should().Be(HttpStatusCode.OK);

        using var cancelReq2 = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/counts/{draft.Id}/cancel")
        {
            Content = JsonContent.Create(new { Reason = "Stock moved during count" })
        };
        cancelReq2.Headers.Add("Idempotency-Key", cancelKey);
        var cancelResp2 = await client.SendAsync(cancelReq2);
        cancelResp2.StatusCode.Should().Be(HttpStatusCode.OK);
        cancelResp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
    }

    [Fact]
    public async Task LowStockThreshold_ZeroOnNewBranchInventoryRow_PersistsZero()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        Guid newProductId;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var prod = Product.Create(_tenantId, "Brand New Item", "Misc", 100m, 50m, 18m, "99999999");
            db.Products.Add(prod);
            await db.SaveChangesAsync();
            newProductId = prod.Id;
        }

        using var client = await AuthenticateAsync();
        using var req = new HttpRequestMessage(HttpMethod.Put, "/api/inventory/low-stock-threshold")
        {
            Content = JsonContent.Create(new UpdateLowStockThresholdCommand(newProductId, 0))
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var row = await db.BranchInventories.IgnoreQueryFilters()
                .AsNoTracking()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchId && bi.ProductId == newProductId);
            row.LowStockThreshold.Should().Be(0);
        }
    }
}
