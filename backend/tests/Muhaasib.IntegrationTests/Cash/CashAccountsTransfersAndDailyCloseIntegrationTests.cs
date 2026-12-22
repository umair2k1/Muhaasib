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
using Muhaasib.Application.Cash;
using Muhaasib.Application.Customers.AccountPayments.RecordCustomerAccountPayment;
using Muhaasib.Application.FinanceOps.Expenses.CreateExpense;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Suppliers.RecordTransaction;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Cash;

[Collection("postgres")]
public class CashAccountsTransfersAndDailyCloseIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _shopAId = Guid.NewGuid();
    private readonly Guid _shopBId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _workerId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();
    private readonly Guid _supplierId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();
    private readonly Guid _zeroStockProductId = Guid.NewGuid();
    private readonly string _subdomain;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public CashAccountsTransfersAndDailyCloseIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _subdomain = "cash12-" + _tenantId.ToString("N")[..8];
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

        var tenant = Tenant.Create("Cash #12 Tenant", subdomain: _subdomain);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var shopA = Branch.Create(_tenantId, "S1", "Shop Alpha", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(shopA, _shopAId);
        var shopB = Branch.Create(_tenantId, "S2", "Shop Beta", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(shopB, _shopBId);
        db.Branches.AddRange(shopA, shopB);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Worker", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.AddRange(ownerRole, workerRole);

        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));
        foreach (var perm in StandardRoles.DefaultWorkerPermissions)
            db.RolePermissions.Add(RolePermission.Create(_workerRoleId, perm));

        var owner = User.Create(_tenantId, "owner@cash12.test", passwordHash, "Owner One");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker = User.Create(_tenantId, "worker@cash12.test", passwordHash, "Worker One");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerId);
        db.Users.AddRange(owner, worker);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerId, _shopAId, true),
            UserBranch.Create(_ownerId, _shopBId, false),
            UserBranch.Create(_workerId, _shopAId, true),
            UserBranch.Create(_workerId, _shopBId, false));

        var ownerDev = Device.CreateApprovedBootstrap(_tenantId, "dev-owner-12", "Owner Phone", DevicePlatform.Android, _ownerId, now);
        var workerDev = Device.CreateApprovedBootstrap(_tenantId, "dev-worker-12", "Worker Phone", DevicePlatform.Android, _workerId, now);
        db.Devices.AddRange(ownerDev, workerDev);

        var customer = Customer.Create(_tenantId, "Ramesh Customer", "9999900012", null, now);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, _customerId);
        db.Customers.Add(customer);

        var supplier = Supplier.Create(_tenantId, "Metro Supplier", "9999900099", null, null, null, now);
        typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(supplier, _supplierId);
        db.Suppliers.Add(supplier);

        var product = Product.Create(_tenantId, "Phone Charger", "Accessories", sellPrice: 5000m, purchasePrice: 3000m, gstRate: 0m, hsnCode: null, createdAt: now);
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(product, _productId);
        var zeroStockProduct = Product.Create(_tenantId, "Cable Zero", "Accessories", sellPrice: 1000m, purchasePrice: 500m, gstRate: 0m, hsnCode: null, createdAt: now);
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(zeroStockProduct, _zeroStockProductId);
        db.Products.AddRange(product, zeroStockProduct);

        var invA = BranchInventory.Create(_tenantId, _shopAId, _productId);
        invA.IncreaseStock(10, 3000m);
        var invZero = BranchInventory.Create(_tenantId, _shopAId, _zeroStockProductId);
        db.BranchInventories.AddRange(invA, invZero);

        db.ExpenseCategories.Add(ExpenseCategory.Create(_tenantId, "Misc", now));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@oId, @oRole, NULL), (@wId, @wRole, NULL);", conn);
        cmd.Parameters.AddWithValue("oId", _ownerId);
        cmd.Parameters.AddWithValue("oRole", _ownerRoleId);
        cmd.Parameters.AddWithValue("wId", _workerId);
        cmd.Parameters.AddWithValue("wRole", _workerRoleId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT public.delete_tenant_data_for_restore(@tId); DELETE FROM public.tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        await cmd.ExecuteNonQueryAsync();
        _factory.Dispose();
    }

    private async Task<HttpClient> LoginAsync(string email, string deviceId, Guid? branchId = null)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Device-Id", deviceId);
        client.DefaultRequestHeaders.Add("X-Branch-Id", (branchId ?? _shopAId).ToString());
        client.DefaultRequestHeaders.Host = $"{_subdomain}.localhost";

        var resp = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email,
            password = "Password123!"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var token = body.GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static HttpRequestMessage WithIdem(HttpMethod method, string url, object? payload = null, string? key = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (payload is not null)
            req.Content = JsonContent.Create(payload);
        return req;
    }

    [Fact]
    public async Task FullCashWorkflow_AccountsTransfersSpecExampleClosingGuardReopenAndBackupRoundtrip()
    {
        using var owner = await LoginAsync("owner@cash12.test", "dev-owner-12", _shopAId);
        using var worker = await LoginAsync("worker@cash12.test", "dev-worker-12", _shopAId);

        using var scope = _factory.Services.CreateScope();
        var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();
        var today = clock.BusinessDate;

        // 1. Provision default system accounts (ShopCash S1/S2, PendingVerificationClearing, CardClearing, SupplierPayables, CustomerSavingsLiability)
        var ensureResp = await owner.PostAsync("/api/cash/accounts/ensure-defaults", null);
        ensureResp.StatusCode.Should().Be(HttpStatusCode.OK, await ensureResp.Content.ReadAsStringAsync());
        var accounts = (await ensureResp.Content.ReadFromJsonAsync<IReadOnlyList<FinancialAccountDto>>(JsonOpts))!;

        var shopACash = accounts.Single(a => a.AccountType == FinancialAccountType.ShopCash && a.BranchId == _shopAId);
        var shopBCash = accounts.Single(a => a.AccountType == FinancialAccountType.ShopCash && a.BranchId == _shopBId);
        accounts.Should().Contain(a => a.AccountType == FinancialAccountType.PendingVerificationClearing);
        accounts.Should().Contain(a => a.AccountType == FinancialAccountType.CardClearing);
        accounts.Should().Contain(a => a.AccountType == FinancialAccountType.SupplierPayables);
        accounts.Should().Contain(a => a.AccountType == FinancialAccountType.CustomerSavingsLiability);

        // 2. Owner creates a Bank account (masked last 4 only) & WorkerCash account; worker cannot create accounts (403)
        var workerCreateAcct = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/accounts",
            new { code = "BNK-NO", name = "Blocked", accountType = "Bank" }));
        workerCreateAcct.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var bankResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/accounts",
            new
            {
                code = "BNK-HDFC",
                name = "HDFC Current",
                accountType = "Bank",
                bankName = "HDFC Bank",
                accountNumberLast4 = "4321"
            }));
        bankResp.StatusCode.Should().Be(HttpStatusCode.Created, await bankResp.Content.ReadAsStringAsync());
        var bank = (await bankResp.Content.ReadFromJsonAsync<FinancialAccountDto>(JsonOpts))!;
        bank.AccountNumberLast4.Should().Be("4321");

        // 3. Open daily cash session for Shop A with ₹10,000 opening cash (req §12.3 spec example)
        var openResp = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/sessions/open",
            new { branchId = _shopAId, openingCash = 10000m, businessDate = today, notes = "Morning float" }));
        openResp.StatusCode.Should().Be(HttpStatusCode.Created, await openResp.Content.ReadAsStringAsync());
        var session = (await openResp.Content.ReadFromJsonAsync<DailyCashSessionDto>(JsonOpts))!;
        session.OpeningCash.Should().Be(10000m);
        session.Status.Should().Be(DailyCashSessionStatus.Open);

        // 4. Record spec-example cash movements:
        //    + Cash sale: ₹5,000 (1 x Phone Charger @ 5000, paid Cash to shopACash)
        var saleResp = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                CustomerId: _customerId,
                WalkInCustomerName: null,
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 5000m, shopACash.Id) },
                Description: "Spec example cash sale")));
        saleResp.StatusCode.Should().Be(HttpStatusCode.Created, await saleResp.Content.ReadAsStringAsync());

        //    + Direct customer cash payment: ₹2,000
        var custPayResp = await worker.SendAsync(WithIdem(HttpMethod.Post, $"/api/customers/{_customerId}/payments",
            new RecordCustomerAccountPaymentCommand(_customerId, 2000m, PaymentMode.Cash, _shopAId, "RCPT-1", "Udhaar receipt", PaymentAccountId: shopACash.Id)));
        custPayResp.StatusCode.Should().Be(HttpStatusCode.Created, await custPayResp.Content.ReadAsStringAsync());

        //    - Cash expense: ₹1,000
        var expResp = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/expenses",
            new CreateExpenseCommand("Tea & cleaning", 1000m, "Misc", today, _shopAId, "Daily shop expense", ExpensePaymentMode.Cash, shopACash.Id)));
        expResp.StatusCode.Should().Be(HttpStatusCode.OK, await expResp.Content.ReadAsStringAsync());

        //    - Internal transfer (Bank Deposit): ₹3,000 Shop A Cash -> HDFC Bank (zero P&L impact!)
        var transferKey = Guid.NewGuid().ToString();
        var trResp = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/transfers",
            new { fromAccountId = shopACash.Id, toAccountId = bank.Id, amount = 3000m, transferDate = today, reference = "SLIP-101", notes = "Bank deposit" },
            transferKey));
        trResp.StatusCode.Should().Be(HttpStatusCode.Created, await trResp.Content.ReadAsStringAsync());
        var transfer = (await trResp.Content.ReadFromJsonAsync<InternalTransferDto>(JsonOpts))!;
        transfer.Amount.Should().Be(3000m);

        // Idempotent replay returns same transfer
        var trReplay = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/transfers",
            new { fromAccountId = shopACash.Id, toAccountId = bank.Id, amount = 3000m, transferDate = today, reference = "SLIP-101", notes = "Bank deposit" },
            transferKey));
        trReplay.StatusCode.Should().Be(HttpStatusCode.Created);
        trReplay.Headers.Contains("Idempotent-Replayed").Should().BeTrue();

        // Confirm internal transfer created balanced double-sided ledger entries and did NOT affect daily sales revenue
        var bankLedger = (await owner.GetFromJsonAsync<FinancialAccountLedgerResponseDto>($"/api/cash/accounts/{bank.Id}/ledger", JsonOpts))!;
        bankLedger.ClosingBalance.Should().Be(3000m);
        var shopALedger = (await owner.GetFromJsonAsync<FinancialAccountLedgerResponseDto>($"/api/cash/accounts/{shopACash.Id}/ledger", JsonOpts))!;
        // Attributed cash movements now post directly to ShopCash ledger:
        // +5000 (cash sale) + 2000 (cust payment) - 1000 (expense) - 3000 (bank deposit) = +3000
        shopALedger.ClosingBalance.Should().Be(3000m);

        var dailySales = (await owner.GetFromJsonAsync<DailySalesReportDto>($"/api/reports/daily-sales?date={today:yyyy-MM-dd}&branchIds={_shopAId}", JsonOpts))!;
        dailySales.Sales.Revenue.Should().Be(5000m); // ₹3,000 internal transfer is NOT income!

        // 5. Verify day-end closing report matches the exact spec example:
        //    10,000 + 5,000 + 2,000 - 1,000 - 3,000 = 13,000!
        var report = (await owner.GetFromJsonAsync<DayEndClosingReportDto>(
            $"/api/reports/day-end-closing?branchId={_shopAId}&date={today:yyyy-MM-dd}", JsonOpts))!;
        report.OpeningCash.Should().Be(10000m);
        report.CashCalculation.CashSalesCollected.Should().Be(5000m);
        report.CashCalculation.CustomerCashPaymentsTotal.Should().Be(2000m);
        report.CashCalculation.CashExpensesOut.Should().Be(1000m);
        report.BankDepositsOut.Should().Be(3000m);
        report.ExpectedClosingCash.Should().Be(13000m);

        // 6. Seed a zero-stock sale (creates PendingStockDiscrepancy #6) and verify it appears in day-end closing report
        var zeroSaleResp = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_zeroStockProductId, 1, null, false, null) },
                CustomerId: _customerId,
                WalkInCustomerName: null,
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: Array.Empty<CheckoutPayment>(),
                Description: "Credit zero-stock sale")));
        zeroSaleResp.StatusCode.Should().Be(HttpStatusCode.Created, await zeroSaleResp.Content.ReadAsStringAsync());

        // Add a Wasooli cash collection (held by worker, NOT yet deposited) and confirm shop expected cash stays ₹13,000!
        var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var seedDb = new MuhaasibDbContext(ownerOpts, new NullAccessScope()))
        {
            var wp = CustomerAccountPayment.Create(_tenantId, _customerId, _shopAId, 750m, PaymentMode.Cash, today, _workerId, "WAS-1", null, DateTimeOffset.UtcNow, "dev-worker-12");
            var wc = WasooliCollection.Create(_tenantId, wp.Id, null, _customerId, _shopAId, _workerId, _workerId, WasooliCollectionSource.WorkerDeclared, 750m, PaymentMode.Cash, today, DateTimeOffset.UtcNow, "WAS-1");
            var wl = WorkerCashLedgerEntry.CreateDebit(_tenantId, _workerId, _shopAId, WorkerCashLedgerEntryType.CollectionDeclared, 750m, today, wc.Id, _workerId, DateTimeOffset.UtcNow, "dev-worker-12");
            seedDb.CustomerAccountPayments.Add(wp);
            seedDb.WasooliCollections.Add(wc);
            seedDb.WorkerCashLedgerEntries.Add(wl);

            var savAcct = CustomerSavingsAccount.Create(_tenantId, _customerId, _ownerId, "dev-owner-12", DateTimeOffset.UtcNow);
            var savDep = CustomerSavingsLedgerEntry.CreateDeposit(_tenantId, savAcct.Id, _customerId, _shopAId, 500m, today, SavingsPaymentMode.UPI, null, "SAV-1", null, _ownerId, "dev-owner-12", null, DateTimeOffset.UtcNow);
            seedDb.CustomerSavingsAccounts.Add(savAcct);
            seedDb.CustomerSavingsLedgerEntries.Add(savDep);
            await seedDb.SaveChangesAsync();
        }

        // Verify live report shows pending stock discrepancy, credit given, savings liability, and wasooli worker cash SEPARATELY
        var report2 = (await owner.GetFromJsonAsync<DayEndClosingReportDto>(
            $"/api/reports/day-end-closing?branchId={_shopAId}&date={today:yyyy-MM-dd}", JsonOpts))!;
        report2.ExpectedClosingCash.Should().Be(13000m); // Worker-held cash & UPI savings do NOT inflate shop drawer!
        report2.CreditGiven.Should().Be(1000m);
        report2.SavingsDepositsCollected.Should().Be(500m);
        report2.WorkerCashCollectedTotal.Should().Be(750m);
        report2.PendingStockDiscrepancyCount.Should().Be(1);

        // Verify unified control accounts read live balances from specialized ledgers
        var updatedAccounts = (await owner.GetFromJsonAsync<IReadOnlyList<FinancialAccountDto>>("/api/cash/accounts", JsonOpts))!;
        updatedAccounts.Single(a => a.AccountType == FinancialAccountType.CustomerSavingsLiability).Balance.Should().Be(500m);

        // 7. Submit closing with discrepancy: missing reason rejected (422)
        var noReasonResp = await worker.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/sessions/{session.Id}/submit-closing",
            new { countedClosingCash = 12850m }));
        noReasonResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await noReasonResp.Content.ReadAsStringAsync()).Should().Contain("cash_discrepancy_reason_required");

        // Submit with reason -> PendingApproval
        var submitResp = await worker.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/sessions/{session.Id}/submit-closing",
            new { countedClosingCash = 12850m, discrepancyReason = "₹150 short in notes" }));
        submitResp.StatusCode.Should().Be(HttpStatusCode.OK, await submitResp.Content.ReadAsStringAsync());
        var pending = (await submitResp.Content.ReadFromJsonAsync<DailyCashSessionDto>(JsonOpts))!;
        pending.Status.Should().Be(DailyCashSessionStatus.PendingApproval);
        pending.ExpectedClosingCash.Should().Be(13000m);
        pending.CountedClosingCash.Should().Be(12850m);
        pending.DiscrepancyAmount.Should().Be(-150m);

        // Reserved system code rejected on custom account creation (409)
        var reservedResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/accounts",
            new { code = "CLR-PENDING", name = "Duplicate Reserved", accountType = "Bank" }));
        reservedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await reservedResp.Content.ReadAsStringAsync()).Should().Contain("reserved_financial_account_code");

        // Owner creates a branchless WorkerCash account for Owner; worker cannot read Owner's WorkerCash balance (CWE-862)
        var ownerWorkerCashResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/accounts",
            new { code = "WCASH-OWN", name = "Owner Wallet", accountType = "WorkerCash", ownerUserId = _ownerId }));
        ownerWorkerCashResp.StatusCode.Should().Be(HttpStatusCode.Created, await ownerWorkerCashResp.Content.ReadAsStringAsync());
        var ownerWorkerCash = (await ownerWorkerCashResp.Content.ReadFromJsonAsync<FinancialAccountDto>(JsonOpts))!;

        var workerList = (await worker.GetFromJsonAsync<IReadOnlyList<FinancialAccountDto>>("/api/cash/accounts", JsonOpts))!;
        workerList.Should().NotContain(a => a.Id == ownerWorkerCash.Id);
        var workerLedgerAttempt = await worker.GetAsync($"/api/cash/accounts/{ownerWorkerCash.Id}/ledger");
        workerLedgerAttempt.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Worker cannot approve discrepancy without Owner role (403)
        var workerApprove = await worker.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/sessions/{session.Id}/approve",
            new { notes = "Self approve", expectedRowVersion = pending.RowVersion }));
        workerApprove.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner approval requires ExpectedRowVersion bound to reviewed submission
        var missingVerApprove = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/sessions/{session.Id}/approve",
            new { notes = "No rowVersion" }));
        missingVerApprove.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Owner approves -> Closed
        var approveResp = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/sessions/{session.Id}/approve",
            new { notes = "Approved shortage", expectedRowVersion = pending.RowVersion }));
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK, await approveResp.Content.ReadAsStringAsync());
        var closed = (await approveResp.Content.ReadFromJsonAsync<DailyCashSessionDto>(JsonOpts))!;
        closed.Status.Should().Be(DailyCashSessionStatus.Closed);

        // 8. Closed day blocks further postings for Shop A / today (API-enforced 409 cash_day_closed)
        var blockedSale = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                Lines: new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                CustomerId: null, WalkInCustomerName: "Late Buyer", InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 5000m) },
                Description: "Should be blocked")));
        blockedSale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await blockedSale.Content.ReadAsStringAsync()).Should().Contain("cash_day_closed");

        var blockedExpense = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/expenses",
            new CreateExpenseCommand("Late expense", 100m, "Misc", today, _shopAId, "Blocked", ExpensePaymentMode.Cash)));
        blockedExpense.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await blockedExpense.Content.ReadAsStringAsync()).Should().Contain("cash_day_closed");

        var blockedTransfer = await worker.SendAsync(WithIdem(HttpMethod.Post, "/api/cash/transfers",
            new { fromAccountId = shopACash.Id, toAccountId = shopBCash.Id, amount = 500m, transferDate = today }));
        blockedTransfer.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await blockedTransfer.Content.ReadAsStringAsync()).Should().Contain("cash_day_closed");

        // 9. Worker cannot reopen (403); Owner reopens with reason -> postings allowed again
        var workerReopen = await worker.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/sessions/{session.Id}/reopen",
            new { reason = "Unauthorized reopen" }));
        workerReopen.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var reopenResp = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/sessions/{session.Id}/reopen",
            new { reason = "Need to reverse duplicate bank deposit" }));
        reopenResp.StatusCode.Should().Be(HttpStatusCode.OK, await reopenResp.Content.ReadAsStringAsync());
        var reopened = (await reopenResp.Content.ReadFromJsonAsync<DailyCashSessionDto>(JsonOpts))!;
        reopened.Status.Should().Be(DailyCashSessionStatus.Open);
        reopened.ReopenCount.Should().Be(1);

        // Now owner can reverse the internal transfer on the reopened day (worker cannot reverse -> 403)
        var workerRev = await worker.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/transfers/{transfer.Id}/reverse",
            new { reason = "Worker reverse attempt" }));
        workerRev.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var revResp = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/cash/transfers/{transfer.Id}/reverse",
            new { reason = "Duplicate deposit slip", reversalDate = today }));
        revResp.StatusCode.Should().Be(HttpStatusCode.Created, await revResp.Content.ReadAsStringAsync());
        var reversal = (await revResp.Content.ReadFromJsonAsync<InternalTransferDto>(JsonOpts))!;
        reversal.IsReversal.Should().BeTrue();
        reversal.ReversalOfTransferId.Should().Be(transfer.Id);

        var bankLedgerAfterRev = (await owner.GetFromJsonAsync<FinancialAccountLedgerResponseDto>($"/api/cash/accounts/{bank.Id}/ledger", JsonOpts))!;
        bankLedgerAfterRev.ClosingBalance.Should().Be(0m);

        // Verify session detail exposes immutable append-only event audit trail
        var detail = (await owner.GetFromJsonAsync<DailyCashSessionDetailDto>($"/api/cash/sessions/{session.Id}", JsonOpts))!;
        detail.Events.Select(e => e.EventType).Should().Equal(
            DailyCashSessionEventType.Opened,
            DailyCashSessionEventType.ClosingSubmitted,
            DailyCashSessionEventType.ClosingApproved,
            DailyCashSessionEventType.DayReopened);

        // 10. Append-only PostgreSQL privilege check under storeos_app
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            foreach (var table in new[] { "internal_transfers", "financial_account_ledger_entries", "daily_cash_session_events" })
            {
                await using var updCmd = new NpgsqlCommand($"UPDATE public.{table} SET tenant_id = tenant_id WHERE false;", appConn);
                var ex = await Assert.ThrowsAsync<PostgresException>(() => updCmd.ExecuteNonQueryAsync());
                ex.SqlState.Should().Be("42501", $"{table} must revoke UPDATE from storeos_app");
            }
        }

        // 11. Backup export & full restore roundtrip preserves all cash tables and paymentAccountIds
        var exportResp = await owner.PostAsync("/api/tenant/export", null);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK, await exportResp.Content.ReadAsStringAsync());
        var backup = (await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts))!;
        backup.FinancialAccounts.Should().NotBeNullOrEmpty();
        backup.InternalTransfers.Should().HaveCount(2);
        backup.FinancialAccountLedgerEntries.Should().HaveCount(7); // 3 attributed payments + 2 transfer + 2 reversal
        backup.DailyCashSessions.Should().HaveCount(1);
        backup.DailyCashSessionEvents.Should().HaveCount(4);

        // Pre-cash backup omitting all 5 cash collections must be rejected when cash data exists
        var legacyBackup = backup with
        {
            FinancialAccounts = null,
            InternalTransfers = null,
            FinancialAccountLedgerEntries = null,
            DailyCashSessions = null,
            DailyCashSessionEvents = null
        };
        var legacyImportResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/tenant/import", legacyBackup));
        legacyImportResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await legacyImportResp.Content.ReadAsStringAsync()).Should().Contain("legacy_backup_missing_cash_data");

        var importResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/tenant/import", backup));
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, await importResp.Content.ReadAsStringAsync());

        var accountsAfterRestore = (await owner.GetFromJsonAsync<IReadOnlyList<FinancialAccountDto>>("/api/cash/accounts", JsonOpts))!;
        accountsAfterRestore.Single(a => a.Id == bank.Id).Balance.Should().Be(0m);
        accountsAfterRestore.Single(a => a.AccountType == FinancialAccountType.CustomerSavingsLiability).Balance.Should().Be(500m);

        var detailAfterRestore = (await owner.GetFromJsonAsync<DailyCashSessionDetailDto>($"/api/cash/sessions/{session.Id}", JsonOpts))!;
        detailAfterRestore.Events.Should().HaveCount(4);
        detailAfterRestore.LiveCashCalculation.ExpectedClosingCash.Should().Be(16000m); // 13,000 + reversed ₹3,000 deposit!
    }
}
