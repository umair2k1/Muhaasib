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
using Muhaasib.Application.FinanceOps.EmployeeAdvances;
using Muhaasib.Application.FinanceOps.Expenses.GetMonthlyTotal;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Reporting.Dashboard;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.FinanceOps;

[Collection("postgres")]
public class EmployeeAdvancesIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _shopId = Guid.NewGuid();
    private readonly Guid _godownId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _worker1Id = Guid.NewGuid();
    private readonly Guid _worker2Id = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public EmployeeAdvancesIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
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

        var tenant = Tenant.Create("EmpAdv #11 Tenant", subdomain: "ea11-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var shop = Branch.Create(_tenantId, "SH1", "Main Shop", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(shop, _shopId);
        var godown = Branch.Create(_tenantId, "GD1", "Central Godown", locationType: LocationTypeCodes.Godown, maintainsCashBalance: false);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(godown, _godownId);
        db.Branches.AddRange(shop, godown);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Worker", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.AddRange(ownerRole, workerRole);

        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));
        foreach (var perm in StandardRoles.DefaultWorkerPermissions)
            db.RolePermissions.Add(RolePermission.Create(_workerRoleId, perm));

        var owner = User.Create(_tenantId, "owner@ea11.test", passwordHash, "Owner Ali");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker1 = User.Create(_tenantId, "worker1@ea11.test", passwordHash, "Bilal Staff");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker1, _worker1Id);
        var worker2 = User.Create(_tenantId, "worker2@ea11.test", passwordHash, "Imran Staff");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker2, _worker2Id);
        db.Users.AddRange(owner, worker1, worker2);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerId, _shopId, isDefault: true),
            UserBranch.Create(_ownerId, _godownId),
            UserBranch.Create(_worker1Id, _shopId, isDefault: true),
            UserBranch.Create(_worker2Id, _shopId, isDefault: true));

        var now = DateTimeOffset.UtcNow;
        db.ExpenseCategories.Add(ExpenseCategory.Create(_tenantId, "Salary", now));
        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantId, "ea11-owner-dev", "Owner Phone", DevicePlatform.Android, _ownerId, now),
            Device.CreateApprovedBootstrap(_tenantId, "ea11-worker-dev", "Worker Phone", DevicePlatform.Android, _worker1Id, now));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES " +
            "(@oId, @oRole, NULL), (@w1Id, @wRole, NULL), (@w2Id, @wRole, NULL);", conn);
        cmd.Parameters.AddWithValue("oId", _ownerId);
        cmd.Parameters.AddWithValue("oRole", _ownerRoleId);
        cmd.Parameters.AddWithValue("w1Id", _worker1Id);
        cmd.Parameters.AddWithValue("w2Id", _worker2Id);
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

    private async Task<HttpClient> CreateClientAsync(string email, string deviceId, Guid? branchId = null)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Device-Id", deviceId);
        if (branchId.HasValue)
            client.DefaultRequestHeaders.Add("X-Branch-Id", branchId.Value.ToString());

        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email,
            password = "Password123!",
            tenantId = _tenantId,
            deviceId
        });
        login.EnsureSuccessStatusCode();
        var doc = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var token = doc.RootElement.GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Worker_IsDenied_AllEmployeeAdvanceEndpoints()
    {
        var workerClient = await CreateClientAsync("worker1@ea11.test", "ea11-worker-dev", _shopId);
        var ownerClient = await CreateClientAsync("owner@ea11.test", "ea11-owner-dev", _shopId);

        var createByWorker = await workerClient.PostAsJsonAsync("/api/employee-advances", new
        {
            employeeUserId = _worker1Id,
            advanceType = "SalaryAdvance",
            principalAmount = 1500m,
            branchId = _shopId
        });
        createByWorker.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var listByWorker = await workerClient.GetAsync("/api/employee-advances");
        listByWorker.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var reportByWorker = await workerClient.GetAsync("/api/reports/employee-advances");
        reportByWorker.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner creates an advance; worker cannot view, disburse, repay, or cancel it
        var ownerCreate = await ownerClient.PostAsJsonAsync("/api/employee-advances", new
        {
            employeeUserId = _worker1Id,
            advanceType = "EmployeeLoan",
            principalAmount = 5000m,
            branchId = _shopId
        });
        ownerCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await ownerCreate.Content.ReadFromJsonAsync<EmployeeAdvanceDto>(JsonOpts))!;

        (await workerClient.GetAsync($"/api/employee-advances/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await workerClient.PostAsJsonAsync($"/api/employee-advances/{created.Id}/disburse", new { paymentMode = "Cash" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await workerClient.PostAsJsonAsync($"/api/employee-advances/{created.Id}/repayments", new
        {
            entryType = "Repayment",
            amount = 500m,
            paymentMode = "Cash"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await workerClient.PostAsJsonAsync($"/api/employee-advances/{created.Id}/cancel", new { reason = "Nope" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task EndToEnd_ConcurrentLoans_Repayments_SalaryDeduction_ReportSeparation_Reversals_And_BackupRoundtrip()
    {
        var ownerClient = await CreateClientAsync("owner@ea11.test", "ea11-owner-dev", _shopId);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));

        // 0. Baseline expense total and dashboard profit
        var baseMonthly = (await ownerClient.GetFromJsonAsync<MonthlyExpenseTotalDto>(
            $"/api/expenses/monthly-total?year={today.Year}&month={today.Month}", JsonOpts))!;
        var baseDashboard = (await ownerClient.GetFromJsonAsync<DashboardDto>("/api/reports/dashboard", JsonOpts))!;

        // 1. Offline header rejected on owner-only advance creation
        using (var offlineReq = new HttpRequestMessage(HttpMethod.Post, "/api/employee-advances"))
        {
            offlineReq.Headers.Add("X-Offline-Sync", "true");
            offlineReq.Content = JsonContent.Create(new
            {
                employeeUserId = _worker1Id,
                advanceType = "SalaryAdvance",
                principalAmount = 1000m,
                advanceDate = today,
                branchId = _shopId
            });
            var offlineResp = await ownerClient.SendAsync(offlineReq);
            offlineResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await offlineResp.Content.ReadAsStringAsync()).Should().Contain("offline_approval_not_allowed");
        }

        // 2. Owner creates TWO concurrent advances for worker1 + ONE for worker2 (auto-approved)
        var createKey = Guid.NewGuid().ToString();
        using var createReq1 = new HttpRequestMessage(HttpMethod.Post, "/api/employee-advances");
        createReq1.Headers.Add("Idempotency-Key", createKey);
        createReq1.Content = JsonContent.Create(new
        {
            employeeUserId = _worker1Id,
            advanceType = "SalaryAdvance",
            principalAmount = 5000m,
            advanceDate = today.AddDays(-2),
            branchId = _shopId,
            notes = "Mid-month salary advance"
        });
        var resp1 = await ownerClient.SendAsync(createReq1);
        resp1.StatusCode.Should().Be(HttpStatusCode.Created);
        var adv1 = (await resp1.Content.ReadFromJsonAsync<EmployeeAdvanceDto>(JsonOpts))!;
        adv1.Status.Should().Be(EmployeeAdvanceStatus.Approved);
        adv1.ApprovedByUserId.Should().Be(_ownerId);
        adv1.OutstandingBalance.Should().Be(0m);

        // Idempotent replay returns same advance
        using var createReq1Replay = new HttpRequestMessage(HttpMethod.Post, "/api/employee-advances");
        createReq1Replay.Headers.Add("Idempotency-Key", createKey);
        createReq1Replay.Content = JsonContent.Create(new
        {
            employeeUserId = _worker1Id,
            advanceType = "SalaryAdvance",
            principalAmount = 5000m,
            advanceDate = today.AddDays(-2),
            branchId = _shopId,
            notes = "Mid-month salary advance"
        });
        var resp1Replay = await ownerClient.SendAsync(createReq1Replay);
        resp1Replay.StatusCode.Should().Be(HttpStatusCode.Created);
        resp1Replay.Headers.TryGetValues("Idempotent-Replayed", out var replayVals).Should().BeTrue();
        replayVals!.Should().Contain("true");
        var adv1Replay = (await resp1Replay.Content.ReadFromJsonAsync<EmployeeAdvanceDto>(JsonOpts))!;
        adv1Replay.Id.Should().Be(adv1.Id);

        var adv2Resp = await ownerClient.PostAsJsonAsync("/api/employee-advances", new
        {
            employeeUserId = _worker1Id,
            advanceType = "EmployeeLoan",
            principalAmount = 12000m,
            advanceDate = today.AddDays(-1),
            branchId = _shopId,
            notes = "Medical loan"
        });
        adv2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var adv2 = (await adv2Resp.Content.ReadFromJsonAsync<EmployeeAdvanceDto>(JsonOpts))!;

        var adv3Resp = await ownerClient.PostAsJsonAsync("/api/employee-advances", new
        {
            employeeUserId = _worker2Id,
            advanceType = "SalaryAdvance",
            principalAmount = 3000m,
            advanceDate = today,
            branchId = _shopId
        });
        adv3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var adv3 = (await adv3Resp.Content.ReadFromJsonAsync<EmployeeAdvanceDto>(JsonOpts))!;

        // 3. Cash disbursement from non-shop godown rejected
        var badGodownDisb = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/disburse", new
        {
            paymentMode = "Cash",
            branchId = _godownId
        });
        badGodownDisb.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await badGodownDisb.Content.ReadAsStringAsync()).Should().Contain("non_shop_location_not_allowed");

        // 4. Disburse all three (adv1 Cash, adv2 BankTransfer, adv3 Cash)
        var disb1Resp = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/disburse", new
        {
            paymentMode = "Cash",
            disbursementDate = today.AddDays(-2),
            reference = "CASH-DISB-1"
        });
        disb1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var disb1 = (await disb1Resp.Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        disb1.Advance.Status.Should().Be(EmployeeAdvanceStatus.Disbursed);
        disb1.Advance.OutstandingBalance.Should().Be(5000m);
        disb1.Entries.Should().ContainSingle(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement && e.Debit == 5000m);

        var disb2 = (await (await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv2.Id}/disburse", new
        {
            paymentMode = "BankTransfer",
            disbursementDate = today.AddDays(-1),
            reference = "NEFT-9001"
        })).Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        disb2.Advance.OutstandingBalance.Should().Be(12000m);

        var disb3 = (await (await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv3.Id}/disburse", new
        {
            paymentMode = "Cash",
            disbursementDate = today
        })).Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        disb3.Advance.OutstandingBalance.Should().Be(3000m);

        // Verify disbursements did NOT increase expense totals or reduce monthly profit!
        var afterDisbMonthly = (await ownerClient.GetFromJsonAsync<MonthlyExpenseTotalDto>(
            $"/api/expenses/monthly-total?year={today.Year}&month={today.Month}", JsonOpts))!;
        afterDisbMonthly.TotalAmount.Should().Be(baseMonthly.TotalAmount);
        var afterDisbDashboard = (await ownerClient.GetFromJsonAsync<DashboardDto>("/api/reports/dashboard", JsonOpts))!;
        afterDisbDashboard.MonthlyProfit.Should().Be(baseDashboard.MonthlyProfit);

        // 5. Record a real Salary Expense (₹20,000) — only this counts as expense!
        var salaryExpResp = await ownerClient.PostAsJsonAsync("/api/expenses", new
        {
            description = "Bilal December Salary",
            amount = 20000m,
            category = "Salary",
            expenseDate = today,
            branchId = _shopId,
            paymentMode = "BankTransfer"
        });
        salaryExpResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var salaryExpenseId = JsonDocument.Parse(await salaryExpResp.Content.ReadAsStringAsync())
            .RootElement.GetProperty("id").GetGuid();

        // 6. Partial cash repayment (₹2,000) + linked salary deduction (₹3,000) settles adv1!
        var repay1Resp = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/repayments", new
        {
            entryType = "Repayment",
            amount = 2000m,
            entryDate = today.AddDays(-1),
            paymentMode = "Cash",
            reference = "RCPT-1"
        });
        repay1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var repay1Detail = (await repay1Resp.Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        repay1Detail.Advance.OutstandingBalance.Should().Be(3000m);
        repay1Detail.Advance.Status.Should().Be(EmployeeAdvanceStatus.Disbursed);
        var repay1EntryId = repay1Detail.Entries.Last().Id;

        // Overpayment rejected
        var overpayResp = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/repayments", new
        {
            entryType = "SalaryDeduction",
            amount = 3500m,
            entryDate = today,
            linkedExpenseId = salaryExpenseId
        });
        overpayResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await overpayResp.Content.ReadAsStringAsync()).Should().Contain("repayment_exceeds_outstanding");

        // Linked salary deduction settles adv1
        var dedResp = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/repayments", new
        {
            entryType = "SalaryDeduction",
            amount = 3000m,
            entryDate = today,
            linkedExpenseId = salaryExpenseId,
            notes = "Deducted from Dec salary"
        });
        dedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var dedDetail = (await dedResp.Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        dedDetail.Advance.Status.Should().Be(EmployeeAdvanceStatus.Settled);
        dedDetail.Advance.OutstandingBalance.Should().Be(0m);
        dedDetail.Advance.TotalRepaid.Should().Be(2000m);
        dedDetail.Advance.TotalSalaryDeducted.Should().Be(3000m);

        // Partial repayment on adv2 (₹4,000) keeps worker1's two loans independent!
        var adv2RepayResp = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv2.Id}/repayments", new
        {
            entryType = "Repayment",
            amount = 4000m,
            entryDate = today,
            paymentMode = "UPI",
            reference = "UPI-555"
        });
        adv2RepayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adv2Repay = (await adv2RepayResp.Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        adv2Repay.Advance.OutstandingBalance.Should().Be(8000m);
        adv2Repay.Advance.Status.Should().Be(EmployeeAdvanceStatus.Disbursed);

        // Verify expense totals include ONLY the ₹20,000 salary expense — ZERO double counting!
        var afterSalaryMonthly = (await ownerClient.GetFromJsonAsync<MonthlyExpenseTotalDto>(
            $"/api/expenses/monthly-total?year={today.Year}&month={today.Month}", JsonOpts))!;
        afterSalaryMonthly.TotalAmount.Should().Be(baseMonthly.TotalAmount + 20000m);
        var afterSalaryDashboard = (await ownerClient.GetFromJsonAsync<DashboardDto>("/api/reports/dashboard", JsonOpts))!;
        afterSalaryDashboard.MonthlyProfit.Should().Be(baseDashboard.MonthlyProfit - 20000m);

        // 7. Report shows per-employee & per-loan balances accurately, labeled as EmployeeReceivable
        var report = (await ownerClient.GetFromJsonAsync<EmployeeAdvanceBalancesReportDto>(
            "/api/reports/employee-advances?includeSettled=true", JsonOpts))!;
        report.AccountingClassification.Should().Be("EmployeeReceivable");
        report.IncludedInExpenses.Should().BeFalse();
        report.TotalDisbursed.Should().Be(20000m);
        report.TotalCashRepaid.Should().Be(6000m);
        report.TotalSalaryDeducted.Should().Be(3000m);
        report.TotalOutstanding.Should().Be(11000m);
        report.ActiveLoanCount.Should().Be(2);
        report.EmployeeCount.Should().Be(2);

        var w1Row = report.Employees.Single(e => e.EmployeeUserId == _worker1Id);
        w1Row.TotalDisbursed.Should().Be(17000m);
        w1Row.TotalOutstanding.Should().Be(8000m);
        w1Row.ActiveAdvanceCount.Should().Be(1);
        w1Row.SettledAdvanceCount.Should().Be(1);
        w1Row.Advances.Should().HaveCount(2);

        // As-of date before repayments shows original ₹5,000 on adv1
        var asOfReport = (await ownerClient.GetFromJsonAsync<EmployeeAdvanceBalancesReportDto>(
            $"/api/reports/employee-advances?asOfDate={today.AddDays(-2):yyyy-MM-dd}", JsonOpts))!;
        asOfReport.TotalDisbursed.Should().Be(5000m);
        asOfReport.TotalOutstanding.Should().Be(5000m);

        // 8. Reversal rules: reversing disbursement while repayments exist is denied
        var disb1EntryId = disb1.Entries.Single(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement).Id;
        var badDisbRev = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/entries/{disb1EntryId}/reverse", new
        {
            reason = "Should fail"
        });
        badDisbRev.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await badDisbRev.Content.ReadAsStringAsync()).Should().Contain("advance_has_repayments_reverse_first");

        // Reversing repay1 reopens adv1 from Settled -> Disbursed with ₹2,000 outstanding
        var revRepayResp = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/entries/{repay1EntryId}/reverse", new
        {
            reason = "Cash not actually received",
            reversalDate = today
        });
        revRepayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var revRepayDetail = (await revRepayResp.Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        revRepayDetail.Advance.Status.Should().Be(EmployeeAdvanceStatus.Disbursed);
        revRepayDetail.Advance.OutstandingBalance.Should().Be(2000m);
        revRepayDetail.Advance.TotalRepaid.Should().Be(0m);
        var reversalEntryId = revRepayDetail.Entries.Last().Id;

        // Reversing same entry twice returns 409 conflict
        var dupRev = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/entries/{repay1EntryId}/reverse", new
        {
            reason = "Duplicate"
        });
        dupRev.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await dupRev.Content.ReadAsStringAsync()).Should().Contain("entry_already_reversed");

        // Reversing a reversal entry is denied
        var revOfRev = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv1.Id}/entries/{reversalEntryId}/reverse", new
        {
            reason = "Meta reversal"
        });
        revOfRev.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await revOfRev.Content.ReadAsStringAsync()).Should().Contain("cannot_reverse_reversal_entry");

        // 9. Database immutability check: storeos_app cannot UPDATE or DELETE ledger entries!
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var cmdTenant = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{_tenantId}', false);", appConn);
            await cmdTenant.ExecuteNonQueryAsync();

            await using var cmdUpdate = new NpgsqlCommand(
                "UPDATE public.employee_advance_ledger_entries SET debit = 999 WHERE id = @id;", appConn);
            cmdUpdate.Parameters.AddWithValue("id", disb1EntryId);
            var updateEx = await Assert.ThrowsAsync<PostgresException>(() => cmdUpdate.ExecuteNonQueryAsync());
            updateEx.SqlState.Should().Be("42501");

            await using var cmdDelete = new NpgsqlCommand(
                "DELETE FROM public.employee_advance_ledger_entries WHERE id = @id;", appConn);
            cmdDelete.Parameters.AddWithValue("id", disb1EntryId);
            var deleteEx = await Assert.ThrowsAsync<PostgresException>(() => cmdDelete.ExecuteNonQueryAsync());
            deleteEx.SqlState.Should().Be("42501");
        }

        // 10. Full backup export & restore roundtrip preserves employee advances, linked expense FK, and reversal self-FK!
        var exportResp = await ownerClient.PostAsync("/api/tenant/export", null);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var backupDto = (await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts))!;
        backupDto.EmployeeAdvances.Should().NotBeNull();
        backupDto.EmployeeAdvances!.Length.Should().Be(3);
        backupDto.EmployeeAdvanceLedgerEntries.Should().NotBeNull();
        backupDto.EmployeeAdvanceLedgerEntries!.Length.Should().Be(7);

        using var importReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backupDto)
        };
        importReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var importResp = await ownerClient.SendAsync(importReq);
        importResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var importResult = (await importResp.Content.ReadFromJsonAsync<ImportResultDto>(JsonOpts))!;
        importResult.Success.Should().BeTrue(importResult.ErrorMessage);
        importResult.RecordCounts["employee_advances"].Should().Be(3);
        importResult.RecordCounts["employee_advance_ledger_entries"].Should().Be(7);

        // Verify balances match after restore
        var postRestoreReport = (await ownerClient.GetFromJsonAsync<EmployeeAdvanceBalancesReportDto>(
            "/api/reports/employee-advances?includeSettled=true", JsonOpts))!;
        postRestoreReport.TotalOutstanding.Should().Be(13000m); // 11000 + 2000 reopened after repay1 reversal
        postRestoreReport.TotalDisbursed.Should().Be(20000m);
        postRestoreReport.TotalCashRepaid.Should().Be(4000m);
        postRestoreReport.TotalSalaryDeducted.Should().Be(3000m);

        // Malformed null row rejected before deleting tenant data
        var badBackup = backupDto with { EmployeeAdvances = new object?[] { null }! };
        using var badImportReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(badBackup)
        };
        badImportReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await ownerClient.SendAsync(badImportReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Missing ledger entries for disbursed loans rejected before deleting tenant data
        var missingLedgerBackup = backupDto with { EmployeeAdvanceLedgerEntries = Array.Empty<object>() };
        using var missingLedgerReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(missingLedgerBackup)
        };
        missingLedgerReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await ownerClient.SendAsync(missingLedgerReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ReviewFixes_IdempotentCancel_ChronologicalDates_CutoffReport_RowVersionBump_And_MaxAmount()
    {
        var ownerClient = await CreateClientAsync("owner@ea11.test", "ea11-owner-dev", _shopId);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));

        // 1. Oversized amount rejected as validation error (not 500)
        var overflowResp = await ownerClient.PostAsJsonAsync("/api/employee-advances", new
        {
            employeeUserId = _worker1Id,
            advanceType = "EmployeeLoan",
            principalAmount = 10000000000000000m,
            advanceDate = today,
            branchId = _shopId
        });
        ((int)overflowResp.StatusCode).Should().BeOneOf(400, 422);

        // 2. Idempotent cancel replay
        var cancelable = (await (await ownerClient.PostAsJsonAsync("/api/employee-advances", new
        {
            employeeUserId = _worker1Id,
            advanceType = "SalaryAdvance",
            principalAmount = 1000m,
            advanceDate = today,
            branchId = _shopId
        })).Content.ReadFromJsonAsync<EmployeeAdvanceDto>(JsonOpts))!;

        var cancelKey = Guid.NewGuid().ToString();
        using var cancelReq1 = new HttpRequestMessage(HttpMethod.Post, $"/api/employee-advances/{cancelable.Id}/cancel")
        {
            Content = JsonContent.Create(new { reason = "Entered twice" })
        };
        cancelReq1.Headers.Add("Idempotency-Key", cancelKey);
        var cancelResp1 = await ownerClient.SendAsync(cancelReq1);
        cancelResp1.StatusCode.Should().Be(HttpStatusCode.OK);

        using var cancelReq2 = new HttpRequestMessage(HttpMethod.Post, $"/api/employee-advances/{cancelable.Id}/cancel")
        {
            Content = JsonContent.Create(new { reason = "Entered twice" })
        };
        cancelReq2.Headers.Add("Idempotency-Key", cancelKey);
        var cancelResp2 = await ownerClient.SendAsync(cancelReq2);
        cancelResp2.StatusCode.Should().Be(HttpStatusCode.OK);
        cancelResp2.Headers.TryGetValues("Idempotent-Replayed", out var replayVals).Should().BeTrue();
        replayVals!.Should().Contain("true");

        // 3. Chronological date guards + RowVersion bump on partial repayment
        var adv = (await (await ownerClient.PostAsJsonAsync("/api/employee-advances", new
        {
            employeeUserId = _worker1Id,
            advanceType = "EmployeeLoan",
            principalAmount = 1000m,
            advanceDate = today.AddDays(-2),
            branchId = _shopId
        })).Content.ReadFromJsonAsync<EmployeeAdvanceDto>(JsonOpts))!;

        var backdatedDisb = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/disburse", new
        {
            paymentMode = "Cash",
            disbursementDate = today.AddDays(-3)
        });
        backdatedDisb.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await backdatedDisb.Content.ReadAsStringAsync()).Should().Contain("disbursement_date_before_advance_date");

        var disb = (await (await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/disburse", new
        {
            paymentMode = "Cash",
            disbursementDate = today.AddDays(-2)
        })).Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        var versionAfterDisburse = disb.Advance.RowVersion;

        var backdatedRepay = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/repayments", new
        {
            entryType = "Repayment",
            amount = 200m,
            entryDate = today.AddDays(-3),
            paymentMode = "Cash"
        });
        backdatedRepay.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await backdatedRepay.Content.ReadAsStringAsync()).Should().Contain("repayment_date_before_disbursement");

        var partialRepay = (await (await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/repayments", new
        {
            entryType = "Repayment",
            amount = 200m,
            entryDate = today.AddDays(-1),
            paymentMode = "Cash",
            expectedRowVersion = versionAfterDisburse
        })).Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        partialRepay.Advance.OutstandingBalance.Should().Be(800m);
        partialRepay.Advance.RowVersion.Should().NotBe(versionAfterDisburse);

        // Stale request using pre-repayment RowVersion is rejected
        var staleRepay = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/repayments", new
        {
            entryType = "Repayment",
            amount = 100m,
            entryDate = today,
            paymentMode = "Cash",
            expectedRowVersion = versionAfterDisburse
        });
        staleRepay.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await staleRepay.Content.ReadAsStringAsync()).Should().Contain("employee_advance_stale_state");

        // Reversal dated before original entry date is rejected
        var repayEntryId = partialRepay.Entries.Single(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Repayment).Id;
        var backdatedRev = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/entries/{repayEntryId}/reverse", new
        {
            reason = "Wrong date",
            reversalDate = today.AddDays(-2)
        });
        backdatedRev.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await backdatedRev.Content.ReadAsStringAsync()).Should().Contain("reversal_date_before_entry");

        // Valid reversal of repayment, then reverse disbursement on today
        var validRepayRev = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/entries/{repayEntryId}/reverse", new
        {
            reason = "Undo repayment",
            reversalDate = today.AddDays(-1)
        });
        validRepayRev.StatusCode.Should().Be(HttpStatusCode.OK);
        var revDetail = (await validRepayRev.Content.ReadFromJsonAsync<EmployeeAdvanceDetailDto>(JsonOpts))!;
        revDetail.Advance.RowVersion.Should().NotBe(partialRepay.Advance.RowVersion);

        var disbEntryId = revDetail.Entries.Single(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement).Id;
        var disbRev = await ownerClient.PostAsJsonAsync($"/api/employee-advances/{adv.Id}/entries/{disbEntryId}/reverse", new
        {
            reason = "Wrong recipient",
            reversalDate = today
        });
        disbRev.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Historical cutoff report: visible on Day - 1 with 1000 outstanding, excluded on Day 0 and unfiltered
        var currentReport = (await ownerClient.GetFromJsonAsync<EmployeeAdvanceBalancesReportDto>(
            "/api/reports/employee-advances", JsonOpts))!;
        currentReport.TotalOutstanding.Should().Be(0m);
        currentReport.Employees.Should().BeEmpty();

        var asOfYesterday = (await ownerClient.GetFromJsonAsync<EmployeeAdvanceBalancesReportDto>(
            $"/api/reports/employee-advances?asOfDate={today.AddDays(-1):yyyy-MM-dd}", JsonOpts))!;
        asOfYesterday.TotalDisbursed.Should().Be(1000m);
        asOfYesterday.TotalOutstanding.Should().Be(1000m);
        asOfYesterday.ActiveLoanCount.Should().Be(1);

        var asOfToday = (await ownerClient.GetFromJsonAsync<EmployeeAdvanceBalancesReportDto>(
            $"/api/reports/employee-advances?asOfDate={today:yyyy-MM-dd}", JsonOpts))!;
        asOfToday.TotalOutstanding.Should().Be(0m);
        asOfToday.Employees.Should().BeEmpty();

        // 5. Backup import rejects oversized numeric(18,2) PrincipalAmount before tenant cleanup
        var exportResp = await ownerClient.PostAsync("/api/tenant/export", null);
        var backupDto = (await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts))!;
        var mutatedAdvances = backupDto.EmployeeAdvances!.Select(elem =>
        {
            var je = (JsonElement)elem;
            var dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(je.GetRawText())!;
            dict["principalAmount"] = 10000000000000000m;
            return (object)dict;
        }).ToArray();
        var overflowBackup = backupDto with { EmployeeAdvances = mutatedAdvances };
        using var overflowImportReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(overflowBackup)
        };
        overflowImportReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var overflowImportResp = await ownerClient.SendAsync(overflowImportReq);
        overflowImportResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
