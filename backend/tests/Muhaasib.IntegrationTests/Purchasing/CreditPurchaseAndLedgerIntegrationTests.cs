using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Purchasing.GetPurchases;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Suppliers.CreateReturn;
using Muhaasib.Application.Suppliers.GetSupplierPayable;
using Muhaasib.Application.Suppliers.GetSupplierTransactions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Purchasing;

[Collection("postgres")]
public class CreditPurchaseAndLedgerIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private readonly Guid _supplierId = Guid.NewGuid();
    private Guid _productId;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public CreditPurchaseAndLedgerIntegrationTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Credit Purchase Tenant", subdomain: "crp-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "CP1", "Credit Purchase Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var product = Product.Create(_tenantId, "Pressure Cooker 5L", "Cookware", 2500m, 1500m, 18m, "73239390");
        db.Products.Add(product);
        _productId = product.Id;

        var supplier = Supplier.Create(_tenantId, "National Cookware Distributors", "9876500001", "Mumbai", "Cookware", null);
        typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(supplier, _supplierId);
        db.Suppliers.Add(supplier);

        var role = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);
        db.RolePermissions.Add(RolePermission.Create(_roleId, PermissionCatalog.PurchasesManage));
        db.RolePermissions.Add(RolePermission.Create(_roleId, PermissionCatalog.InventoryManage));

        var user = User.Create(_tenantId, "buyer@test.com", passwordHash, "Buyer");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _userId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_userId, _branchId, isDefault: true));
        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "test-device", "Test Device", DevicePlatform.Web, _userId, DateTimeOffset.UtcNow));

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
            "DELETE FROM invoice_sequences WHERE tenant_id = @tId; " +
            "DELETE FROM user_role_assignments WHERE user_id = @uId; " +
            "DELETE FROM user_branches WHERE user_id = @uId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM financial_account_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM financial_accounts WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE id = @uId; " +
            "DELETE FROM role_permissions WHERE role_id = @rId; " +
            "DELETE FROM roles WHERE id = @rId; " +
            "DELETE FROM debit_note_items WHERE tenant_id = @tId; " +
            "DELETE FROM debit_notes WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_return_items WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_returns WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_transactions WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_pools WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_movements WHERE tenant_id = @tId; " +
            "DELETE FROM branch_inventory WHERE tenant_id = @tId; " +
            "DELETE FROM purchases WHERE tenant_id = @tId; " +
            "DELETE FROM purchase_invoices WHERE tenant_id = @tId; " +
            "DELETE FROM suppliers WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE id = @bId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("uId", _userId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("bId", _branchId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private HttpClient CreateClient()
    {
        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwtService.IssueAccessToken(
            _userId, _tenantId, allBranches: true, Array.Empty<Guid>(),
            new[] { PermissionCatalog.PurchasesManage, PermissionCatalog.InventoryManage },
            tokenVersion: 1, deviceId: "test-device");
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add(BranchContextMiddleware.HeaderName, _branchId.ToString());
        return client;
    }

    [Fact]
    public async Task CreditAndPartiallyPaidPurchases_PostAtomically_ReconcilePayable_AndAppearInUnifiedHistoryWithReturns()
    {
        using var client = CreateClient();
        var paymentAccountId = Guid.NewGuid();
        var acctOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var acctDb = new MuhaasibDbContext(acctOpts, new NullAccessScope()))
        {
            await acctDb.FinancialAccounts.AddAsync(Muhaasib.Domain.Cash.FinancialAccount.Rehydrate(
                paymentAccountId, _tenantId, "BNK-PUR1", "Purchase Bank", Muhaasib.Domain.Cash.FinancialAccountType.Bank,
                null, null, "Test Bank", "5678", null, false, true, _userId, "dev-1",
                TimeProvider.System.GetUtcNow(), TimeProvider.System.GetUtcNow()));
            await acctDb.SaveChangesAsync();
        }

        // 1. Invalid payment (amountPaid > total) rejected before creating stock or ledger rows
        var overpayResp = await client.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 2, 1000m, _supplierId, null, null, null, new DateOnly(2026, 12, 10), "INV-BAD", null,
            AmountPaid: 2500m, PaymentMode: SupplierPaymentMode.Cash));
        overpayResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await overpayResp.Content.ReadAsStringAsync()).Should().Contain("Amount paid cannot exceed total purchase amount.");

        // 2. Pure credit purchase: 5 * 1000 = 5000 (amountPaid = 0, mode omitted -> Credit)
        var creditResp = await client.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 5, 1000m, _supplierId, "National Cookware Distributors", null, null,
            new DateOnly(2026, 12, 11), "INV-CR-01", null));
        creditResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var creditResult = (await creditResp.Content.ReadFromJsonAsync<StockInResult>(JsonOpts))!;
        creditResult.NewStockQty.Should().Be(5);
        creditResult.TotalAmount.Should().Be(5000m);
        creditResult.AmountPaid.Should().Be(0m);
        creditResult.OutstandingAmount.Should().Be(5000m);
        creditResult.PaymentMode.Should().Be(SupplierPaymentMode.Credit);

        // 3. Partially paid purchase with landed costs:
        //    Base = 4 * 1000 = 4000, Freight = 500, Discount = 200, Tax = 100 => TotalLandedCost = 4400
        //    AmountPaid = 1400 (BankTransfer) => Outstanding = 3000
        var partialResp = await client.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 4, 1000m, _supplierId, "National Cookware Distributors", null, null,
            new DateOnly(2026, 12, 12), "INV-PT-02", null,
            Freight: 500m, PurchaseDiscount: 200m, NonCreditableTax: 100m,
            AmountPaid: 1400m, PaymentMode: SupplierPaymentMode.BankTransfer, PaymentAccountId: paymentAccountId));
        partialResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var partialResult = (await partialResp.Content.ReadFromJsonAsync<StockInResult>(JsonOpts))!;
        partialResult.NewStockQty.Should().Be(9);
        partialResult.TotalAmount.Should().Be(4400m);
        partialResult.AmountPaid.Should().Be(1400m);
        partialResult.OutstandingAmount.Should().Be(3000m);
        partialResult.PaymentMode.Should().Be(SupplierPaymentMode.BankTransfer);
        partialResult.PaymentAccountId.Should().Be(paymentAccountId);

        // 4. Verify GET /api/purchases returns totals & payment metadata
        var listPurchases = (await client.GetFromJsonAsync<PagedResult<PurchaseDto>>("/api/purchases", JsonOpts))!;
        listPurchases.Items.Should().Contain(p =>
            p.Id == partialResult.PurchaseId
            && p.TotalAmount == 4400m
            && p.AmountPaid == 1400m
            && p.OutstandingAmount == 3000m
            && p.PaymentMode == SupplierPaymentMode.BankTransfer
            && p.PaymentAccountId == paymentAccountId);

        // 5. Supplier payable after credit (5000) + partial (4400 - 1400 = 3000) = 8000
        var payable1 = (await client.GetFromJsonAsync<SupplierPayableDto>($"/api/suppliers/{_supplierId}/ledger", JsonOpts))!;
        payable1.Balance.Should().Be(8000m);

        // 6. Supplier return (PayableDeduction) of 1 unit @ 1000 reduces payable to 7000
        var returnResp = await client.PostAsJsonAsync("/api/supplier-returns", new CreateSupplierReturnCommand(
            _supplierId,
            new DateOnly(2026, 12, 13),
            new[] { new ReturnLineInput(_productId, "Pressure Cooker 5L", 1, 1000m, 1000m, null) },
            SettlementType.PayableDeduction,
            "Damaged lid",
            null));
        returnResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var payable2 = (await client.GetFromJsonAsync<SupplierPayableDto>($"/api/suppliers/{_supplierId}/ledger", JsonOpts))!;
        payable2.Balance.Should().Be(7000m);

        // 7. Unified supplier transaction history includes BOTH bills, the upfront payment, AND the return credit
        var history = (await client.GetFromJsonAsync<PagedResult<SupplierTransactionDto>>(
            $"/api/suppliers/{_supplierId}/transactions", JsonOpts))!;
        history.TotalCount.Should().Be(4);
        history.Items.Should().Contain(t => t.Type == SupplierLedgerEntryType.Bill && t.Credit == 5000m && t.ReferenceNo == "INV-CR-01");
        history.Items.Should().Contain(t => t.Type == SupplierLedgerEntryType.Bill && t.Credit == 4400m && t.ReferenceNo == "INV-PT-02");
        history.Items.Should().Contain(t => t.Type == SupplierLedgerEntryType.Payment
            && t.Debit == 1400m
            && t.PaymentMode == SupplierPaymentMode.BankTransfer
            && t.PaymentAccountId == paymentAccountId
            && t.ReferenceNo == "INV-PT-02");
        history.Items.Should().Contain(t => t.Type == SupplierLedgerEntryType.ReturnCredit && t.Debit == 1000m);

        // Confirm history ledger sum reconciles exactly to supplier payable
        var ledgerBalance = history.Items.Sum(t => t.Credit - t.Debit);
        ledgerBalance.Should().Be(7000m);

        // 8. Filtering unified history by type=ReturnCredit returns the return entry only
        var returnsOnly = (await client.GetFromJsonAsync<PagedResult<SupplierTransactionDto>>(
            $"/api/suppliers/{_supplierId}/transactions?type=ReturnCredit", JsonOpts))!;
        returnsOnly.TotalCount.Should().Be(1);
        returnsOnly.Items.Single().Debit.Should().Be(1000m);

        // 9. Component-rounded landed cost (1.005 + 0.005 => 1.01 + 0.01 = 1.02) matches StockInValidator & Purchase.Create
        var roundingResp = await client.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 1.005m, null, null, null, null,
            new DateOnly(2026, 12, 14), null, null,
            Freight: 0.005m,
            AmountPaid: 1.02m, PaymentMode: SupplierPaymentMode.Cash));
        roundingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var roundingRes = (await roundingResp.Content.ReadFromJsonAsync<StockInResult>(JsonOpts))!;
        roundingRes.TotalAmount.Should().Be(1.02m);
        roundingRes.AmountPaid.Should().Be(1.02m);
        roundingRes.OutstandingAmount.Should().Be(0m);

        // 10. Manual payment referencing an existing bill's transaction ID never collides with the bill,
        //     and duplicate blank-reference payments preserve distinct transaction IDs across pageSize=1 pages.
        var billTxn = history.Items.First(t => t.Type == SupplierLedgerEntryType.Bill && t.ReferenceNo == "INV-CR-01");
        var refGuidPayResp = await client.PostAsJsonAsync($"/api/suppliers/{_supplierId}/transactions", new
        {
            Type = SupplierTransactionType.Payment,
            Amount = 500m,
            PaymentMode = SupplierPaymentMode.UPI,
            ReferenceNo = billTxn.Id.ToString(),
            TxnDate = new DateOnly(2026, 12, 15),
            Notes = "Payment citing bill txn id"
        });
        refGuidPayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var refGuidPayId = (await refGuidPayResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var blankPay1Resp = await client.PostAsJsonAsync($"/api/suppliers/{_supplierId}/transactions", new
        {
            Type = SupplierTransactionType.Payment,
            Amount = 250m,
            PaymentMode = SupplierPaymentMode.Cash,
            ReferenceNo = "   ",
            TxnDate = new DateOnly(2026, 12, 16),
            Notes = "Blank ref payment A"
        });
        blankPay1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var blankPay1Id = (await blankPay1Resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var blankPay2Resp = await client.PostAsJsonAsync($"/api/suppliers/{_supplierId}/transactions", new
        {
            Type = SupplierTransactionType.Payment,
            Amount = 250m,
            PaymentMode = SupplierPaymentMode.BankTransfer,
            ReferenceNo = "   ",
            TxnDate = new DateOnly(2026, 12, 16),
            Notes = "Blank ref payment B"
        });
        blankPay2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var blankPay2Id = (await blankPay2Resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var refCheckPage = (await client.GetFromJsonAsync<PagedResult<SupplierTransactionDto>>(
            $"/api/suppliers/{_supplierId}/transactions?fromDate=2026-12-15&toDate=2026-12-15", JsonOpts))!;
        refCheckPage.Items.Single().Id.Should().Be(refGuidPayId);
        refCheckPage.Items.Single().Notes.Should().Be("Payment citing bill txn id");

        var blankPage1 = (await client.GetFromJsonAsync<PagedResult<SupplierTransactionDto>>(
            $"/api/suppliers/{_supplierId}/transactions?fromDate=2026-12-16&toDate=2026-12-16&page=1&pageSize=1", JsonOpts))!;
        var blankPage2 = (await client.GetFromJsonAsync<PagedResult<SupplierTransactionDto>>(
            $"/api/suppliers/{_supplierId}/transactions?fromDate=2026-12-16&toDate=2026-12-16&page=2&pageSize=1", JsonOpts))!;
        new[] { blankPage1.Items.Single().Id, blankPage2.Items.Single().Id }
            .Should().BeEquivalentTo(new[] { blankPay1Id, blankPay2Id });
        new[] { blankPage1.Items.Single().Notes, blankPage2.Items.Single().Notes }
            .Should().BeEquivalentTo(new[] { "Blank ref payment A", "Blank ref payment B" });

        // 11. Cross-tenant supplier ID rejected before creating purchase/stock/ledger rows.
        var foreignTenantId = Guid.NewGuid();
        var foreignSupplierId = Guid.NewGuid();
        var ownerOptions = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var ownerDb = new MuhaasibDbContext(ownerOptions, new NullAccessScope()))
        {
            var foreignTenant = Tenant.Create("Foreign Supplier Tenant", subdomain: "fs-" + foreignTenantId.ToString("N")[..8]);
            foreignTenant.Deactivate();
            typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(foreignTenant, foreignTenantId);
            ownerDb.Tenants.Add(foreignTenant);

            var foreignSupplier = Supplier.Create(foreignTenantId, "Other Tenant Vendor", "9999999999", null, null, null);
            typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(foreignSupplier, foreignSupplierId);
            ownerDb.Suppliers.Add(foreignSupplier);
            await ownerDb.SaveChangesAsync();
        }
        try
        {
            var crossTenantResp = await client.PostAsJsonAsync("/api/purchases", new StockInCommand(
                _productId, 2, 500m, foreignSupplierId, "Other Tenant Vendor", null, null,
                new DateOnly(2026, 12, 17), "INV-CROSS", null,
                AmountPaid: 200m, PaymentMode: SupplierPaymentMode.Cash));
            crossTenantResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await crossTenantResp.Content.ReadAsStringAsync()).Should().Contain("supplier_not_found");
        }
        finally
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cleanup = new NpgsqlCommand(
                "DELETE FROM suppliers WHERE tenant_id = @ft; DELETE FROM tenants WHERE id = @ft;", conn);
            cleanup.Parameters.AddWithValue("ft", foreignTenantId);
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}
