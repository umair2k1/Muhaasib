using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Catalog.Products;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Provisioning;
using Npgsql;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class PricingGuardrailsIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private Guid _branchId;
    private Guid _ownerId;
    private Guid _workerId;
    private Guid _workerRoleId;
    private Guid _productId;
    private Guid _variantId;

    private string _ownerPassword = default!;
    private const string OwnerEmail = "owner@pricingtest.example";
    private const string WorkerEmail = "worker@pricingtest.example";
    private const string SharedPassword = "StrongPassword123!";
    private const string OwnerDeviceId = "web-owner-pricing";
    private const string WorkerDeviceId = "android-worker-pricing";

    public PricingGuardrailsIntegrationTests(PostgresTestFixture fixture)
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
        var prov = new ProvisioningService(_fixture.OwnerConnectionString);
        var res = await prov.ProvisionAsync(new ProvisionRequest(
            Name: "Pricing Guardrail Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "prcg-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Owner Pricing",
            BranchCode: "B01",
            BranchName: "Main Shop"));
        res.Success.Should().BeTrue();

        _tenantId = res.TenantId;
        _branchId = res.BranchId;
        _ownerId = res.OwnerUserId;
        _ownerPassword = res.OwnerPassword;

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());

        var roles = await db.Roles.IgnoreQueryFilters().Where(r => r.TenantId == _tenantId).ToListAsync();
        _workerRoleId = roles.First(r => r.Name == StandardRoles.Worker).Id;

        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        // Create worker user via API
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        createReq.Headers.Add("X-Branch-Id", _branchId.ToString());
        createReq.Content = JsonContent.Create(new
        {
            email = WorkerEmail,
            password = SharedPassword,
            displayName = "Shop Worker",
            initialRoleId = _workerRoleId,
            initialBranchId = _branchId
        });
        var createRes = await _client.SendAsync(createReq);
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdJson = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        _workerId = createdJson.GetProperty("id").GetGuid();

        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantId, WorkerDeviceId, "Worker POS", DevicePlatform.Android, _workerId, DateTimeOffset.UtcNow));

        // Seed a product + variant with Retail=1000, Wholesale=800, MSP=850
        var product = Product.Create(
            _tenantId, "Prestige Cooker 5L", "Pressure Cooker",
            sellPrice: 1000m, purchasePrice: 600m, gstRate: 18m, hsnCode: "7615",
            wholesalePrice: 800m, minimumSellingPrice: 850m);
        db.Products.Add(product);
        _productId = product.Id;

        var variant = ProductVariant.Create(
            _tenantId, _productId, "PRE-5L-01", "5L Silver",
            sellPrice: 1000m, purchasePrice: 600m, isDefault: true,
            wholesalePrice: 800m, minimumSellingPrice: 850m);
        db.ProductVariants.Add(variant);
        _variantId = variant.Id;

        var inv = BranchInventory.Create(_tenantId, _branchId, _productId);
        inv.IncreaseStock(50, 600m);
        db.BranchInventories.Add(inv);

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_tenantId != Guid.Empty)
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"
                DELETE FROM audit_log WHERE tenant_id = @tid;
                DELETE FROM idempotency_keys WHERE tenant_id = @tid;
                DELETE FROM invoice_sequences WHERE tenant_id = @tid;
                DELETE FROM inventory_transfer_discrepancies WHERE tenant_id = @tid;
                DELETE FROM inventory_transfer_receipts WHERE tenant_id = @tid;
                DELETE FROM inventory_transfers WHERE tenant_id = @tid;
                SELECT public.delete_tenant_data_for_restore(@tid);
                DELETE FROM tenants WHERE id = @tid;", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Variant_Exposes_Retail_Wholesale_And_Msp_Via_Api()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/products/{_productId}/variants");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var variants = await res.Content.ReadFromJsonAsync<List<ProductVariantDto>>();
        variants.Should().ContainSingle();
        variants![0].SellPrice.Should().Be(1000m);
        variants[0].WholesalePrice.Should().Be(800m);
        variants[0].MinimumSellingPrice.Should().Be(850m);
    }

    [Fact]
    public async Task Worker_Sale_Below_Msp_Rejected_Without_Approval_And_Succeeds_With_Owner_Approval()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        // 1. Worker attempts to sell at 700 (below MSP 850) without approval -> 422
        var rejectedRes = await CheckoutAsync(
            workerToken, WorkerDeviceId,
            overridePricePerUnit: 700m,
            invoiceDiscount: 0m,
            paymentAmount: 700m);
        rejectedRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var rejectedBody = await rejectedRes.Content.ReadAsStringAsync();
        rejectedBody.Should().Contain("below_msp_approval_required");

        // 2. Worker creates BelowMspSale approval request
        var approvalId = await CreateApprovalAsync(
            workerToken, WorkerDeviceId,
            ApprovalOperationTypes.BelowMspSale,
            "ProductVariant", _variantId.ToString(),
            requestedValue: 700m, baselineValue: 850m, reason: "Damaged box discount");

        // 3. Owner approves the request
        await ApproveAsync(ownerToken, OwnerDeviceId, approvalId, "Approved for display unit");

        // 4. Worker completes checkout with BelowMspApprovalRequestId -> 201 Created
        var okRes = await CheckoutAsync(
            workerToken, WorkerDeviceId,
            overridePricePerUnit: 700m,
            invoiceDiscount: 0m,
            paymentAmount: 700m,
            belowMspApprovalId: approvalId);
        okRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var checkoutResult = await okRes.Content.ReadFromJsonAsync<CheckoutResult>();
        checkoutResult!.GrandTotal.Should().Be(700m);

        // 5. Replaying the same approval ID on a second sale is rejected
        var replayRes = await CheckoutAsync(
            workerToken, WorkerDeviceId,
            overridePricePerUnit: 700m,
            invoiceDiscount: 0m,
            paymentAmount: 700m,
            belowMspApprovalId: approvalId);
        replayRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Worker_Discount_Limit_Enforced_And_Excess_Requires_Owner_Approval()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        // Owner sets worker discount limit: max 10% and max 100
        using (var limitReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/users/{_workerId}/discount-limit"))
        {
            limitReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            limitReq.Headers.Add("X-Branch-Id", _branchId.ToString());
            limitReq.Content = JsonContent.Create(new { maxDiscountPercent = 10m, maxDiscountAmount = 100m });
            var limitRes = await _client.SendAsync(limitReq);
            limitRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        // 1. Discount of 100 on 1000 (10%, within limit, final 900 >= MSP 850) -> succeeds
        var withinLimitRes = await CheckoutAsync(
            workerToken, WorkerDeviceId,
            overridePricePerUnit: null,
            invoiceDiscount: 100m,
            paymentAmount: 900m);
        withinLimitRes.StatusCode.Should().Be(HttpStatusCode.Created);

        // 2. Discount of 140 on 1000 (14% > 10% and 140 > 100, final 860 >= MSP 850) without approval -> 422
        var excessRejected = await CheckoutAsync(
            workerToken, WorkerDeviceId,
            overridePricePerUnit: null,
            invoiceDiscount: 140m,
            paymentAmount: 860m);
        excessRejected.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await excessRejected.Content.ReadAsStringAsync()).Should().Contain("excess_discount_approval_required");

        // 3. Worker requests ExcessDiscount approval for 140 -> Owner approves -> Checkout succeeds
        var approvalId = await CreateApprovalAsync(
            workerToken, WorkerDeviceId,
            ApprovalOperationTypes.ExcessDiscount,
            "Sale", null,
            requestedValue: 140m, baselineValue: 100m, reason: "Loyal bulk buyer");
        await ApproveAsync(ownerToken, OwnerDeviceId, approvalId, "OK");

        var excessOk = await CheckoutAsync(
            workerToken, WorkerDeviceId,
            overridePricePerUnit: null,
            invoiceDiscount: 140m,
            paymentAmount: 860m,
            excessDiscountApprovalId: approvalId);
        excessOk.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Worker_Price_Suggestion_Remains_Pending_Until_Owner_Approves()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        // 1. Worker submits price suggestion (Sell=1150, Wholesale=920, MSP=950)
        using var suggestReq = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{_productId}/variants/{_variantId}/price-suggestions");
        suggestReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        suggestReq.Headers.Add("X-Branch-Id", _branchId.ToString());
        suggestReq.Headers.Add("X-Device-Id", WorkerDeviceId);
        suggestReq.Content = JsonContent.Create(new
        {
            sellPrice = 1150m,
            wholesalePrice = 920m,
            minimumSellingPrice = 950m,
            reason = "Supplier MRP increased"
        });
        var suggestRes = await _client.SendAsync(suggestReq);
        suggestRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var approval = await suggestRes.Content.ReadFromJsonAsync<ApprovalRequestDto>();
        approval!.Decision.Should().Be(ApprovalDecision.Pending);
        approval.OperationType.Should().Be(ApprovalOperationTypes.PriceSuggestion);

        // 2. Verify variant prices are NOT changed yet
        using (var getReq1 = new HttpRequestMessage(HttpMethod.Get, $"/api/products/{_productId}/variants"))
        {
            getReq1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            var v1 = await (await _client.SendAsync(getReq1)).Content.ReadFromJsonAsync<List<ProductVariantDto>>();
            v1![0].SellPrice.Should().Be(1000m);
            v1[0].WholesalePrice.Should().Be(800m);
            v1[0].MinimumSellingPrice.Should().Be(850m);
        }

        // 3. Owner approves the suggestion
        await ApproveAsync(ownerToken, OwnerDeviceId, approval.Id, "Applied new MRP");

        // 4. Verify variant prices ARE now updated
        using (var getReq2 = new HttpRequestMessage(HttpMethod.Get, $"/api/products/{_productId}/variants"))
        {
            getReq2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            var v2 = await (await _client.SendAsync(getReq2)).Content.ReadFromJsonAsync<List<ProductVariantDto>>();
            v2![0].SellPrice.Should().Be(1150m);
            v2[0].WholesalePrice.Should().Be(920m);
            v2[0].MinimumSellingPrice.Should().Be(950m);
        }

        // 5. Wholesale-only price suggestion preserves existing SellPrice (1150)
        using (var wholesaleOnlyReq = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{_productId}/variants/{_variantId}/price-suggestions"))
        {
            wholesaleOnlyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
            wholesaleOnlyReq.Headers.Add("X-Branch-Id", _branchId.ToString());
            wholesaleOnlyReq.Headers.Add("X-Device-Id", WorkerDeviceId);
            wholesaleOnlyReq.Content = JsonContent.Create(new { wholesalePrice = 910m, reason = "Wholesale promo" });
            var res = await _client.SendAsync(wholesaleOnlyReq);
            res.StatusCode.Should().Be(HttpStatusCode.Created);
            var dto = await res.Content.ReadFromJsonAsync<ApprovalRequestDto>();
            await ApproveAsync(ownerToken, OwnerDeviceId, dto!.Id, "Approved wholesale only");
        }

        using (var getReq3 = new HttpRequestMessage(HttpMethod.Get, $"/api/products/{_productId}/variants"))
        {
            getReq3.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            var v3 = await (await _client.SendAsync(getReq3)).Content.ReadFromJsonAsync<List<ProductVariantDto>>();
            v3![0].SellPrice.Should().Be(1150m);
            v3[0].WholesalePrice.Should().Be(910m);
        }

        // 6. Worker cannot bypass approval via direct PATCH on product or variant prices
        using (var patchVarReq = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/products/{_productId}/variants/{_variantId}"))
        {
            patchVarReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
            patchVarReq.Headers.Add("X-Branch-Id", _branchId.ToString());
            patchVarReq.Content = JsonContent.Create(new { minimumSellingPrice = 1m });
            var patchVarRes = await _client.SendAsync(patchVarReq);
            patchVarRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Wholesale_Tier_Requires_Permission_And_Applies_Wholesale_Price_When_Permitted()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        // 1. Worker without sales:wholesale:apply is forbidden from using Wholesale tier
        var forbiddenRes = await CheckoutAsync(
            workerToken, WorkerDeviceId,
            overridePricePerUnit: null,
            invoiceDiscount: 0m,
            paymentAmount: 800m,
            priceTier: PriceTier.Wholesale);
        forbiddenRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Owner can use Wholesale tier directly (and pays 800 instead of 1000, below MSP 850 is fine for owner)
        var ownerRes = await CheckoutAsync(
            ownerToken, OwnerDeviceId,
            overridePricePerUnit: null,
            invoiceDiscount: 0m,
            paymentAmount: 800m,
            priceTier: PriceTier.Wholesale);
        ownerRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = await ownerRes.Content.ReadFromJsonAsync<CheckoutResult>();
        result!.GrandTotal.Should().Be(800m);
    }

    private async Task<HttpResponseMessage> CheckoutAsync(
        string token,
        string deviceId,
        decimal? overridePricePerUnit,
        decimal invoiceDiscount,
        decimal paymentAmount,
        string? priceTier = null,
        Guid? belowMspApprovalId = null,
        Guid? excessDiscountApprovalId = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", deviceId);
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        req.Content = JsonContent.Create(new
        {
            lines = new[]
            {
                new
                {
                    productId = _productId,
                    qty = 1,
                    imei = (string?)null,
                    isGift = false,
                    overridePricePerUnit,
                    productVariantId = _variantId,
                    priceTier
                }
            },
            customerId = (Guid?)null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount,
            invoiceType = InvoiceType.TaxInvoice,
            payments = new[] { new { paymentMode = PaymentMode.Cash, amount = paymentAmount } },
            description = (string?)null,
            belowMspApprovalRequestId = belowMspApprovalId,
            excessDiscountApprovalRequestId = excessDiscountApprovalId
        });
        return await _client.SendAsync(req);
    }

    private async Task<Guid> CreateApprovalAsync(
        string token,
        string deviceId,
        string operationType,
        string entityType,
        string? entityId,
        decimal requestedValue,
        decimal baselineValue,
        string reason)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", deviceId);
        req.Content = JsonContent.Create(new
        {
            operationType,
            entityType,
            entityId,
            branchId = _branchId,
            requestedValue,
            baselineValue,
            requestReason = reason
        });
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await res.Content.ReadFromJsonAsync<ApprovalRequestDto>();
        return dto!.Id;
    }

    private async Task ApproveAsync(string ownerToken, string ownerDeviceId, Guid approvalId, string comment)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{approvalId}/approve");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", ownerDeviceId);
        req.Content = JsonContent.Create(new { comment });
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<string> LoginAsync(string email, string password, string deviceId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        req.Headers.Add("X-Device-Id", deviceId);
        req.Content = JsonContent.Create(new { email, password, tenantId = _tenantId });
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("accessToken").GetString()!;
    }
}
