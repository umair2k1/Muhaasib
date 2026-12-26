using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;
using Muhaasib.Application.Customers.AccountPayments.RecordCustomerAccountPayment;
using Muhaasib.Application.Customers.GetCustomerLedger;
using Muhaasib.Application.Customers.PaymentReminders.GetOverdueBills;
using Muhaasib.Application.Customers.PaymentReminders.GetPaymentReminderDraft;
using Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;
using Muhaasib.Application.Customers.Udhaari;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.CustomerOutstanding;
using Muhaasib.Application.Reporting.GstSummary;
using Muhaasib.Application.Reporting.ProfitAndLoss;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Wasooli;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Jobs;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Provisioning;
using Npgsql;

namespace Muhaasib.IntegrationTests.Customers;

[Collection("postgres")]
public class CustomerUdhaariIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private Guid _branchAId;
    private Guid _branchBId;
    private Guid _ownerId;
    private Guid _workerId;
    private Guid _shopACashAccountId;
    private Guid _productId;

    private string _ownerPassword = default!;
    private string _ownerToken = default!;
    private string _workerToken = default!;

    private const string OwnerEmail = "owner@udhaari123.example";
    private const string WorkerEmail = "worker@udhaari123.example";
    private const string WorkerPassword = "StrongPassword123!";
    private const string OwnerDeviceId = "web-owner-udhaari123";
    private const string WorkerDeviceId = "android-worker-udhaari123";

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public CustomerUdhaariIntegrationTests(PostgresTestFixture fixture)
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
            Name: "Udhaari Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "udh-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Owner Udhaari",
            BranchCode: "UA",
            BranchName: "Shop Alpha"));
        res.Success.Should().BeTrue();

        _tenantId = res.TenantId;
        _branchAId = res.BranchId;
        _ownerId = res.OwnerUserId;
        _ownerPassword = res.OwnerPassword;

        await _fixture.ApplyPostMigrateAsync();

        await using var db = CreateOwnerDb();
        var branchB = Branch.Create(_tenantId, "UB", "Shop Beta");
        db.Branches.Add(branchB);
        _branchBId = branchB.Id;

        var workerRole = Role.Create(_tenantId, "UdhaariWorker", isOwner: false);
        db.Roles.Add(workerRole);
        db.RolePermissions.AddRange(
            RolePermission.Create(workerRole.Id, PermissionCatalog.PosCheckout),
            RolePermission.Create(workerRole.Id, PermissionCatalog.CustomersUdhaariManage),
            RolePermission.Create(workerRole.Id, PermissionCatalog.WasooliCollect));

        var product = Product.Create(_tenantId, "Steel Cooker 5L", "Cookware", 1500m, 900m, 18m, "7323");
        db.Products.Add(product);
        _productId = product.Id;
        var inv = BranchInventory.Create(_tenantId, _branchAId, _productId);
        inv.IncreaseStock(50, 900m);
        db.BranchInventories.Add(inv);

        await db.SaveChangesAsync();

        _ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        _workerId = await CreateUserAsync(_ownerToken, WorkerEmail, "Udhaari Worker", workerRole.Id);
        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantId, WorkerDeviceId, "Worker Phone", DevicePlatform.Android, _workerId, TimeProvider.System.GetUtcNow()));
        await db.SaveChangesAsync();

        _workerToken = await LoginAsync(WorkerEmail, WorkerPassword, WorkerDeviceId);

        // Ensure default cash accounts for Shop Alpha & Shop Beta
        var ensureReq = Authed(HttpMethod.Post, "/api/cash/accounts/ensure-defaults", _ownerToken, OwnerDeviceId, _branchAId);
        var ensureResp = await _client.SendAsync(ensureReq);
        ensureResp.EnsureSuccessStatusCode();
        var accounts = await ensureResp.Content.ReadFromJsonAsync<List<FinancialAccountDto>>(WebJson);
        _shopACashAccountId = accounts!.First(a => a.AccountType == FinancialAccountType.ShopCash && a.BranchId == _branchAId).Id;
    }

    public async Task DisposeAsync()
    {
        if (_tenantId != Guid.Empty)
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"
                DELETE FROM public.audit_log WHERE tenant_id = @tid;
                DELETE FROM public.idempotency_keys WHERE tenant_id = @tid;
                DELETE FROM public.invoice_sequences WHERE tenant_id = @tid;
                SELECT public.delete_tenant_data_for_restore(@tid);
                DELETE FROM public.tenants WHERE id = @tid;", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private MuhaasibDbContext CreateOwnerDb()
    {
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        return new MuhaasibDbContext(opts, new NullAccessScope());
    }

    private async Task<string> LoginAsync(string email, string password, string deviceId)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email, password })
        };
        req.Headers.Add("X-Device-Id", deviceId);
        var resp = await _client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private async Task<Guid> CreateUserAsync(string token, string email, string displayName, Guid roleId)
    {
        var req = Authed(HttpMethod.Post, "/api/users", token, OwnerDeviceId, _branchAId);
        req.Content = JsonContent.Create(new
        {
            email,
            displayName,
            password = WorkerPassword,
            initialRoleId = roleId,
            initialBranchId = _branchAId
        });
        var resp = await _client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var userId = doc.RootElement.GetProperty("id").GetGuid();

        var branchReq = Authed(HttpMethod.Post, $"/api/users/{userId}/branches", token, OwnerDeviceId, _branchAId);
        branchReq.Content = JsonContent.Create(new { branchId = _branchBId, isDefault = false });
        (await _client.SendAsync(branchReq)).EnsureSuccessStatusCode();
        return userId;
    }

    private static HttpRequestMessage Authed(HttpMethod method, string url, string token, string deviceId, Guid branchId, string? idempotencyKey = null, bool offline = false)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Device-Id", deviceId);
        req.Headers.Add("X-Branch-Id", branchId.ToString());
        if (idempotencyKey is not null)
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        if (offline)
            req.Headers.Add("X-Offline-Sync", "true");
        return req;
    }

    private static DateOnly TodayIst()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(TimeProvider.System.GetUtcNow(), tz).DateTime);
    }

    [Fact]
    public async Task AtomicNewCustomer_DuplicatePhone_OfflineRejected_AndIdempotentReplay()
    {
        var today = TodayIst();

        // 1. Atomic NewCustomer + UnitemizedCredit succeeds
        var idemKey = Guid.NewGuid().ToString();
        var body = new
        {
            newCustomer = new
            {
                name = "Asha Devi",
                phone = "+91 98200-11223",
                address = "Main Bazaar",
                labels = new[] { "Regular", "VIP" }
            },
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 1500.00m,
            entryDate = today.ToString("yyyy-MM-dd"),
            dueDate = today.AddDays(15).ToString("yyyy-MM-dd"),
            notes = "Legacy credit balance",
            reference = "NB-101"
        };

        var createReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, idemKey);
        createReq.Content = JsonContent.Create(body);
        var createResp = await _client.SendAsync(createReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson);
        created!.Status.Should().Be("POSTED");
        created.Udhaari.Should().NotBeNull();
        var customerId = created.Udhaari!.CustomerId;

        // 2. Idempotent replay returns exact same record without double-posting
        var replayReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, idemKey);
        replayReq.Content = JsonContent.Create(body);
        var replayResp = await _client.SendAsync(replayReq);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
        replayResp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
        var replayed = await replayResp.Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson);
        replayed!.Udhaari!.Id.Should().Be(created.Udhaari.Id);

        // 3. Duplicate normalized phone returns 409 with structured matches array & creates zero orphan rows
        var dupReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        dupReq.Content = JsonContent.Create(new
        {
            newCustomer = new { name = "Asha Duplicate", phone = "09820011223" },
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 200m,
            notes = "Should block duplicate"
        });
        var dupResp = await _client.SendAsync(dupReq);
        dupResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var dupJson = JsonDocument.Parse(await dupResp.Content.ReadAsStringAsync());
        dupJson.RootElement.GetProperty("code").GetString().Should().Be("duplicate_customer_phone");
        dupJson.RootElement.GetProperty("matches").EnumerateArray().Should().ContainSingle(m =>
            m.GetProperty("customerId").GetGuid() == customerId &&
            m.GetProperty("outstandingBalance").GetDecimal() == 1500.00m);

        // 4. Offline sync header rejected cleanly
        var offReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString(), offline: true);
        offReq.Content = JsonContent.Create(new
        {
            customerId,
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 100m,
            notes = "Offline attempt"
        });
        var offResp = await _client.SendAsync(offReq);
        offResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 5. Append-only DB grants forbid UPDATE/DELETE on customer_udhaari for storeos_app
        await using var appConn = new NpgsqlConnection(_fixture.AppConnectionString);
        await appConn.OpenAsync();
        await using var cmd = appConn.CreateCommand();
        cmd.CommandText = "UPDATE public.customer_udhaari SET amount = 1 WHERE id = @id";
        cmd.Parameters.AddWithValue("id", created.Udhaari.Id);
        var updateAct = async () => await cmd.ExecuteNonQueryAsync();
        await updateAct.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "42501");

        // Verify balance summary is reconciled and reports exact unpaid udhaari
        var sumResp = await _client.SendAsync(Authed(HttpMethod.Get, $"/api/customers/{customerId}/balance-summary", _ownerToken, OwnerDeviceId, _branchAId));
        sumResp.EnsureSuccessStatusCode();
        var summary = await sumResp.Content.ReadFromJsonAsync<CustomerBalanceSummaryDto>(WebJson);
        summary!.OutstandingBalance.Should().Be(1500m);
        summary.UnpaidUdhaariBalance.Should().Be(1500m);
        summary.UnpaidBillsBalance.Should().Be(0m);
        summary.IsReconciled.Should().BeTrue();
    }

    [Fact]
    public async Task CashGiven_DailyClose_Reversal_AndAllocatedPaymentGuard()
    {
        var today = TodayIst();

        // Create customer
        var custReq = Authed(HttpMethod.Post, "/api/customers", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        custReq.Content = JsonContent.Create(new { name = "Ramesh Cash", phone = "9830011224" });
        var custResp = await _client.SendAsync(custReq);
        custResp.EnsureSuccessStatusCode();
        var customerId = (await custResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Open daily cash session with 10,000
        var openReq = Authed(HttpMethod.Post, "/api/cash/sessions/open", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        openReq.Content = JsonContent.Create(new { branchId = _branchAId, businessDate = today.ToString("yyyy-MM-dd"), openingCash = 10000m });
        var openResp = await _client.SendAsync(openReq);
        openResp.EnsureSuccessStatusCode();
        var openSession = await openResp.Content.ReadFromJsonAsync<DailyCashSessionDto>(WebJson);

        // Create CashGiven udhaari of 2,500 from Shop Alpha Cash
        var createReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        createReq.Content = JsonContent.Create(new
        {
            customerId,
            branchId = _branchAId,
            udhaariType = "CashGiven",
            amount = 2500m,
            entryDate = today.ToString("yyyy-MM-dd"),
            notes = "Urgent cash hand loan",
            paymentMode = "Cash",
            paymentAccountId = _shopACashAccountId
        });
        var createResp = await _client.SendAsync(createReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var udhaari = (await createResp.Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson))!.Udhaari!;

        // Expected closing cash is reduced by 2,500 -> 7,500
        var reportReq = Authed(HttpMethod.Get, $"/api/reports/day-end-closing?branchId={_branchAId}&date={today:yyyy-MM-dd}", _ownerToken, OwnerDeviceId, _branchAId);
        var reportResp = await _client.SendAsync(reportReq);
        reportResp.EnsureSuccessStatusCode();
        var dayEnd = await reportResp.Content.ReadFromJsonAsync<DayEndClosingReportDto>(WebJson);
        dayEnd!.CashCalculation.CashUdhaariGivenOut.Should().Be(2500m);
        dayEnd.ExpectedClosingCash.Should().Be(7500m);

        // Allocate 500 against this udhaari -> reversal MUST be refused
        var payReq = Authed(HttpMethod.Post, $"/api/customers/{customerId}/payments", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        payReq.Content = JsonContent.Create(new
        {
            amount = 500m,
            paymentMode = "Cash",
            branchId = _branchAId,
            allocations = new[] { new { customerUdhaariId = udhaari.Id, amount = 500m } }
        });
        var payResp = await _client.SendAsync(payReq);
        payResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var blockedRevReq = Authed(HttpMethod.Post, $"/api/customers/udhaari/{udhaari.Id}/reverse", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        blockedRevReq.Content = JsonContent.Create(new { reason = "Attempt while allocated" });
        var blockedRevResp = await _client.SendAsync(blockedRevReq);
        blockedRevResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await blockedRevResp.Content.ReadAsStringAsync()).Should().Contain("udhaari_has_allocated_payments");

        // Second unallocated CashGiven udhaari of 1,000 can be reversed cleanly, restoring cash in daily close
        var create2Req = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        create2Req.Content = JsonContent.Create(new
        {
            customerId,
            branchId = _branchAId,
            udhaariType = "CashGiven",
            amount = 1000m,
            entryDate = today.ToString("yyyy-MM-dd"),
            notes = "Entered wrong customer",
            paymentMode = "Cash",
            paymentAccountId = _shopACashAccountId
        });
        var udhaari2 = (await (await _client.SendAsync(create2Req)).Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson))!.Udhaari!;

        var revReq = Authed(HttpMethod.Post, $"/api/customers/udhaari/{udhaari2.Id}/reverse", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        revReq.Content = JsonContent.Create(new { reason = "Wrong customer entry" });
        var revResp = await _client.SendAsync(revReq);
        revResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Double reversal fails with 409
        var dupRevReq = Authed(HttpMethod.Post, $"/api/customers/udhaari/{udhaari2.Id}/reverse", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        dupRevReq.Content = JsonContent.Create(new { reason = "Second reversal" });
        (await _client.SendAsync(dupRevReq)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Day-end cash now includes +500 payment, -3500 cash udhaari out, +1000 reversal in => 8000
        var report2 = await (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/reports/day-end-closing?branchId={_branchAId}&date={today:yyyy-MM-dd}", _ownerToken, OwnerDeviceId, _branchAId)))
            .Content.ReadFromJsonAsync<DayEndClosingReportDto>(WebJson);
        report2!.CashCalculation.CashUdhaariGivenOut.Should().Be(3500m);
        report2.CashCalculation.CashUdhaariReversalsIn.Should().Be(1000m);
        report2.ExpectedClosingCash.Should().Be(8000m);

        // Close the day cleanly with exact counted cash 8000 -> creating CashGiven on closed day MUST fail
        var submitReq = Authed(HttpMethod.Post, $"/api/cash/sessions/{openSession!.Id}/submit-closing", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        submitReq.Content = JsonContent.Create(new { countedClosingCash = 8000m, expectedRowVersion = openSession.RowVersion });
        var closeResp = await _client.SendAsync(submitReq);
        closeResp.EnsureSuccessStatusCode();
        var closedSession = await closeResp.Content.ReadFromJsonAsync<DailyCashSessionDto>(WebJson);
        closedSession!.Status.Should().Be(DailyCashSessionStatus.Closed);

        var closedReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        closedReq.Content = JsonContent.Create(new
        {
            customerId,
            branchId = _branchAId,
            udhaariType = "CashGiven",
            amount = 200m,
            entryDate = today.ToString("yyyy-MM-dd"),
            notes = "After close",
            paymentMode = "Cash",
            paymentAccountId = _shopACashAccountId
        });
        var closedResp = await _client.SendAsync(closedReq);
        closedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await closedResp.Content.ReadAsStringAsync()).Should().Contain("cash_day_closed");

        // Reconciliation job reports zero drift for customer credit
        await using var db = CreateOwnerDb();
        var job = new ReconciliationJob(db, null!, NullLogger<ReconciliationJob>.Instance);
        var auditSpy = new NoOpAuditWriter();
        await job.ReconcileCustomerCreditAsync(_tenantId, db, auditSpy, CancellationToken.None);
        auditSpy.Actions.Should().NotContain("reconciliation.drift_detected");
    }

    [Fact]
    public async Task Approvals_CreditLimitModes_AndThreshold_PendingUntilOwnerApproves()
    {
        var today = TodayIst();

        // Configure global ManualUdhaariThreshold = 500
        var threshReq = Authed(HttpMethod.Put, "/api/approvals/thresholds", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        threshReq.Content = JsonContent.Create(new { operationType = "ManualUdhaariThreshold", thresholdAmount = 500m });
        (await _client.SendAsync(threshReq)).EnsureSuccessStatusCode();

        // 1. Worker submits NEW customer + 900 UnitemizedCredit (> 500 threshold) -> 202 PENDING_APPROVAL, ZERO orphan customer!
        var pendingReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _workerToken, WorkerDeviceId, _branchAId, Guid.NewGuid().ToString());
        pendingReq.Content = JsonContent.Create(new
        {
            newCustomer = new { name = "Pending Customer", phone = "9840099887" },
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 900m,
            entryDate = today.ToString("yyyy-MM-dd"),
            notes = "Above worker threshold"
        });
        var pendingResp = await _client.SendAsync(pendingReq);
        pendingResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var pendingResult = await pendingResp.Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson);
        pendingResult!.Status.Should().Be("PENDING_APPROVAL");
        pendingResult.ApprovalOperationType.Should().Be(ApprovalOperationTypes.ManualUdhaariThreshold);

        await using (var db = CreateOwnerDb())
        {
            (await db.Customers.IgnoreQueryFilters().AnyAsync(c => c.TenantId == _tenantId && c.Phone == "9840099887")).Should().BeFalse();
            (await db.CustomerUdhaari.IgnoreQueryFilters().CountAsync(u => u.TenantId == _tenantId)).Should().Be(0);
        }

        // Owner approves -> atomically creates customer + udhaari + ledger entry!
        var approveReq = Authed(HttpMethod.Post, $"/api/approvals/{pendingResult.ApprovalRequestId}/approve", _ownerToken, OwnerDeviceId, _branchAId);
        approveReq.Content = JsonContent.Create(new { comment = "Approved" });
        (await _client.SendAsync(approveReq)).EnsureSuccessStatusCode();

        Guid approvedCustId;
        await using (var db = CreateOwnerDb())
        {
            var cust = await db.Customers.IgnoreQueryFilters().SingleAsync(c => c.TenantId == _tenantId && c.Phone == "9840099887");
            approvedCustId = cust.Id;
            var ud = await db.CustomerUdhaari.IgnoreQueryFilters().SingleAsync(u => u.TenantId == _tenantId && u.CustomerId == cust.Id);
            ud.ApprovalRequestId.Should().Be(pendingResult.ApprovalRequestId);
            ud.Amount.Should().Be(900m);
        }

        // 2. Credit limit WARN_ONLY posts immediately with warning
        var limitReq = Authed(HttpMethod.Patch, $"/api/customers/{approvedCustId}/credit-limit", _ownerToken, OwnerDeviceId, _branchAId);
        limitReq.Content = JsonContent.Create(new { creditLimit = 1000m, creditLimitBreachMode = "WARN_ONLY" });
        (await _client.SendAsync(limitReq)).EnsureSuccessStatusCode();

        var warnReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _workerToken, WorkerDeviceId, _branchAId, Guid.NewGuid().ToString());
        warnReq.Content = JsonContent.Create(new
        {
            customerId = approvedCustId,
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 200m,
            notes = "Warn only test"
        });
        var warnResp = await _client.SendAsync(warnReq);
        warnResp.StatusCode.Should().Be(HttpStatusCode.Created);
        (await warnResp.Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson))!.CreditLimitWarning.Should().NotBeNull();

        // 3. HARD_BLOCK blocks cleanly
        var hardReq = Authed(HttpMethod.Patch, $"/api/customers/{approvedCustId}/credit-limit", _ownerToken, OwnerDeviceId, _branchAId);
        hardReq.Content = JsonContent.Create(new { creditLimit = 1000m, creditLimitBreachMode = "HARD_BLOCK" });
        (await _client.SendAsync(hardReq)).EnsureSuccessStatusCode();

        var blockedReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _workerToken, WorkerDeviceId, _branchAId, Guid.NewGuid().ToString());
        blockedReq.Content = JsonContent.Create(new
        {
            customerId = approvedCustId,
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 100m,
            notes = "Should hard block"
        });
        var blockedResp = await _client.SendAsync(blockedReq);
        blockedResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await blockedResp.Content.ReadAsStringAsync()).Should().Contain("credit_limit_hard_blocked");

        // 4. REQUIRE_OWNER_APPROVAL queues single CreditLimitBreach approval (EntityType=CustomerUdhaari)
        var reqApprMode = Authed(HttpMethod.Patch, $"/api/customers/{approvedCustId}/credit-limit", _ownerToken, OwnerDeviceId, _branchAId);
        reqApprMode.Content = JsonContent.Create(new { creditLimit = 1000m, creditLimitBreachMode = "REQUIRE_OWNER_APPROVAL" });
        (await _client.SendAsync(reqApprMode)).EnsureSuccessStatusCode();

        var breachReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _workerToken, WorkerDeviceId, _branchAId, Guid.NewGuid().ToString());
        breachReq.Content = JsonContent.Create(new
        {
            customerId = approvedCustId,
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 600m,
            notes = "Triggers both credit limit and threshold"
        });
        var breachResp = await _client.SendAsync(breachReq);
        breachResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var breachRes = await breachResp.Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson);
        breachRes!.ApprovalOperationType.Should().Be(ApprovalOperationTypes.CreditLimitBreach);
    }

    [Fact]
    public async Task MixedFifo_Reminders_Wasooli_ReportsExclusion_AndBackupRoundTrip()
    {
        var today = TodayIst();

        // Create customer
        var custReq = Authed(HttpMethod.Post, "/api/customers", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        custReq.Content = JsonContent.Create(new { name = "Sita Reports", phone = "9850011225" });
        var custResp = await _client.SendAsync(custReq);
        custResp.EnsureSuccessStatusCode();
        var customerId = (await custResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. Standalone udhaari of 1000 at Shop Alpha (dated today, due today)
        var udReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        udReq.Content = JsonContent.Create(new
        {
            customerId,
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 1000m,
            entryDate = today.ToString("yyyy-MM-dd"),
            dueDate = today.ToString("yyyy-MM-dd"),
            notes = "Direct balance due"
        });
        var ud = (await (await _client.SendAsync(udReq)).Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson))!.Udhaari!;

        // 2. Wasooli assignment reflects standalone udhaari balance
        var waReq = Authed(HttpMethod.Post, "/api/wasooli/assignments", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        waReq.Content = JsonContent.Create(new
        {
            workerUserId = _workerId,
            items = new[] { new { customerId, branchId = _branchAId, targetAmount = 1000m } }
        });
        var waResp = await _client.SendAsync(waReq);
        waResp.EnsureSuccessStatusCode();
        var assignments = await waResp.Content.ReadFromJsonAsync<List<WasooliAssignmentDto>>(WebJson);
        assignments.Should().NotBeNull();
        assignments!.Single().ConsolidatedOutstandingBalance.Should().Be(1000m);
        assignments!.Single().BranchOutstandingBalance.Should().Be(1000m);

        // 3. Payment reminder draft & log targeting CustomerUdhaariId
        var draftResp = await _client.SendAsync(Authed(HttpMethod.Get, $"/api/customers/{customerId}/payment-reminder-draft?customerUdhaariId={ud.Id}", _ownerToken, OwnerDeviceId, _branchAId));
        draftResp.EnsureSuccessStatusCode();
        var draft = await draftResp.Content.ReadFromJsonAsync<PaymentReminderDraftDto>(WebJson);
        draft!.AmountDue.Should().Be(1000m);
        draft.UdhaariNumber.Should().Be(ud.UdhaariNumber);

        var logRemReq = Authed(HttpMethod.Post, $"/api/customers/{customerId}/payment-reminders", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        logRemReq.Content = JsonContent.Create(new { channel = "WHATSAPP", customerUdhaariId = ud.Id, notes = "Sent politely" });
        (await _client.SendAsync(logRemReq)).StatusCode.Should().Be(HttpStatusCode.Created);

        // Overdue/upcoming list includes the udhaari row
        var ovResp = await _client.SendAsync(Authed(HttpMethod.Get, "/api/customers/overdue?includeUpcoming=true&includeWithoutDueDate=true", _ownerToken, OwnerDeviceId, _branchAId));
        ovResp.EnsureSuccessStatusCode();
        var ov = await ovResp.Content.ReadFromJsonAsync<OverdueBillsReportDto>(WebJson);
        ov!.Items.Should().ContainSingle(i => i.CustomerUdhaariId == ud.Id && i.ItemType == "Udhaari" && i.ReminderCount == 1);

        // 4. Cross-shop FIFO payment at Shop Beta allocates to Shop Alpha udhaari cleanly
        var payReq = Authed(HttpMethod.Post, $"/api/customers/{customerId}/payments", _ownerToken, OwnerDeviceId, _branchBId, Guid.NewGuid().ToString());
        payReq.Content = JsonContent.Create(new { amount = 400m, paymentMode = "Cash", branchId = _branchBId, autoAllocateFifo = true });
        var payRes = await (await _client.SendAsync(payReq)).Content.ReadFromJsonAsync<RecordCustomerAccountPaymentResult>(WebJson);
        payRes!.AllocatedAmount.Should().Be(400m);
        payRes.Allocations.Single().CustomerUdhaariId.Should().Be(ud.Id);
        payRes.Allocations.Single().IsCrossShop.Should().BeTrue();

        var balSummary = await (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/customers/{customerId}/balance-summary", _ownerToken, OwnerDeviceId, _branchAId)))
            .Content.ReadFromJsonAsync<CustomerBalanceSummaryDto>(WebJson);
        balSummary!.OutstandingBalance.Should().Be(600m);
        balSummary.UnpaidUdhaariBalance.Should().Be(600m);
        balSummary.IsReconciled.Should().BeTrue();

        // 5. Reports invariance: ZERO Sales Revenue, ZERO GST turnover, ZERO P&L profit impact; separate MANUAL_UDHAARI line
        var gst = await (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/reports/gst-summary?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}", _ownerToken, OwnerDeviceId, _branchAId)))
            .Content.ReadFromJsonAsync<GstSummaryReportDto>(WebJson);
        gst!.OutwardTaxableSupplies.TaxableValue.Should().Be(0m);

        var pnl = await (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/reports/profit-and-loss?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}", _ownerToken, OwnerDeviceId, _branchAId)))
            .Content.ReadFromJsonAsync<ProfitAndLossReportDto>(WebJson);
        pnl!.Summary.GrossSalesRevenue.Should().Be(0m);
        pnl.Summary.NetProfit.Should().Be(0m);
        pnl.ExcludedNonPnlItems.ManualUdhaariUnitemized.Should().Be(1000m);

        var ledger = await (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/reports/business-ledger?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}", _ownerToken, OwnerDeviceId, _branchAId)))
            .Content.ReadFromJsonAsync<CompleteBusinessLedgerDto>(WebJson);
        ledger!.Reconciliation.GrossSalesRevenue.Should().Be(0m);
        ledger.Reconciliation.ManualUdhaariUnitemizedTotal.Should().Be(1000m);
        ledger.Entries.Should().ContainSingle(e => e.Classification == BusinessLedgerClassification.ManualUdhaari && e.ReferenceId == ud.UdhaariNumber);

        // 6. Backup export/wipe/import round-trip preserves standalone udhaari, allocation, reminder, and ledger link
        var backupPath = Path.Combine(Path.GetTempPath(), $"udhaari-backup-{_tenantId:N}.json");
        try
        {
            var exportCode = await Program.ExecuteCliModeAsync(
                new[] { "--export-backup-and-exit", "--backup-path", backupPath, "--tenant-id", _tenantId.ToString(), "--connection", _fixture.OwnerConnectionString },
                _factory.Services);
            exportCode.Should().Be(0);

            await using var db = CreateOwnerDb();
            await db.ExecuteRawSqlAsync("SELECT public.delete_tenant_data_for_restore({0})", new object[] { _tenantId });
            (await db.CustomerUdhaari.IgnoreQueryFilters().CountAsync(u => u.TenantId == _tenantId)).Should().Be(0);

            var importCode = await Program.ExecuteCliModeAsync(
                new[] { "--import-backup-and-exit", "--backup-path", backupPath, "--connection", _fixture.OwnerConnectionString },
                _factory.Services);
            importCode.Should().Be(0);

            (await db.CustomerUdhaari.IgnoreQueryFilters().CountAsync(u => u.TenantId == _tenantId)).Should().Be(1);
            (await db.CustomerPaymentAllocations.IgnoreQueryFilters().CountAsync(a => a.TenantId == _tenantId && a.CustomerUdhaariId == ud.Id)).Should().Be(1);
            (await db.PaymentReminders.IgnoreQueryFilters().CountAsync(r => r.TenantId == _tenantId && r.CustomerUdhaariId == ud.Id)).Should().Be(1);
        }
        finally
        {
            if (File.Exists(backupPath)) File.Delete(backupPath);
        }
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public List<string> Actions { get; } = new();
        public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId, object? changes = null, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private sealed class BranchRestrictedScope : IAccessScope
    {
        public BranchRestrictedScope(Guid tenantId, Guid allowedBranchId)
        {
            TenantId = tenantId;
            BranchIds = new HashSet<Guid> { allowedBranchId };
        }
        public Guid TenantId { get; }
        public bool HasTenantContext => true;
        public Guid UserId { get; } = Guid.NewGuid();
        public IReadOnlySet<Guid> BranchIds { get; }
        public bool AllBranches => false;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string> { PermissionCatalog.CustomersUdhaariManage };
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;
        public bool HasBranchAccess(Guid branchId) => BranchIds.Contains(branchId);
        public bool HasPermission(string permissionCode) => Permissions.Contains(permissionCode);
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    private sealed class FixedClock : IBusinessClock
    {
        public FixedClock(DateOnly date)
        {
            BusinessDate = date;
            BusinessTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
            UtcNow = TimeProvider.System.GetUtcNow();
            LocalNow = TimeZoneInfo.ConvertTime(UtcNow, BusinessTimeZone);
        }
        public DateTimeOffset UtcNow { get; }
        public DateTimeOffset LocalNow { get; }
        public DateOnly BusinessDate { get; }
        public TimeZoneInfo BusinessTimeZone { get; }
        public (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcDayWindow(DateOnly businessDate)
        {
            var startLocal = businessDate.ToDateTime(TimeOnly.MinValue);
            var startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(startLocal, BusinessTimeZone), TimeSpan.Zero);
            return (startUtc, startUtc.AddDays(1));
        }
    }

    [Fact]
    public async Task SecurityAndValidation_CreditPolicyGate_NulChars_NewCustomerHardBlock_AndBranchIsolation()
    {
        var today = TodayIst();

        // 1. Worker WITHOUT settings:manage cannot set creditLimit or creditLimitBreachMode on new customer
        var policyReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _workerToken, WorkerDeviceId, _branchAId, Guid.NewGuid().ToString());
        policyReq.Content = JsonContent.Create(new
        {
            newCustomer = new { name = "Policy Bypass", phone = "9811122233", creditLimit = 5000m, creditLimitBreachMode = "WARN_ONLY" },
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 200m,
            notes = "Attempt override"
        });
        (await _client.SendAsync(policyReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. NUL char in new customer name returns 422 (not 500)
        var nulReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        nulReq.Content = JsonContent.Create(new
        {
            newCustomer = new { name = "Bad\0Name", phone = "9811122244" },
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 100m,
            notes = "NUL check"
        });
        (await _client.SendAsync(nulReq)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 3. Out-of-range credit limit (> numeric(18,2)) returns 422 (not 500)
        var overflowReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        overflowReq.Content = JsonContent.Create(new
        {
            newCustomer = new { name = "Overflow Limit", phone = "9811122255", creditLimit = 10_000_000_000_000_000m },
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 100m,
            notes = "Overflow check"
        });
        (await _client.SendAsync(overflowReq)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 4. Verify explicit branch predicate in GetOverdueBillsHandler & LoadOpenUdhaariForFifoAsync
        // when caller has a branch-restricted IAccessScope (AllBranches = false, BranchA only) even though
        // EF Core IgnoreQueryFilters() appears in reversal subqueries/joins.
        var custBReq = Authed(HttpMethod.Post, "/api/customers", _ownerToken, OwnerDeviceId, _branchBId, Guid.NewGuid().ToString());
        custBReq.Content = JsonContent.Create(new { name = "Branch B Only", phone = "9811122266" });
        var custBId = (await (await _client.SendAsync(custBReq)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var udBReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchBId, Guid.NewGuid().ToString());
        udBReq.Content = JsonContent.Create(new
        {
            customerId = custBId,
            branchId = _branchBId,
            udhaariType = "UnitemizedCredit",
            amount = 750m,
            entryDate = today.ToString("yyyy-MM-dd"),
            dueDate = today.AddDays(5).ToString("yyyy-MM-dd"),
            notes = "Branch B secret debt"
        });
        var udB = (await (await _client.SendAsync(udBReq)).Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson))!.Udhaari!;

        var branchAScope = new BranchRestrictedScope(_tenantId, _branchAId);
        await using (var scopedDb = CreateOwnerDb())
        {
            var ovHandler = new GetOverdueBillsHandler(scopedDb, branchAScope, new FixedClock(today));
            var ovA = await ovHandler.Handle(
                new GetOverdueBillsQuery(BranchId: null, IncludeUpcoming: true, IncludeWithoutDueDate: true),
                CancellationToken.None);
            ovA.Items.Should().NotContain(i => i.CustomerUdhaariId == udB.Id);

            var fifoUdhaari = await CustomerPaymentAllocationHelper.LoadOpenUdhaariForFifoAsync(
                scopedDb, branchAScope, custBId, branchId: null, CancellationToken.None);
            fifoUdhaari.Should().BeEmpty();
        }

        // 5. New-customer approval re-checks HARD_BLOCK if owner changes global default while pending
        var threshReq = Authed(HttpMethod.Put, "/api/approvals/thresholds", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        threshReq.Content = JsonContent.Create(new { operationType = "ManualUdhaariThreshold", thresholdAmount = 500m });
        (await _client.SendAsync(threshReq)).EnsureSuccessStatusCode();

        // Owner sets tenant policy to WARN_ONLY first, then submits a new customer via approval payload,
        // wait: owner bypasses threshold, so grant worker settings:manage? Instead, test directly via ExecuteApprovedAsync
        // by creating a pending ApprovalRequest whose NewCustomer has CreditLimit=100, Amount=200, then flipping global mode to HARD_BLOCK.
        var pendingApproval = ApprovalRequest.Create(
            tenantId: _tenantId,
            branchId: _branchAId,
            operationType: ApprovalOperationTypes.ManualUdhaariThreshold,
            entityType: "CustomerUdhaari",
            entityId: "NEW_CUSTOMER",
            requesterUserId: _workerId,
            requesterDeviceId: WorkerDeviceId,
            requestedAt: TimeProvider.System.GetUtcNow(),
            requestedValue: 200m,
            baselineValue: 100m,
            requestReason: "New customer pending test",
            metadataJson: JsonSerializer.Serialize(new
            {
                customerName = "Pending HardBlock",
                newCustomer = new { name = "Pending HardBlock", phone = "9811122299", creditLimit = 100m },
                confirmDuplicatePhone = false,
                branchId = _branchAId,
                branchName = "Shop Alpha",
                udhaariType = "UnitemizedCredit",
                amount = 200m,
                entryDate = today.ToString("yyyy-MM-dd"),
                notes = "Pending before HARD_BLOCK flip",
                creditLimitBreached = true,
                creditLimit = 100m,
                existingBalance = 0m,
                projectedBalance = 200m,
                thresholdExceeded = true,
                effectiveThreshold = 100m
            }, WebJson));
        await using (var db = CreateOwnerDb())
        {
            db.ApprovalRequests.Add(pendingApproval);
            await db.SaveChangesAsync();
        }

        var policyHardReq = Authed(HttpMethod.Put, "/api/settings/credit-limit-policy", _ownerToken, OwnerDeviceId, _branchAId);
        policyHardReq.Content = JsonContent.Create(new { defaultBreachMode = "HARD_BLOCK" });
        (await _client.SendAsync(policyHardReq)).EnsureSuccessStatusCode();

        var apprHardReq = Authed(HttpMethod.Post, $"/api/approvals/{pendingApproval.Id}/approve", _ownerToken, OwnerDeviceId, _branchAId);
        apprHardReq.Content = JsonContent.Create(new { comment = "Should block" });
        var apprHardResp = await _client.SendAsync(apprHardReq);
        apprHardResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await apprHardResp.Content.ReadAsStringAsync()).Should().Contain("credit_limit_hard_blocked");

        await using (var db = CreateOwnerDb())
        {
            (await db.Customers.IgnoreQueryFilters().AnyAsync(c => c.TenantId == _tenantId && c.Phone == "9811122299")).Should().BeFalse();
        }

        // 6. General POST /api/approvals rejects standalone udhaari approval creation
        var forgedApprReq = Authed(HttpMethod.Post, "/api/approvals", _workerToken, WorkerDeviceId, _branchAId, Guid.NewGuid().ToString());
        forgedApprReq.Content = JsonContent.Create(new
        {
            operationType = ApprovalOperationTypes.ManualUdhaariThreshold,
            entityType = "CustomerUdhaari",
            entityId = "NEW_CUSTOMER",
            requestedValue = 100m,
            requestReason = "Forged via general endpoint"
        });
        var forgedResp = await _client.SendAsync(forgedApprReq);
        forgedResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await forgedResp.Content.ReadAsStringAsync()).Should().Contain("udhaari_approval_endpoint_forbidden");

        // 7. Valid 500-char notes exceeding threshold returns 202 PENDING_APPROVAL (reason bounded <= 500 chars)
        var longNotes = new string('N', 500);
        var longNotesReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _workerToken, WorkerDeviceId, _branchAId, Guid.NewGuid().ToString());
        longNotesReq.Content = JsonContent.Create(new
        {
            newCustomer = new { name = "Long Note Customer", phone = "9811122277" },
            branchId = _branchAId,
            udhaariType = "UnitemizedCredit",
            amount = 900m,
            entryDate = today.ToString("yyyy-MM-dd"),
            notes = longNotes
        });
        var longNotesResp = await _client.SendAsync(longNotesReq);
        longNotesResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var longNotesRes = await longNotesResp.Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson);
        await using (var db = CreateOwnerDb())
        {
            var savedAppr = await db.ApprovalRequests.IgnoreQueryFilters().SingleAsync(a => a.Id == longNotesRes!.ApprovalRequestId!.Value);
            savedAppr.RequestReason.Should().NotBeNull();
            savedAppr.RequestReason!.Length.Should().BeLessThanOrEqualTo(500);
            savedAppr.MetadataJson.Should().Contain(longNotes);
        }

        // 8. Past EntryDate udhaari uses EntryDate (not CreatedAt) as SaleDate in GetOverdueBills
        var pastDate = today.AddDays(-10);
        var backdatedReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _ownerToken, OwnerDeviceId, _branchAId, Guid.NewGuid().ToString());
        backdatedReq.Content = JsonContent.Create(new
        {
            customerId = custBId,
            branchId = _branchBId,
            udhaariType = "UnitemizedCredit",
            amount = 150m,
            entryDate = pastDate.ToString("yyyy-MM-dd"),
            dueDate = today.AddDays(2).ToString("yyyy-MM-dd"),
            notes = "Backdated udhaari"
        });
        var backdated = (await (await _client.SendAsync(backdatedReq)).Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson))!.Udhaari!;
        var ovBack = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/customers/overdue?includeUpcoming=true&includeWithoutDueDate=true", _ownerToken, OwnerDeviceId, _branchBId)))
            .Content.ReadFromJsonAsync<OverdueBillsReportDto>(WebJson);
        var backRow = ovBack!.Items.Single(i => i.CustomerUdhaariId == backdated.Id);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(backRow.SaleDate, tz).DateTime).Should().Be(pastDate);
    }
}
