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
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Reporting.Compare;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.Dashboard;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Savings;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Savings;

[Collection("postgres")]
public class SavingsIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _otherTenantId = Guid.NewGuid();
    private readonly Guid _shopId = Guid.NewGuid();
    private readonly Guid _otherShopId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _workerId = Guid.NewGuid();
    private readonly Guid _otherOwnerId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _otherOwnerRoleId = Guid.NewGuid();
    private readonly Guid _customerAId = Guid.NewGuid();
    private readonly Guid _customerBId = Guid.NewGuid();
    private readonly Guid _regularCustomerId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();
    private readonly Guid _mspProductId = Guid.NewGuid();
    private readonly string _subdomain;
    private readonly string _otherSubdomain;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public SavingsIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _subdomain = "sav9-" + _tenantId.ToString("N")[..8];
        _otherSubdomain = "sav9b-" + _otherTenantId.ToString("N")[..8];
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("Password123!");
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());
        var now = DateTimeOffset.UtcNow;

        var tenant = Tenant.Create("Savings #9 Tenant", subdomain: _subdomain);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        var otherTenant = Tenant.Create("Other Tenant", subdomain: _otherSubdomain);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(otherTenant, _otherTenantId);
        otherTenant.Deactivate();
        db.Tenants.AddRange(tenant, otherTenant);

        var shop = Branch.Create(_tenantId, "SV1", "Main Shop", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(shop, _shopId);
        var otherShop = Branch.Create(_otherTenantId, "OT1", "Other Shop", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(otherShop, _otherShopId);
        db.Branches.AddRange(shop, otherShop);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Worker", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        var otherOwnerRole = Role.Create(_otherTenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(otherOwnerRole, _otherOwnerRoleId);
        db.Roles.AddRange(ownerRole, workerRole, otherOwnerRole);

        foreach (var perm in PermissionCatalog.All)
        {
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));
            db.RolePermissions.Add(RolePermission.Create(_otherOwnerRoleId, perm));
        }
        // Worker gets POS checkout + basic permissions (no sales:discount:apply to verify scheme benefits work cleanly for workers)
        db.RolePermissions.Add(RolePermission.Create(_workerRoleId, PermissionCatalog.PosCheckout));

        var owner = User.Create(_tenantId, "owner@sav9.test", passwordHash, "Owner Zara");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker = User.Create(_tenantId, "worker@sav9.test", passwordHash, "Worker Tariq");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerId);
        var otherOwner = User.Create(_otherTenantId, "owner@other9.test", passwordHash, "Other Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(otherOwner, _otherOwnerId);
        db.Users.AddRange(owner, worker, otherOwner);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerId, _shopId, isDefault: true),
            UserBranch.Create(_workerId, _shopId, isDefault: true),
            UserBranch.Create(_otherOwnerId, _otherShopId, isDefault: true));

        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantId, "sav9-owner-dev", "Owner Phone", DevicePlatform.Android, _ownerId, now),
            Device.CreateApprovedBootstrap(_tenantId, "sav9-worker-dev", "Worker Phone", DevicePlatform.Android, _workerId, now),
            Device.CreateApprovedBootstrap(_otherTenantId, "sav9-other-dev", "Other Phone", DevicePlatform.Android, _otherOwnerId, now));

        var custA = Customer.Create(_tenantId, "Amina Savings", "9876543210", null, now);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(custA, _customerAId);
        var custB = Customer.Create(_tenantId, "Bano Savings", "9876543211", null, now);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(custB, _customerBId);
        var regular = Customer.Create(_tenantId, "Regular Ramesh", "9876543212", null, now);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(regular, _regularCustomerId);
        db.Customers.AddRange(custA, custB, regular);

        var product = Product.Create(_tenantId, "Pressure Cooker 5L", "Cookware", sellPrice: 1000m, purchasePrice: 600m, gstRate: 18m, hsnCode: "7323", createdAt: now);
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(product, _productId);
        var mspProduct = Product.Create(_tenantId, "Mixer Grinder Pro", "Appliances", sellPrice: 1000m, purchasePrice: 650m, gstRate: 18m, hsnCode: "8509", createdAt: now, minimumSellingPrice: 920m);
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(mspProduct, _mspProductId);
        db.Products.AddRange(product, mspProduct);

        var inv1 = BranchInventory.Create(_tenantId, _shopId, _productId);
        inv1.IncreaseStock(50, 600m);
        var inv2 = BranchInventory.Create(_tenantId, _shopId, _mspProductId);
        inv2.IncreaseStock(50, 650m);
        db.BranchInventories.AddRange(inv1, inv2);

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES " +
            "(@oId, @oRole, NULL), (@wId, @wRole, NULL), (@ooId, @ooRole, NULL);", conn);
        cmd.Parameters.AddWithValue("oId", _ownerId);
        cmd.Parameters.AddWithValue("oRole", _ownerRoleId);
        cmd.Parameters.AddWithValue("wId", _workerId);
        cmd.Parameters.AddWithValue("wRole", _workerRoleId);
        cmd.Parameters.AddWithValue("ooId", _otherOwnerId);
        cmd.Parameters.AddWithValue("ooRole", _otherOwnerRoleId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT public.delete_tenant_data_for_restore(@tId); DELETE FROM public.tenants WHERE id = @tId; " +
            "SELECT public.delete_tenant_data_for_restore(@otId); DELETE FROM public.tenants WHERE id = @otId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("otId", _otherTenantId);
        await cmd.ExecuteNonQueryAsync();
        _factory.Dispose();
    }

    private async Task<HttpClient> LoginAsync(string email, string deviceId, string? subdomain = null)
    {
        var isOther = subdomain == _otherSubdomain;
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Device-Id", deviceId);
        client.DefaultRequestHeaders.Add("X-Branch-Id", (isOther ? _otherShopId : _shopId).ToString());
        var resp = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email,
            password = "Password123!",
            tenantId = isOther ? _otherTenantId : _tenantId,
            deviceId
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var token = doc.RootElement.GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static HttpRequestMessage PostWithKey(string url, object body, string key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body)
        };
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        var uuid = new Guid(hash[..16]);
        req.Headers.Add("Idempotency-Key", uuid.ToString());
        return req;
    }

    [Fact]
    public async Task Deposit_IsLiabilityNotRevenue_And_ReportsExcludeItFromRevenueAndProfit()
    {
        var worker = await LoginAsync("worker@sav9.test", "sav9-worker-dev");

        var cashResp = await worker.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 5000m, paymentMode = "Cash", reference = "DEP-CASH" },
            "dep-cash-1"));
        cashResp.StatusCode.Should().Be(HttpStatusCode.Created, await cashResp.Content.ReadAsStringAsync());

        var upiResp = await worker.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 2000m, paymentMode = "UPI", reference = "DEP-UPI" },
            "dep-upi-1"));
        upiResp.StatusCode.Should().Be(HttpStatusCode.Created, await upiResp.Content.ReadAsStringAsync());

        // Idempotent replay returns same result without double-crediting
        var replayResp = await worker.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 5000m, paymentMode = "Cash", reference = "DEP-CASH" },
            "dep-cash-1"));
        replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
        replayResp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();

        var owner = await LoginAsync("owner@sav9.test", "sav9-owner-dev");

        var daily = await owner.GetFromJsonAsync<DailySalesReportDto>("/api/reports/daily-sales", JsonOpts);
        daily!.Sales.Revenue.Should().Be(0m);
        daily.Sales.Profit.Should().Be(0m);
        daily.Payments.Total.Should().Be(0m);
        daily.CollectedAmount.Should().Be(0m);
        daily.SavingsDepositsCollected.Should().Be(7000m);

        var dashboard = await owner.GetFromJsonAsync<DashboardDto>("/api/reports/dashboard", JsonOpts);
        dashboard!.TodayRevenue.Should().Be(0m);
        dashboard.MonthlyProfit.Should().Be(0m);

        var compare = await owner.GetFromJsonAsync<BranchComparisonDto>("/api/reports/compare", JsonOpts);
        compare!.Consolidated.Revenue.Should().Be(0m);
        compare.Consolidated.Profit.Should().Be(0m);

        var savingsReport = await owner.GetFromJsonAsync<SavingsReportDto>("/api/reports/savings", JsonOpts);
        savingsReport!.TotalSavingsLiability.Should().Be(7000m);
        savingsReport.TotalDeposits.Should().Be(7000m);
        savingsReport.TotalDepositsCash.Should().Be(5000m);
        savingsReport.TotalDepositsNonCash.Should().Be(2000m);
        savingsReport.IsReconciled.Should().BeTrue();
    }

    [Fact]
    public async Task Redemption_PostsNormalSaleAtomically_BlocksOverdraft_And_VoidRestoresBalance()
    {
        var worker = await LoginAsync("worker@sav9.test", "sav9-worker-dev");
        var owner = await LoginAsync("owner@sav9.test", "sav9-owner-dev");

        // Create pre-existing udhaar of 2000 to verify voiding a savings-funded sale does NOT erase udhaar
        var priorCreditSale = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 2, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice, Array.Empty<CheckoutPayment>(),
            "Existing udhaar"), "red-prior-udhaar-1"));
        priorCreditSale.StatusCode.Should().Be(HttpStatusCode.Created);

        var depResp = await worker.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 3000m, paymentMode = "Cash" }, "red-dep-1"));
        depResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Overdraft redemption fails atomically without creating a sale
        var overdraftResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 4, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.SavingsRedemption, 3500m) },
            "Should fail"), "red-fail-1"));
        overdraftResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await overdraftResp.Content.ReadAsStringAsync()).Should().Contain("insufficient_savings_balance");

        var balAfterFail = await worker.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerAId}", JsonOpts);
        balAfterFail!.Reconciliation.Balance.Should().Be(3000m);

        // 100% savings-funded sale (2000 savings on 2000 sale) -> void restores savings AND preserves udhaar=2000 reconciled
        var pureSavingsResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 2, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.SavingsRedemption, 2000m) },
            "Pure savings sale"), "red-pure-1"));
        pureSavingsResp.StatusCode.Should().Be(HttpStatusCode.Created, await pureSavingsResp.Content.ReadAsStringAsync());
        var pureCheckout = await pureSavingsResp.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        pureCheckout!.SavingsRedemptionAmount.Should().Be(2000m);

        var voidPureResp = await owner.SendAsync(PostWithKey($"/api/sales/{pureCheckout.SaleId}/void",
            new { reason = "Cancelled savings purchase" }, "red-void-pure-1"));
        voidPureResp.StatusCode.Should().Be(HttpStatusCode.OK, await voidPureResp.Content.ReadAsStringAsync());

        var balAfterPureVoid = await owner.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerAId}", JsonOpts);
        balAfterPureVoid!.Reconciliation.RedemptionReversals.Should().Be(2000m);
        balAfterPureVoid.Reconciliation.Balance.Should().Be(3000m);
        balAfterPureVoid.Reconciliation.IsReconciled.Should().BeTrue();

        var udhaarAfterPureVoid = await owner.GetFromJsonAsync<CustomerBalanceSummaryDto>($"/api/customers/{_customerAId}/balance-summary", JsonOpts);
        udhaarAfterPureVoid!.OutstandingBalance.Should().Be(2000m);
        udhaarAfterPureVoid.NetBalance.Should().Be(2000m);
        udhaarAfterPureVoid.IsReconciled.Should().BeTrue();

        // Mixed redemption (2500 savings + 1500 cash on 4000 sale)
        var saleResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 4, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[]
            {
                new CheckoutPayment(PaymentMode.SavingsRedemption, 2500m),
                new CheckoutPayment(PaymentMode.Cash, 1500m)
            },
            "Mixed savings sale"), "red-ok-1"));
        saleResp.StatusCode.Should().Be(HttpStatusCode.Created, await saleResp.Content.ReadAsStringAsync());
        var checkout = await saleResp.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        checkout!.GrandTotal.Should().Be(4000m);
        checkout.AmountPaid.Should().Be(4000m);
        checkout.Balance.Should().Be(0m);
        checkout.SavingsRedemptionAmount.Should().Be(2500m);

        var balAfterSale = await worker.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerAId}", JsonOpts);
        balAfterSale!.Reconciliation.Redemptions.Should().Be(4500m);
        balAfterSale.Reconciliation.RedemptionReversals.Should().Be(2000m);
        balAfterSale.Reconciliation.Balance.Should().Be(500m);
        balAfterSale.Reconciliation.IsReconciled.Should().BeTrue();

        // Void mixed sale restores redeemed savings via append-only RedemptionReversal
        // and leaves existing cash credit (1500) untouched -> net udhaar = 2000 - 1500 = 500
        var voidResp = await owner.SendAsync(PostWithKey($"/api/sales/{checkout.SaleId}/void",
            new { reason = "Customer cancelled" }, "red-void-1"));
        voidResp.StatusCode.Should().Be(HttpStatusCode.OK, await voidResp.Content.ReadAsStringAsync());

        var balAfterVoid = await owner.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerAId}", JsonOpts);
        balAfterVoid!.Reconciliation.RedemptionReversals.Should().Be(4500m);
        balAfterVoid.Reconciliation.Balance.Should().Be(3000m);
        balAfterVoid.Reconciliation.IsReconciled.Should().BeTrue();

        var udhaarAfterVoid = await owner.GetFromJsonAsync<CustomerBalanceSummaryDto>($"/api/customers/{_customerAId}/balance-summary", JsonOpts);
        udhaarAfterVoid!.OutstandingBalance.Should().Be(500m);
        udhaarAfterVoid.NetBalance.Should().Be(500m);
    }

    [Fact]
    public async Task ApprovalGatedOps_Withdrawal_Transfer_And_UdhaarSettlement_EnforceApprovalAndReconcile()
    {
        var worker = await LoginAsync("worker@sav9.test", "sav9-worker-dev");
        var owner = await LoginAsync("owner@sav9.test", "sav9-owner-dev");

        // Fund Customer A savings (6000) and create udhaar (2000) simultaneously!
        var depResp = await worker.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 6000m, paymentMode = "Cash" }, "ag-dep-1"));
        depResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var depResult = await depResp.Content.ReadFromJsonAsync<SavingsTransactionResult>(JsonOpts);
        var accountId = depResult!.Account.Id;

        var creditSaleResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 2, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice, Array.Empty<CheckoutPayment>(),
            "Udhaar sale"), "ag-udhaar-1"));
        creditSaleResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 1. Worker withdrawal without approval -> 403
        var noAppWithdraw = await worker.SendAsync(PostWithKey("/api/savings/withdrawals",
            new { customerId = _customerAId, amount = 1000m, paymentMode = "Cash" }, "ag-wd-fail"));
        noAppWithdraw.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Worker requests (with idempotency key + paymentMode metadata) & owner approves withdrawal
        var wdReqPayload = new
        {
            operationType = ApprovalOperationTypes.SavingsWithdrawal,
            entityType = "CustomerSavingsAccount",
            entityId = accountId.ToString(),
            requestedValue = 1000m,
            branchId = _shopId,
            requestReason = "Customer medical need",
            metadataJson = JsonSerializer.Serialize(new { paymentMode = "Cash" })
        };
        var wdReqResp = await worker.SendAsync(PostWithKey("/api/approvals", wdReqPayload, "ag-wd-req-1"));
        wdReqResp.StatusCode.Should().Be(HttpStatusCode.Created, await wdReqResp.Content.ReadAsStringAsync());
        var wdReq = await wdReqResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        var wdReqReplay = await worker.SendAsync(PostWithKey("/api/approvals", wdReqPayload, "ag-wd-req-1"));
        wdReqReplay.StatusCode.Should().Be(HttpStatusCode.Created);
        var wdReqReplayedDto = await wdReqReplay.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        wdReqReplayedDto!.Id.Should().Be(wdReq!.Id);

        var wdApproveResp = await owner.PostAsJsonAsync($"/api/approvals/{wdReq.Id}/approve", new { comment = "Approved" });
        wdApproveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Executing approved withdrawal with a different paymentMode must fail!
        var wdWrongMode = await worker.SendAsync(PostWithKey("/api/savings/withdrawals",
            new { customerId = _customerAId, amount = 1000m, paymentMode = "UPI", approvalRequestId = wdReq.Id }, "ag-wd-wrong-mode"));
        wdWrongMode.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var wdResp = await worker.SendAsync(PostWithKey("/api/savings/withdrawals",
            new { customerId = _customerAId, amount = 1000m, paymentMode = "Cash", approvalRequestId = wdReq.Id }, "ag-wd-ok"));
        wdResp.StatusCode.Should().Be(HttpStatusCode.Created, await wdResp.Content.ReadAsStringAsync());

        // Reusing approval fails
        var wdReuseResp = await worker.SendAsync(PostWithKey("/api/savings/withdrawals",
            new { customerId = _customerAId, amount = 1000m, paymentMode = "Cash", approvalRequestId = wdReq.Id }, "ag-wd-reuse"));
        wdReuseResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 2. Worker C2C transfer without approval -> 403
        var noAppTrf = await worker.SendAsync(PostWithKey("/api/savings/transfers",
            new { fromCustomerId = _customerAId, toCustomerId = _customerBId, amount = 1200m }, "ag-trf-fail"));
        noAppTrf.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Worker requests & owner approves transfer A -> B
        var trfReqResp = await worker.PostAsJsonAsync("/api/approvals", new
        {
            operationType = ApprovalOperationTypes.SavingsTransfer,
            entityType = "CustomerSavingsAccount",
            entityId = accountId.ToString(),
            requestedValue = 1200m,
            requestReason = "Transfer to family",
            metadataJson = JsonSerializer.Serialize(new { toCustomerId = _customerBId })
        });
        trfReqResp.StatusCode.Should().Be(HttpStatusCode.Created, await trfReqResp.Content.ReadAsStringAsync());
        var trfReq = await trfReqResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        (await owner.PostAsJsonAsync($"/api/approvals/{trfReq!.Id}/approve", new { comment = "OK" })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Attempting to divert approved transfer to a different recipient fails!
        var divertResp = await worker.SendAsync(PostWithKey("/api/savings/transfers",
            new { fromCustomerId = _customerAId, toCustomerId = _regularCustomerId, amount = 1200m, approvalRequestId = trfReq.Id }, "ag-trf-divert"));
        divertResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var trfResp = await worker.SendAsync(PostWithKey("/api/savings/transfers",
            new { fromCustomerId = _customerAId, toCustomerId = _customerBId, amount = 1200m, approvalRequestId = trfReq.Id }, "ag-trf-ok"));
        trfResp.StatusCode.Should().Be(HttpStatusCode.Created, await trfResp.Content.ReadAsStringAsync());

        // 3. Worker udhaar settlement without approval -> 403
        var noAppSettle = await worker.SendAsync(PostWithKey("/api/savings/settle-udhaar",
            new { customerId = _customerAId, amount = 1500m, branchId = _shopId }, "ag-set-fail"));
        noAppSettle.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var setReqResp = await worker.PostAsJsonAsync("/api/approvals", new
        {
            operationType = ApprovalOperationTypes.SavingsUdhaarSettlement,
            entityType = "CustomerSavingsAccount",
            entityId = accountId.ToString(),
            requestedValue = 1500m,
            branchId = _shopId,
            requestReason = "Customer agreed to settle udhaar"
        });
        setReqResp.StatusCode.Should().Be(HttpStatusCode.Created, await setReqResp.Content.ReadAsStringAsync());
        var setReq = await setReqResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        (await owner.PostAsJsonAsync($"/api/approvals/{setReq!.Id}/approve", new { comment = "Settled" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var setResp = await worker.SendAsync(PostWithKey("/api/savings/settle-udhaar",
            new { customerId = _customerAId, amount = 1500m, branchId = _shopId, approvalRequestId = setReq.Id }, "ag-set-ok"));
        setResp.StatusCode.Should().Be(HttpStatusCode.Created, await setResp.Content.ReadAsStringAsync());
        var settleResult = await setResp.Content.ReadFromJsonAsync<SavingsUdhaarSettlementResult>(JsonOpts);
        settleResult!.UdhaarBalanceBefore.Should().Be(2000m);
        settleResult.UdhaarBalanceAfter.Should().Be(500m);

        // Verify CustomerBalanceSummary stays reconciled with explicit SavingsSettledAmount
        var custBal = await owner.GetFromJsonAsync<CustomerBalanceSummaryDto>($"/api/customers/{_customerAId}/balance-summary", JsonOpts);
        custBal!.IsReconciled.Should().BeTrue();
        custBal.SavingsSettledAmount.Should().Be(1500m);
        custBal.OutstandingBalance.Should().Be(500m);

        // Owner bonus (500) -> verify full ledger reconciliation for A and B
        var bonusResp = await owner.SendAsync(PostWithKey("/api/savings/bonuses",
            new { customerId = _customerAId, amount = 500m, notes = "Loyalty bonus" }, "ag-bonus-1"));
        bonusResp.StatusCode.Should().Be(HttpStatusCode.Created, await bonusResp.Content.ReadAsStringAsync());

        // A: 6000 + 500 - 1000 - 1200 - 1500 = 2800
        var sumA = await owner.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerAId}", JsonOpts);
        sumA!.Reconciliation.Deposits.Should().Be(6000m);
        sumA.Reconciliation.Bonuses.Should().Be(500m);
        sumA.Reconciliation.Withdrawals.Should().Be(1000m);
        sumA.Reconciliation.TransfersOut.Should().Be(1200m);
        sumA.Reconciliation.UdhaarSettlements.Should().Be(1500m);
        sumA.Reconciliation.Balance.Should().Be(2800m);
        sumA.Reconciliation.IsReconciled.Should().BeTrue();

        // B: 1200 transfer in
        var sumB = await owner.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerBId}", JsonOpts);
        sumB!.Reconciliation.TransfersIn.Should().Be(1200m);
        sumB.Reconciliation.Balance.Should().Be(1200m);
        sumB.Reconciliation.IsReconciled.Should().BeTrue();

        // Verify audit trail rows exist
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using var ownerDb = new MuhaasibDbContext(options, new NullAccessScope());
        var actions = await ownerDb.AuditLogEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantId && a.Action.StartsWith("savings."))
            .Select(a => a.Action)
            .ToListAsync();
        actions.Should().Contain(new[]
        {
            "savings.deposit_recorded",
            "savings.withdrawal_recorded",
            "savings.c2c_transfer",
            "savings.udhaar_settled",
            "savings.bonus_granted"
        });
    }

    [Fact]
    public async Task FivePercentBenefit_And_SpecialPrices_EnforceNonStackingAndOwnerOverrides()
    {
        var owner = await LoginAsync("owner@sav9.test", "sav9-owner-dev");
        var worker = await LoginAsync("worker@sav9.test", "sav9-worker-dev");

        // Enroll Customer A
        var enrollResp = await worker.SendAsync(PostWithKey("/api/savings/enroll", new { customerId = _customerAId }, "sp-enroll-1"));
        enrollResp.StatusCode.Should().Be(HttpStatusCode.OK, await enrollResp.Content.ReadAsStringAsync());

        // Worker gets 5% benefit automatically with no other discount (no sales:discount:apply needed!)
        var benefitResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 950m) },
            "5% benefit", ApplySavingsDiscount: true), "sp-ben-1"));
        benefitResp.StatusCode.Should().Be(HttpStatusCode.Created, await benefitResp.Content.ReadAsStringAsync());
        var benCheckout = await benefitResp.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        benCheckout!.SavingsBenefitDiscountAmount.Should().Be(50m);
        benCheckout.SavingsBenefitPercent.Should().Be(5m);
        benCheckout.GrandTotal.Should().Be(950m);

        // Stacking 5% with InvoiceDiscount is blocked by default
        var stackFailResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            _customerAId, null, 50m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 900m) },
            "Stack attempt", ApplySavingsDiscount: true), "sp-stack-fail-1"));
        stackFailResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await stackFailResp.Content.ReadAsStringAsync()).Should().Contain("savings_discount_stacking_not_allowed");

        // Owner sets special price 850 on _mspProductId (regular 1000, MSP 920)
        var setSpResp = await owner.PutAsJsonAsync($"/api/savings/products/{_mspProductId}/special-price",
            new { specialPrice = 850m });
        setSpResp.StatusCode.Should().Be(HttpStatusCode.OK, await setSpResp.Content.ReadAsStringAsync());

        // Regular customer gets NORMAL price 1000 (not 850)
        var regSaleResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_mspProductId, 1, null, false, null) },
            _regularCustomerId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 1000m) },
            "Regular customer"), "sp-reg-1"));
        regSaleResp.StatusCode.Should().Be(HttpStatusCode.Created, await regSaleResp.Content.ReadAsStringAsync());
        var regCheckout = await regSaleResp.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        regCheckout!.GrandTotal.Should().Be(1000m);
        var regDetail = await worker.GetFromJsonAsync<SaleDetailDto>($"/api/sales/{regCheckout.SaleId}", JsonOpts);
        regDetail!.Items[0].IsSavingsSpecialPriceApplied.Should().BeFalse();
        regDetail.Items[0].SavingsSpecialPriceSnapshot.Should().BeNull();
        regDetail.Items[0].PricePerUnit.Should().Be(1000m);

        // Scheme customer AUTOMATICALLY gets special price 850 (even though below MSP=920!) and snapshot is recorded
        var schemeSaleResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_mspProductId, 2, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 1700m) },
            "Scheme special price"), "sp-scheme-1"));
        schemeSaleResp.StatusCode.Should().Be(HttpStatusCode.Created, await schemeSaleResp.Content.ReadAsStringAsync());
        var schemeCheckout = await schemeSaleResp.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        schemeCheckout!.GrandTotal.Should().Be(1700m);
        var schemeDetail = await worker.GetFromJsonAsync<SaleDetailDto>($"/api/sales/{schemeCheckout.SaleId}", JsonOpts);
        schemeDetail!.Items[0].IsSavingsSpecialPriceApplied.Should().BeTrue();
        schemeDetail.Items[0].SavingsSpecialPriceSnapshot.Should().Be(850m);
        schemeDetail.Items[0].ListPricePerUnit.Should().Be(1000m);
        schemeDetail.Items[0].PricePerUnit.Should().Be(850m);

        // Stacking special price + 5% benefit blocked without owner override
        var spStackFail = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_mspProductId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 807.50m) },
            "Stack special + 5%", ApplySavingsDiscount: true), "sp-stack-fail-2"));
        spStackFail.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await spStackFail.Content.ReadAsStringAsync()).Should().Contain("savings_discount_stacking_not_allowed");

        // Owner approves stacking override -> worker succeeds!
        var stackApprovalReq = await worker.PostAsJsonAsync("/api/approvals", new
        {
            operationType = ApprovalOperationTypes.SavingsDiscountStackOverride,
            entityType = "Customer",
            entityId = _customerAId.ToString(),
            requestReason = "Festival loyalty exception"
        });
        stackApprovalReq.StatusCode.Should().Be(HttpStatusCode.Created, await stackApprovalReq.Content.ReadAsStringAsync());
        var stackApproval = await stackApprovalReq.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        (await owner.PostAsJsonAsync($"/api/approvals/{stackApproval!.Id}/approve", new { comment = "One-time OK" })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Stacking special price (already below MSP=920) with 5% benefit lowers the unit price to 807.50,
        // so stacking approval alone still requires an explicit below-MSP override approval.
        var spStackNeedsMsp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_mspProductId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 807.50m) },
            "Stack approved without MSP approval", ApplySavingsDiscount: true, SavingsStackOverrideApprovalRequestId: stackApproval.Id), "sp-stack-needs-msp"));
        spStackNeedsMsp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await spStackNeedsMsp.Content.ReadAsStringAsync()).Should().Contain("below_msp_approval_required");

        var mspApprovalReq = await worker.PostAsJsonAsync("/api/approvals", new
        {
            operationType = ApprovalOperationTypes.BelowMspSale,
            entityType = "Product",
            entityId = _mspProductId.ToString(),
            requestedValue = 807.50m,
            baselineValue = 920m,
            requestReason = "Stacking special price with 5% savings benefit"
        });
        mspApprovalReq.StatusCode.Should().Be(HttpStatusCode.Created, await mspApprovalReq.Content.ReadAsStringAsync());
        var mspApproval = await mspApprovalReq.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        (await owner.PostAsJsonAsync($"/api/approvals/{mspApproval!.Id}/approve", new { comment = "Below MSP OK" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var spStackOk = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_mspProductId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 807.50m) },
            "Stack approved", ApplySavingsDiscount: true, BelowMspApprovalRequestId: mspApproval.Id, SavingsStackOverrideApprovalRequestId: stackApproval.Id), "sp-stack-ok-1"));
        spStackOk.StatusCode.Should().Be(HttpStatusCode.Created, await spStackOk.Content.ReadAsStringAsync());
        var spStackCheckout = await spStackOk.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        spStackCheckout!.GrandTotal.Should().Be(807.50m);
        spStackCheckout.SavingsBenefitDiscountAmount.Should().Be(42.50m);

        // Reusing stacking approval fails
        var spStackReuse = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_mspProductId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 807.50m) },
            "Stack reuse", ApplySavingsDiscount: true, BelowMspApprovalRequestId: mspApproval.Id, SavingsStackOverrideApprovalRequestId: stackApproval.Id), "sp-stack-reuse"));
        spStackReuse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Gifts_AppendOnlyGrants_And_RlsIsolation_AreEnforced()
    {
        var worker = await LoginAsync("worker@sav9.test", "sav9-worker-dev");

        await worker.SendAsync(PostWithKey("/api/savings/enroll", new { customerId = _customerAId }, "gft-enroll"));

        // Special occasion gift (without purchase)
        var occResp = await worker.SendAsync(PostWithKey("/api/savings/gifts", new
        {
            customerId = _customerAId,
            giftType = "SpecialOccasion",
            occasionName = "Diwali 2026",
            itemDescription = "Dry Fruit Hamper",
            quantity = 1,
            estimatedValue = 450m
        }, "gft-occ-1"));
        occResp.StatusCode.Should().Be(HttpStatusCode.Created, await occResp.Content.ReadAsStringAsync());

        // Deposit to create ledger row, then verify append-only grant & RLS on storeos_app
        var depResp = await worker.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 1000m, paymentMode = "Cash" }, "gft-dep-1"));
        depResp.StatusCode.Should().Be(HttpStatusCode.Created);

        await using var appConn = new NpgsqlConnection(_fixture.AppConnectionString);
        await appConn.OpenAsync();
        await using var tx = await appConn.BeginTransactionAsync();

        // RLS: other tenant sees zero savings accounts, ledger entries, and gifts
        await using (var setOtherTenant = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{_otherTenantId}', true);", appConn, tx))
            await setOtherTenant.ExecuteNonQueryAsync();
        await using (var countAcc = new NpgsqlCommand("SELECT count(*) FROM public.customer_savings_accounts", appConn, tx))
            Convert.ToInt64(await countAcc.ExecuteScalarAsync()).Should().Be(0L);
        await using (var countLed = new NpgsqlCommand("SELECT count(*) FROM public.customer_savings_ledger_entries", appConn, tx))
            Convert.ToInt64(await countLed.ExecuteScalarAsync()).Should().Be(0L);
        await using (var countGift = new NpgsqlCommand("SELECT count(*) FROM public.customer_savings_gifts", appConn, tx))
            Convert.ToInt64(await countGift.ExecuteScalarAsync()).Should().Be(0L);

        // Append-only: storeos_app cannot UPDATE or DELETE customer_savings_ledger_entries
        await using (var setTenant = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{_tenantId}', true);", appConn, tx))
            await setTenant.ExecuteNonQueryAsync();

        var updateAct = async () =>
        {
            await using var cmd = new NpgsqlCommand("UPDATE public.customer_savings_ledger_entries SET notes = 'tamper'", appConn, tx);
            await cmd.ExecuteNonQueryAsync();
        };
        (await updateAct.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
        await tx.RollbackAsync();

        await using var tx2 = await appConn.BeginTransactionAsync();
        await using (var setTenant2 = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{_tenantId}', true);", appConn, tx2))
            await setTenant2.ExecuteNonQueryAsync();

        var deleteAct = async () =>
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM public.customer_savings_ledger_entries", appConn, tx2);
            await cmd.ExecuteNonQueryAsync();
        };
        (await deleteAct.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
        await tx2.RollbackAsync();
    }

    [Fact]
    public async Task BackupExportAndImport_RoundTrips_SavingsData()
    {
        var owner = await LoginAsync("owner@sav9.test", "sav9-owner-dev");

        await owner.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 4000m, paymentMode = "Cash" }, "bk-dep-1"));
        await owner.PutAsJsonAsync($"/api/savings/products/{_productId}/special-price", new { specialPrice = 890m });
        var saleResp = await owner.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.SavingsRedemption, 890m) },
            "Backup test"), "bk-sale-1"));
        saleResp.StatusCode.Should().Be(HttpStatusCode.Created, await saleResp.Content.ReadAsStringAsync());
        await owner.SendAsync(PostWithKey("/api/savings/transfers",
            new { fromCustomerId = _customerAId, toCustomerId = _customerBId, amount = 500m }, "bk-trf-1"));
        await owner.SendAsync(PostWithKey("/api/savings/gifts", new
        {
            customerId = _customerAId,
            giftType = "SpecialOccasion",
            occasionName = "Anniversary",
            itemDescription = "Steel Flask",
            quantity = 1,
            estimatedValue = 300m
        }, "bk-gft-1"));

        var exportResp = await owner.PostAsync("/api/tenant/export", null);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK, await exportResp.Content.ReadAsStringAsync());
        var backup = await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts);
        backup!.CustomerSavingsAccounts.Should().HaveCount(2);
        backup.CustomerSavingsLedgerEntries.Should().HaveCount(4); // deposit, redemption, transferOut, transferIn
        backup.CustomerSavingsGifts.Should().HaveCount(1);

        var importResp = await owner.SendAsync(PostWithKey("/api/tenant/import", backup, "bk-import-1"));
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, await importResp.Content.ReadAsStringAsync());
        var importResult = await importResp.Content.ReadFromJsonAsync<ImportResultDto>(JsonOpts);
        importResult!.Success.Should().BeTrue(importResult.ErrorMessage);

        var sumA = await owner.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerAId}", JsonOpts);
        sumA!.Reconciliation.Balance.Should().Be(2610m); // 4000 - 890 - 500
        sumA.Reconciliation.IsReconciled.Should().BeTrue();
        var sumB = await owner.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerBId}", JsonOpts);
        sumB!.Reconciliation.Balance.Should().Be(500m);
        sumB.Reconciliation.IsReconciled.Should().BeTrue();

        // Replaying the pre-restore deposit idempotency key after restore MUST replay instead of double-crediting
        var replayDep = await owner.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 4000m, paymentMode = "Cash" }, "bk-dep-1"));
        replayDep.StatusCode.Should().Be(HttpStatusCode.Created);
        replayDep.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
        var sumAAfterReplay = await owner.GetFromJsonAsync<CustomerSavingsSummaryDto>($"/api/savings/customers/{_customerAId}", JsonOpts);
        sumAAfterReplay!.Reconciliation.Balance.Should().Be(2610m);
    }

    [Fact]
    public async Task Round1ReviewFixes_Validators_SettingsGuard_MspBenefit_OverrideFlag_LedgerOpening_And_GiftStock()
    {
        var owner = await LoginAsync("owner@sav9.test", "sav9-owner-dev");
        var worker = await LoginAsync("worker@sav9.test", "sav9-worker-dev");

        // 1. Unsupported paths reject SavingsRedemption
        var creditSaleResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice, Array.Empty<CheckoutPayment>(),
            "Unpaid"), "r1-sale-1"));
        var creditSale = await creditSaleResp.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        var recPayResp = await worker.SendAsync(PostWithKey($"/api/sales/{creditSale!.SaleId}/payments",
            new { amount = 100m, paymentMode = PaymentMode.SavingsRedemption }, "r1-rec-pay"));
        recPayResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var accPayResp = await worker.SendAsync(PostWithKey($"/api/customers/{_customerAId}/payments",
            new { amount = 100m, paymentMode = PaymentMode.SavingsRedemption, branchId = _shopId }, "r1-acc-pay"));
        accPayResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Grant worker settings:manage temporarily via owner DB? Verify worker cannot PATCH savings_scheme_policy
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using (var ownerDb = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            ownerDb.RolePermissions.Add(RolePermission.Create(_workerRoleId, PermissionCatalog.SettingsManage));
            await ownerDb.SaveChangesAsync();
        }
        var workerWithSettings = await LoginAsync("worker@sav9.test", "sav9-worker-dev");
        var patchPolicyResp = await workerWithSettings.PatchAsJsonAsync("/api/settings/savings_scheme_policy",
            new { valueJson = """{"benefitDiscountPercent":5,"allowDiscountStacking":true}""" });
        patchPolicyResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Keyed PUT /api/savings/settings replays cleanly
        var putPolicyReq = new HttpRequestMessage(HttpMethod.Put, "/api/savings/settings")
        {
            Content = JsonContent.Create(new { benefitDiscountPercent = 5m, allowDiscountStacking = false })
        };
        putPolicyReq.Headers.Add("Idempotency-Key", "11111111-1111-1111-1111-111111111111");
        (await owner.SendAsync(putPolicyReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        var putPolicyReplay = new HttpRequestMessage(HttpMethod.Put, "/api/savings/settings")
        {
            Content = JsonContent.Create(new { benefitDiscountPercent = 5m, allowDiscountStacking = false })
        };
        putPolicyReplay.Headers.Add("Idempotency-Key", "11111111-1111-1111-1111-111111111111");
        var replayRes = await owner.SendAsync(putPolicyReplay);
        replayRes.StatusCode.Should().Be(HttpStatusCode.OK);
        replayRes.Headers.Contains("Idempotent-Replayed").Should().BeTrue();

        // 4. Ordinary retail item (1000, MSP 980 -> set MSP on _mspProductId=920, apply 10% savings benefit -> 900 < 920) requires below-MSP approval
        await owner.PutAsJsonAsync("/api/savings/settings", new { benefitDiscountPercent = 10m, allowDiscountStacking = false });
        await worker.SendAsync(PostWithKey("/api/savings/enroll", new { customerId = _customerAId }, "r1-enroll"));
        var mspFailResp = await worker.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_mspProductId, 1, null, false, null) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 900m) },
            "Below MSP via benefit", ApplySavingsDiscount: true), "r1-msp-fail"));
        mspFailResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await mspFailResp.Content.ReadAsStringAsync()).Should().Contain("below_msp_approval_required");

        // 5. OverridePricePerUnit = 1000 over special price 850 records IsSavingsSpecialPriceApplied = false
        await owner.PutAsJsonAsync("/api/savings/settings", new { benefitDiscountPercent = 5m, allowDiscountStacking = false });
        await owner.PutAsJsonAsync($"/api/savings/products/{_productId}/special-price", new { specialPrice = 850m });
        var overrideSaleResp = await owner.SendAsync(PostWithKey("/api/pos/checkout", new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, OverridePricePerUnit: 1000m) },
            _customerAId, null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 1000m) },
            "Explicit override"), "r1-override-1"));
        overrideSaleResp.StatusCode.Should().Be(HttpStatusCode.Created, await overrideSaleResp.Content.ReadAsStringAsync());
        var overrideCheckout = await overrideSaleResp.Content.ReadFromJsonAsync<CheckoutResult>(JsonOpts);
        var overrideDetail = await owner.GetFromJsonAsync<SaleDetailDto>($"/api/sales/{overrideCheckout!.SaleId}", JsonOpts);
        overrideDetail!.Items[0].IsSavingsSpecialPriceApplied.Should().BeFalse();
        overrideDetail.Items[0].SavingsSpecialPriceSnapshot.Should().BeNull();

        // 6. FromDate ledger filter preserves opening balance in RunningBalance
        await owner.SendAsync(PostWithKey("/api/savings/deposits",
            new { customerId = _customerAId, amount = 100m, paymentMode = "Cash", entryDate = new DateOnly(2026, 12, 1) }, "r1-led-1"));
        await owner.SendAsync(PostWithKey("/api/savings/withdrawals",
            new { customerId = _customerAId, amount = 20m, paymentMode = "Cash", entryDate = new DateOnly(2026, 12, 10) }, "r1-led-2"));
        var filteredLedger = await owner.GetFromJsonAsync<IReadOnlyList<CustomerSavingsLedgerEntryDto>>(
            $"/api/savings/customers/{_customerAId}/ledger?fromDate=2026-12-05", JsonOpts);
        filteredLedger.Should().HaveCount(1);
        filteredLedger![0].RunningBalance.Should().Be(80m);

        // 7. Gift with DeductStock=true and qty > stock fails cleanly and does not save the gift
        var shortGiftResp = await owner.SendAsync(PostWithKey("/api/savings/gifts", new
        {
            customerId = _customerAId,
            giftType = "SpecialOccasion",
            occasionName = "New Year",
            itemDescription = "Pressure Cooker",
            productId = _productId,
            quantity = 999,
            estimatedValue = 1000m,
            deductStock = true
        }, "r1-gift-short"));
        shortGiftResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await shortGiftResp.Content.ReadAsStringAsync()).Should().Contain("insufficient_stock");
        var gifts = await owner.GetFromJsonAsync<IReadOnlyList<SavingsGiftDto>>($"/api/savings/gifts?customerId={_customerAId}", JsonOpts);
        gifts.Should().BeEmpty();
    }
}
