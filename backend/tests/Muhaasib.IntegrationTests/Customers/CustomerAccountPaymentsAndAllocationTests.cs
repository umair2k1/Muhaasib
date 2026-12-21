using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Customers.AccountPayments.AllocateAllCustomerPaymentsFifo;
using Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerAccountPayments;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;
using Muhaasib.Application.Customers.AccountPayments.RecordCustomerAccountPayment;
using Muhaasib.Application.Customers.GetCreditBalance;
using Muhaasib.Application.Customers.GetCustomerLedger;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Sales.Search;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Jobs;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Customers;

[Collection("postgres")]
public class CustomerAccountPaymentsAndAllocationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _branchAOnlyUserId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();
    private readonly Guid _otherCustomerId = Guid.NewGuid();

    private string _ownerToken = default!;
    private string _branchAOnlyToken = default!;

    public CustomerAccountPaymentsAndAllocationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("ObjectStorage:Endpoint", "http://127.0.0.1:9000");
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("Password123!");
        await using var db = CreateOwnerDb();

        var tenant = Tenant.Create("AcctPay Tenant", subdomain: "ap-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "SA", "Shop Alpha");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "SB", "Shop Beta");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        var ownerRole = Role.Create(_tenantId, "Owner");
        db.Roles.Add(ownerRole);
        db.RolePermissions.Add(RolePermission.Create(ownerRole.Id, "pos:checkout"));
        db.RolePermissions.Add(RolePermission.Create(ownerRole.Id, "reports:read"));
        db.RolePermissions.Add(RolePermission.Create(ownerRole.Id, "settings:manage"));

        var role = Role.Create(_tenantId, "Staff");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);
        db.RolePermissions.Add(RolePermission.Create(_roleId, "pos:checkout"));
        db.RolePermissions.Add(RolePermission.Create(_roleId, "reports:read"));

        var ownerUser = User.Create(_tenantId, $"owner@{_tenantId:N}.test", passwordHash, "Owner User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(ownerUser, _ownerUserId);
        db.Users.Add(ownerUser);
        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchBId, isDefault: false));

        var branchAUser = User.Create(_tenantId, $"ba@{_tenantId:N}.test", passwordHash, "Shop A Worker");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(branchAUser, _branchAOnlyUserId);
        db.Users.Add(branchAUser);
        db.UserBranches.Add(UserBranch.Create(_branchAOnlyUserId, _branchAId, isDefault: true));
        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_branchAOnlyUserId, _roleId, _branchAId));

        var customer = Customer.Create(_tenantId, "Meera Joshi", "9811122233", null);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, _customerId);
        customer.SetCreditLimit(5000m);
        db.Customers.Add(customer);

        var otherCustomer = Customer.Create(_tenantId, "Ravi Kapoor", "9844455566", null);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(otherCustomer, _otherCustomerId);
        db.Customers.Add(otherCustomer);

        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO public.user_role_assignments (user_id, role_id, branch_id) VALUES ({_ownerUserId}, {ownerRole.Id}, NULL);");
        await _fixture.ApplyPostMigrateAsync();

        _ownerToken = await LoginAsync($"owner@{_tenantId:N}.test");
        _branchAOnlyToken = await LoginAsync($"ba@{_tenantId:N}.test");
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT public.delete_tenant_data_for_restore(@t); DELETE FROM public.tenants WHERE id = @t;";
        cmd.Parameters.AddWithValue("t", _tenantId);
        await cmd.ExecuteNonQueryAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private MuhaasibDbContext CreateOwnerDb()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        return new MuhaasibDbContext(options, new NullAccessScope());
    }

    private async Task<string> LoginAsync(string email)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = "Password123!" })
        };
        req.Headers.Add("X-Device-Id", "integration-test-device");
        var resp = await _client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return doc.GetProperty("accessToken").GetString()!;
    }

    private HttpRequestMessage AuthorizedRequest(HttpMethod method, string url, string token, Guid? branchId = null, string? idemKey = null, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (branchId.HasValue) req.Headers.Add("X-Branch-Id", branchId.Value.ToString());
        if (idemKey != null) req.Headers.Add("Idempotency-Key", idemKey);
        if (body != null) req.Content = JsonContent.Create(body);
        return req;
    }

    private async Task<Guid> SeedInvoiceAsync(Guid customerId, Guid branchId, string invoiceNumber, decimal grandTotal, DateTimeOffset saleDate, decimal exchangeCredit = 0m, string invoiceType = InvoiceType.TaxInvoice, string status = SaleStatus.Active)
    {
        await using var db = CreateOwnerDb();
        var sale = invoiceType == InvoiceType.Estimate
            ? Sale.CreateEstimate(_tenantId, branchId, invoiceNumber, saleDate, customerId, "Meera Joshi", null, grandTotal, 0m, 0m, grandTotal, 0m, 0m, null, null, null, _ownerUserId, saleDate)
            : Sale.CreateTaxInvoice(_tenantId, branchId, invoiceNumber, saleDate, customerId, "Meera Joshi", null, grandTotal, 0m, 0m, grandTotal, 0m, 0m, null, null, null, _ownerUserId, saleDate);

        if (exchangeCredit > 0m)
        {
            sale.ApplyExchangeCredit(exchangeCredit);
        }

        if (status == SaleStatus.Voided)
        {
            sale.MarkVoided();
        }

        db.Sales.Add(sale);
        if (invoiceType == InvoiceType.TaxInvoice && status == SaleStatus.Active)
        {
            db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(
                _tenantId, customerId, sale.Id, CustomerLedgerEntryType.Invoice,
                grandTotal - exchangeCredit, branchId, DateOnly.FromDateTime(saleDate.UtcDateTime), invoiceNumber, saleDate));
        }

        await db.SaveChangesAsync();
        return sale.Id;
    }

    private async Task<List<string>> RunReconciliationAndGetDriftAsync()
    {
        await using var db = CreateOwnerDb();
        var audit = new RecordingAuditWriter();
        var job = new ReconciliationJob(null!, null!, NullLogger<ReconciliationJob>.Instance);
        await job.ReconcileSalePaymentsAsync(_tenantId, db, audit, CancellationToken.None);
        await job.ReconcileCustomerCreditAsync(_tenantId, db, audit, CancellationToken.None);
        return audit.Entries;
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public List<string> Entries { get; } = new();
        public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId, object? metadata = null, CancellationToken ct = default)
        {
            Entries.Add($"{action}:{entityType}:{entityId}:{JsonSerializer.Serialize(metadata)}");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task AccountPayment_And_ManualCrossShopAllocation_ReconcilesAllViews_AndPreservesOriginalPayment()
    {
        var now = DateTimeOffset.UtcNow;
        var saleA = await SeedInvoiceAsync(_customerId, _branchAId, "INV-A-001", 1000m, now.AddDays(-3));
        var saleB = await SeedInvoiceAsync(_customerId, _branchBId, "INV-B-001", 600m, now.AddDays(-2));

        // 1. Account-level payment of 1200 received at Shop A (unallocated).
        var idemKey = Guid.NewGuid().ToString();
        var payReq = AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            idemKey,
            new { Amount = 1200m, PaymentMode = "UPI", BranchId = _branchAId, Reference = "UTR-1200", Notes = "On account" });
        var payResp = await _client.SendAsync(payReq);
        var payBody = await payResp.Content.ReadAsStringAsync();
        payResp.StatusCode.Should().Be(HttpStatusCode.Created, payBody);
        var payResult = await payResp.Content.ReadFromJsonAsync<RecordCustomerAccountPaymentResult>();
        payResult.Should().NotBeNull();
        payResult!.AllocatedAmount.Should().Be(0m);
        payResult.UnallocatedAmount.Should().Be(1200m);
        payResult.ConsolidatedBalance.Should().Be(400m);

        // Idempotent replay returns exact same payment with header and no duplicate.
        var replayResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            idemKey,
            new { Amount = 1200m, PaymentMode = "UPI", BranchId = _branchAId, Reference = "UTR-1200", Notes = "On account" }));
        replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
        replayResp.Headers.TryGetValues("Idempotent-Replayed", out var replayedValues).Should().BeTrue();
        replayedValues!.Should().Contain("true");
        var replayResult = await replayResp.Content.ReadFromJsonAsync<RecordCustomerAccountPaymentResult>();
        replayResult!.PaymentId.Should().Be(payResult.PaymentId);

        // AC 1: Consolidated outstanding immediately dropped to 400; Shop B untouched (600); Shop A net = -200.
        var creditBal = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/credit-balance", _ownerToken)))
            .Content.ReadFromJsonAsync<CreditBalanceDto>();
        creditBal!.ConsolidatedBalance.Should().Be(400m);

        var summaryBefore = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/balance-summary", _ownerToken)))
            .Content.ReadFromJsonAsync<CustomerBalanceSummaryDto>();
        summaryBefore!.IsReconciled.Should().BeTrue();
        summaryBefore.NetBalance.Should().Be(400m);
        summaryBefore.UnpaidBillsBalance.Should().Be(1600m);
        summaryBefore.UnallocatedPayments.Should().Be(1200m);
        var shopABefore = summaryBefore.BranchBalances.Single(b => b.BranchId == _branchAId);
        var shopBBefore = summaryBefore.BranchBalances.Single(b => b.BranchId == _branchBId);
        shopABefore.NetBalance.Should().Be(-200m);
        shopABefore.UnpaidBillsBalance.Should().Be(1000m);
        shopABefore.UnallocatedPayments.Should().Be(1200m);
        shopBBefore.NetBalance.Should().Be(600m);
        shopBBefore.UnpaidBillsBalance.Should().Be(600m);
        shopBBefore.UnallocatedPayments.Should().Be(0m);

        // Daily sales report counts account payment ONCE before allocation (using business IST date).
        DateOnly today;
        using (var clockScope = _factory.Services.CreateScope())
        {
            today = clockScope.ServiceProvider.GetRequiredService<IBusinessClock>().BusinessDate;
        }
        var reportBefore = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/reports/daily-sales?date={today:yyyy-MM-dd}", _ownerToken)))
            .Content.ReadFromJsonAsync<DailySalesReportDto>();
        reportBefore!.Payments.Upi.Should().Be(1200m);
        reportBefore.Payments.Total.Should().Be(1200m);

        // 2. Manual cross-shop allocation: 1000 -> Shop A bill, 200 -> Shop B bill.
        var allocResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{payResult.PaymentId}/allocate",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new
            {
                Allocations = new[]
                {
                    new { SaleId = saleA, Amount = 1000m },
                    new { SaleId = saleB, Amount = 200m }
                },
                Notes = "Manual split across shops"
            }));
        allocResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var allocResult = await allocResp.Content.ReadFromJsonAsync<AllocateCustomerPaymentResult>();
        allocResult!.AllocatedAmount.Should().Be(1200m);
        allocResult.RemainingUnallocated.Should().Be(0m);
        allocResult.ConsolidatedBalance.Should().Be(400m);
        allocResult.Allocations.Should().HaveCount(2);
        allocResult.Allocations.Single(a => a.SaleId == saleA).IsCrossShop.Should().BeFalse();
        allocResult.Allocations.Single(a => a.SaleId == saleB).IsCrossShop.Should().BeTrue();

        // Verify original payment row preserved untouched & storeos_app cannot UPDATE/DELETE.
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await using var setTenant = new NpgsqlCommand($"SET LOCAL app.tenant_id = '{_tenantId}';", appConn, tx);
            await setTenant.ExecuteNonQueryAsync();

            var updateAct = async () =>
            {
                await using var upd = new NpgsqlCommand(
                    "UPDATE public.customer_account_payments SET amount = 1 WHERE id = @id;", appConn, tx);
                upd.Parameters.AddWithValue("id", payResult.PaymentId);
                await upd.ExecuteNonQueryAsync();
            };
            await updateAct.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "42501");
        }

        // AC 5: Per-shop & consolidated views reconcile exactly after cross-shop transfer entries.
        var summaryAfter = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/balance-summary", _ownerToken)))
            .Content.ReadFromJsonAsync<CustomerBalanceSummaryDto>();
        summaryAfter!.IsReconciled.Should().BeTrue();
        summaryAfter.NetBalance.Should().Be(400m);
        summaryAfter.UnpaidBillsBalance.Should().Be(400m);
        summaryAfter.UnallocatedPayments.Should().Be(0m);
        summaryAfter.BranchBalances.Single(b => b.BranchId == _branchAId).NetBalance.Should().Be(0m);
        summaryAfter.BranchBalances.Single(b => b.BranchId == _branchBId).NetBalance.Should().Be(400m);

        var paymentsView = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/payments", _ownerToken)))
            .Content.ReadFromJsonAsync<CustomerPaymentsOverviewDto>();
        paymentsView!.TotalAccountPayments.Should().Be(1200m);
        paymentsView.TotalAllocated.Should().Be(1200m);
        paymentsView.TotalUnallocated.Should().Be(0m);
        paymentsView.Payments.Items.Single().Amount.Should().Be(1200m);
        paymentsView.Payments.Items.Single().Allocations.Should().HaveCount(2);

        // Allocation must NOT double-count in daily sales report.
        var reportAfter = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/reports/daily-sales?date={today:yyyy-MM-dd}", _ownerToken)))
            .Content.ReadFromJsonAsync<DailySalesReportDto>();
        reportAfter!.Payments.Upi.Should().Be(1200m);
        reportAfter.Payments.Total.Should().Be(1200m);

        // Filtered sales endpoint returns only unpaid Shop B bill with exact balance.
        var unpaidSalesB = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/sales?branchId={_branchBId}&unpaidOnly=true", _ownerToken)))
            .Content.ReadFromJsonAsync<PagedResult<SaleSummaryDto>>();
        unpaidSalesB!.Items.Should().ContainSingle(s => s.Id == saleB && s.Balance == 400m);

        // Cross-shop ledger contains paired PaymentAllocation entries.
        var ledgerA = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/ledger?branchId={_branchAId}", _ownerToken)))
            .Content.ReadFromJsonAsync<PagedResult<CustomerLedgerEntryDto>>();
        ledgerA!.Items.Should().Contain(e => e.EntryType == CustomerLedgerEntryType.PaymentAllocation && e.Debit == 200m);

        var ledgerB = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/ledger?branchId={_branchBId}", _ownerToken)))
            .Content.ReadFromJsonAsync<PagedResult<CustomerLedgerEntryDto>>();
        ledgerB!.Items.Should().Contain(e => e.EntryType == CustomerLedgerEntryType.PaymentAllocation && e.Credit == 200m && e.SaleId == saleB);

        // Reconciliation job reports ZERO drift.
        var drifts = await RunReconciliationAndGetDriftAsync();
        drifts.Should().BeEmpty();
    }

    [Fact]
    public async Task OneTapFifo_MixedShopBills_SkipsEstimatesAndVoided_AndSupportsBranchFilter()
    {
        var now = DateTimeOffset.UtcNow;
        var oldestB = await SeedInvoiceAsync(_customerId, _branchBId, "INV-B-OLD", 400m, now.AddDays(-10));
        await SeedInvoiceAsync(_customerId, _branchAId, "EST-A-SKIP", 999m, now.AddDays(-9), invoiceType: InvoiceType.Estimate);
        await SeedInvoiceAsync(_customerId, _branchAId, "VOID-A-SKIP", 888m, now.AddDays(-8), status: SaleStatus.Voided);
        var middleA = await SeedInvoiceAsync(_customerId, _branchAId, "INV-A-MID", 500m, now.AddDays(-5));
        var newestB = await SeedInvoiceAsync(_customerId, _branchBId, "INV-B-NEW", 600m, now.AddDays(-1));

        // Record unallocated cash payment at Shop A.
        var pay1Resp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Amount = 650m, PaymentMode = "Cash", BranchId = _branchAId }));
        pay1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var pay1 = (await pay1Resp.Content.ReadFromJsonAsync<RecordCustomerAccountPaymentResult>())!;

        // One-tap FIFO on payment 1 across all shops -> 400 to oldestB, 250 to middleA.
        var fifoResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay1.PaymentId}/allocate-fifo",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Notes = "One-tap FIFO" }));
        fifoResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fifoResult = (await fifoResp.Content.ReadFromJsonAsync<AllocateCustomerPaymentResult>())!;
        fifoResult.AllocatedAmount.Should().Be(650m);
        fifoResult.RemainingUnallocated.Should().Be(0m);
        fifoResult.Allocations.Should().HaveCount(2);
        fifoResult.Allocations[0].SaleId.Should().Be(oldestB);
        fifoResult.Allocations[0].Amount.Should().Be(400m);
        fifoResult.Allocations[0].AllocationType.Should().Be(CustomerPaymentAllocationType.Fifo);
        fifoResult.Allocations[1].SaleId.Should().Be(middleA);
        fifoResult.Allocations[1].Amount.Should().Be(250m);

        // Record second unallocated payment and allocate ALL unallocated FIFO filtered to Shop B only.
        var pay2Resp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchBId,
            Guid.NewGuid().ToString(),
            new { Amount = 500m, PaymentMode = "DebitCard", BranchId = _branchBId }));
        pay2Resp.StatusCode.Should().Be(HttpStatusCode.Created);

        var allFifoResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/allocate-fifo",
            _ownerToken,
            _branchBId,
            Guid.NewGuid().ToString(),
            new { TargetBranchId = _branchBId, Notes = "Shop B FIFO" }));
        allFifoResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var allFifo = (await allFifoResp.Content.ReadFromJsonAsync<AllocateAllCustomerPaymentsFifoResult>())!;
        allFifo.TotalAllocatedAmount.Should().Be(500m);
        allFifo.RemainingTotalUnallocated.Should().Be(0m);
        allFifo.Allocations.Should().ContainSingle(a => a.SaleId == newestB && a.Amount == 500m);

        var summary = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/balance-summary", _ownerToken)))
            .Content.ReadFromJsonAsync<CustomerBalanceSummaryDto>();
        summary!.IsReconciled.Should().BeTrue();
        summary.NetBalance.Should().Be(350m); // 250 left on middleA + 100 left on newestB
        summary.BranchBalances.Single(b => b.BranchId == _branchAId).NetBalance.Should().Be(250m);
        summary.BranchBalances.Single(b => b.BranchId == _branchBId).NetBalance.Should().Be(100m);

        var drifts = await RunReconciliationAndGetDriftAsync();
        drifts.Should().BeEmpty();
    }

    [Fact]
    public async Task Validation_And_BranchScopeGuards_RejectInvalidRequests()
    {
        var now = DateTimeOffset.UtcNow;
        var saleA = await SeedInvoiceAsync(_customerId, _branchAId, "INV-VAL-A", 500m, now.AddDays(-2), exchangeCredit: 100m);
        var saleB = await SeedInvoiceAsync(_customerId, _branchBId, "INV-VAL-B", 500m, now.AddDays(-1));
        var otherSale = await SeedInvoiceAsync(_otherCustomerId, _branchAId, "INV-OTHER", 500m, now);
        var estimate = await SeedInvoiceAsync(_customerId, _branchAId, "EST-VAL", 500m, now, invoiceType: InvoiceType.Estimate);

        // Credit mode rejected.
        var creditResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Amount = 100m, PaymentMode = "Credit", BranchId = _branchAId }));
        creditResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Both manual allocations and autoAllocateFifo rejected.
        var conflictResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new
            {
                Amount = 100m,
                PaymentMode = "Cash",
                BranchId = _branchAId,
                AutoAllocateFifo = true,
                Allocations = new[] { new { SaleId = saleA, Amount = 100m } }
            }));
        conflictResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Create valid payment of 300 at Shop A.
        var payResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Amount = 300m, PaymentMode = "Cash", BranchId = _branchAId }));
        payResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var pay = (await payResp.Content.ReadFromJsonAsync<RecordCustomerAccountPaymentResult>())!;

        // Exceeds unallocated rejected.
        var overAllocResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay.PaymentId}/allocate",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Allocations = new[] { new { SaleId = saleA, Amount = 350m } } }));
        overAllocResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Duplicate saleId rejected.
        var dupSaleResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay.PaymentId}/allocate",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Allocations = new[] { new { SaleId = saleA, Amount = 50m }, new { SaleId = saleA, Amount = 50m } } }));
        dupSaleResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Wrong customer sale rejected.
        var wrongCustResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay.PaymentId}/allocate",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Allocations = new[] { new { SaleId = otherSale, Amount = 50m } } }));
        wrongCustResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Estimate rejected.
        var estResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay.PaymentId}/allocate",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Allocations = new[] { new { SaleId = estimate, Amount = 50m } } }));
        estResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Per requirements §4.3 (issue #36), any authenticated worker with pos:checkout has access across all shops
        // and can allocate an account payment to Shop B's bill (with paired cross-shop ledger entries preserving reconciliation).
        var crossShopWorkerResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay.PaymentId}/allocate",
            _branchAOnlyToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Allocations = new[] { new { SaleId = saleB, Amount = 50m } } }));
        crossShopWorkerResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Check ExchangeCreditApplied reduces unpaid balance reported by GetCustomerSales.
        var salesA = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/sales?branchId={_branchAId}", _ownerToken)))
            .Content.ReadFromJsonAsync<PagedResult<SaleSummaryDto>>();
        salesA!.Items.Single(s => s.Id == saleA).Balance.Should().Be(400m); // 500 - 100 exchange credit
    }

    [Fact]
    public async Task BackupExportAndImport_RoundTripsAccountPaymentsAndAllocations_AndRejectsTamperedRowsPreDelete()
    {
        var now = DateTimeOffset.UtcNow;
        var saleA = await SeedInvoiceAsync(_customerId, _branchAId, "INV-BKP-A", 800m, now.AddDays(-2));
        var payResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new
            {
                Amount = 500m,
                PaymentMode = "CreditCard",
                BranchId = _branchAId,
                Reference = "RRN-7788",
                Allocations = new[] { new { SaleId = saleA, Amount = 300m } }
            }));
        payResp.StatusCode.Should().Be(HttpStatusCode.Created);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        var accessScope = scope.ServiceProvider.GetRequiredService<IAccessScope>();
        accessScope.UseSystemContext(_tenantId);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.tenant_id', {_tenantId.ToString()}, true), set_config('app.all_branches', 'true', true);");

        var exporter = new ExportTenantDataHandler(db, accessScope, new NoOpObjectStorage(), scope.ServiceProvider.GetRequiredService<IBusinessClock>());
        var backup = await exporter.Handle(new ExportTenantDataCommand(), CancellationToken.None);
        backup.CustomerAccountPayments.Should().HaveCount(1);
        backup.CustomerPaymentAllocations.Should().HaveCount(1);

        // Tampered allocation exceeding payment amount must fail pre-delete without touching existing rows.
        var tamperedJson = JsonSerializer.SerializeToElement(new
        {
            id = Guid.NewGuid(),
            tenantId = _tenantId,
            customerId = _customerId,
            customerAccountPaymentId = ((BackupCustomerAccountPaymentDto)backup.CustomerAccountPayments![0]).Id,
            saleId = saleA,
            sourceBranchId = _branchAId,
            targetBranchId = _branchAId,
            allocationBatchId = Guid.NewGuid(),
            amount = 999m,
            allocationType = "Manual",
            allocationDate = DateOnly.FromDateTime(DateTime.UtcNow),
            allocatedBy = _ownerUserId,
            notes = (string?)null,
            createdAt = now
        });
        var tamperedBackup = backup with
        {
            CustomerPaymentAllocations = backup.CustomerPaymentAllocations!.Concat(new object[] { tamperedJson }).ToArray()
        };

        var importer = new ImportTenantDataHandler(db, accessScope, scope.ServiceProvider.GetRequiredService<IBusinessClock>());
        var tamperedResult = await importer.Handle(new ImportTenantDataCommand(tamperedBackup), CancellationToken.None);
        tamperedResult.Success.Should().BeFalse();
        tamperedResult.ErrorMessage.Should().Contain("invalid_backup_data");

        // Clean backup round-trips successfully.
        var restored = await importer.Handle(new ImportTenantDataCommand(backup), CancellationToken.None);
        restored.Success.Should().BeTrue();
        restored.RecordCounts["customer_account_payments"].Should().Be(1);
        restored.RecordCounts["customer_payment_allocations"].Should().Be(1);
        await tx.CommitAsync();
    }

    [Fact]
    public async Task Round1Fixes_VoidCrossShopAllocation_ReleasesReusableBalance_AndUpdatesDailySalesOutstanding()
    {
        DateTimeOffset now;
        DateOnly today;
        using (var clockScope = _factory.Services.CreateScope())
        {
            var clock = clockScope.ServiceProvider.GetRequiredService<IBusinessClock>();
            now = clock.UtcNow;
            today = clock.BusinessDate;
        }

        // Seed today's Shop B invoice (1000) and a newer Shop A invoice (700).
        var saleBToday = await SeedInvoiceAsync(_customerId, _branchBId, "INV-VOID-B", 1000m, now);
        var saleAToday = await SeedInvoiceAsync(_customerId, _branchAId, "INV-NEW-A", 700m, now.AddMinutes(5));

        // 1. Account payment of 1000 at Shop A, allocated fully to Shop B's today invoice.
        var payResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new
            {
                Amount = 1000m,
                PaymentMode = "UPI",
                BranchId = _branchAId,
                Allocations = new[] { new { SaleId = saleBToday, Amount = 1000m } }
            }));
        payResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var pay = (await payResp.Content.ReadFromJsonAsync<RecordCustomerAccountPaymentResult>())!;
        pay.AllocatedAmount.Should().Be(1000m);
        pay.UnallocatedAmount.Should().Be(0m);

        // Daily sales report: CollectedAmount == 1000 (receipt counted once), OutstandingAmount == 700 (saleBToday is paid, saleAToday unpaid).
        var reportBeforeVoid = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/reports/daily-sales?date={today:yyyy-MM-dd}", _ownerToken)))
            .Content.ReadFromJsonAsync<DailySalesReportDto>();
        reportBeforeVoid!.CollectedAmount.Should().Be(1000m);
        reportBeforeVoid.OutstandingAmount.Should().Be(700m);

        // MaxAmount overflow and multi-line decimal.MaxValue overflow rejected cleanly (400 / 422, never 500).
        var hugeResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Amount = CustomerAccountPayment.MaxAmount + 0.01m, PaymentMode = "Cash", BranchId = _branchAId }));
        hugeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Void Shop B invoice -> releases 1000 back to Shop A's payment via append-only reversal!
        var voidResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/sales/{saleBToday}/void",
            _ownerToken,
            _branchBId,
            Guid.NewGuid().ToString(),
            new { Reason = "Duplicate invoice entered" }));
        voidResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var paymentsAfterVoid = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/payments", _ownerToken)))
            .Content.ReadFromJsonAsync<CustomerPaymentsOverviewDto>();
        paymentsAfterVoid!.TotalAllocated.Should().Be(0m);
        paymentsAfterVoid.TotalUnallocated.Should().Be(1000m);
        paymentsAfterVoid.Payments.Items.Single().Allocations.Single().IsReversed.Should().BeTrue();

        var summaryAfterVoid = await (await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Get, $"/api/customers/{_customerId}/balance-summary", _ownerToken)))
            .Content.ReadFromJsonAsync<CustomerBalanceSummaryDto>();
        summaryAfterVoid!.IsReconciled.Should().BeTrue();
        summaryAfterVoid.NetBalance.Should().Be(-300m); // saleAToday(700) - payment(1000)
        summaryAfterVoid.BranchBalances.Single(b => b.BranchId == _branchAId).NetBalance.Should().Be(-300m);
        summaryAfterVoid.BranchBalances.Single(b => b.BranchId == _branchBId).NetBalance.Should().Be(0m);

        // 3. Two distinct MaxAmount lines must NOT throw OverflowException!
        var overflowResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay.PaymentId}/allocate",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new
            {
                Allocations = new[]
                {
                    new { SaleId = saleAToday, Amount = CustomerAccountPayment.MaxAmount },
                    new { SaleId = saleBToday, Amount = CustomerAccountPayment.MaxAmount }
                }
            }));
        overflowResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await overflowResp.Content.ReadAsStringAsync()).Should().Contain("allocation_exceeds_unallocated_balance");

        // 4. Reallocate released balance to saleAToday via FIFO (700 allocated, 300 stays unallocated).
        var reallocResp = await _client.SendAsync(AuthorizedRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments/{pay.PaymentId}/allocate-fifo",
            _ownerToken,
            _branchAId,
            Guid.NewGuid().ToString(),
            new { Notes = "Reuse released payment" }));
        reallocResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var realloc = (await reallocResp.Content.ReadFromJsonAsync<AllocateCustomerPaymentResult>())!;
        realloc.AllocatedAmount.Should().Be(700m);
        realloc.RemainingUnallocated.Should().Be(300m);

        var drifts = await RunReconciliationAndGetDriftAsync();
        drifts.Should().BeEmpty();

        // 5. Export + verify reversal round-trip AND reject fractional-paise backup rows pre-delete.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        var accessScope = scope.ServiceProvider.GetRequiredService<IAccessScope>();
        accessScope.UseSystemContext(_tenantId);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.tenant_id', {_tenantId.ToString()}, true), set_config('app.all_branches', 'true', true);");

        var exporter = new ExportTenantDataHandler(db, accessScope, new NoOpObjectStorage(), scope.ServiceProvider.GetRequiredService<IBusinessClock>());
        var backup = await exporter.Handle(new ExportTenantDataCommand(), CancellationToken.None);
        backup.CustomerPaymentAllocationReversals.Should().HaveCount(1);

        var badScaleAlloc = JsonSerializer.SerializeToElement(new
        {
            id = Guid.NewGuid(),
            tenantId = _tenantId,
            customerId = _customerId,
            customerAccountPaymentId = pay.PaymentId,
            saleId = saleAToday,
            sourceBranchId = _branchAId,
            targetBranchId = _branchAId,
            allocationBatchId = Guid.NewGuid(),
            amount = 0.016m,
            allocationType = "Manual",
            allocationDate = today,
            allocatedBy = _ownerUserId,
            notes = (string?)null,
            createdAt = now
        });
        var badScaleBackup = backup with
        {
            CustomerPaymentAllocations = backup.CustomerPaymentAllocations!.Concat(new object[] { badScaleAlloc }).ToArray()
        };
        var importer = new ImportTenantDataHandler(db, accessScope, scope.ServiceProvider.GetRequiredService<IBusinessClock>());
        var badScaleRes = await importer.Handle(new ImportTenantDataCommand(badScaleBackup), CancellationToken.None);
        badScaleRes.Success.Should().BeFalse();
        badScaleRes.ErrorMessage.Should().Contain("at most 2 decimal places");

        var roundTripRes = await importer.Handle(new ImportTenantDataCommand(backup), CancellationToken.None);
        roundTripRes.Success.Should().BeTrue();
        roundTripRes.RecordCounts["customer_payment_allocation_reversals"].Should().Be(1);
        await tx.CommitAsync();
    }

    private sealed class NoOpObjectStorage : IObjectStorageService
    {
        public Task<string> UploadAsync(string bucket, string key, byte[] content, string contentType, CancellationToken ct)
            => Task.FromResult(key);
        public Task<StoredObject?> GetAsync(string bucket, string key, CancellationToken ct)
            => Task.FromResult<StoredObject?>(null);
        public Task DeleteAsync(string bucket, string key, CancellationToken ct)
            => Task.CompletedTask;
        public Task EnsureBucketsAsync(CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
