using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Api.Controllers;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.FinanceOps.Expenses.CreateExpense;
using Muhaasib.Application.FinanceOps.Expenses.GetExpenses;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Purchasing.GetPurchases;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Suppliers.GetSupplierPayable;
using Muhaasib.Application.Suppliers.GetSupplierTransactions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Approvals;

[Collection("postgres")]
public class ApprovalThresholdsAndPurchaseClassificationIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _workerId = Guid.NewGuid();
    private readonly Guid _otherWorkerId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _supplierId = Guid.NewGuid();
    private Guid _productId;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] WorkerPermissions =
    {
        PermissionCatalog.ExpensesManage,
        PermissionCatalog.PurchasesManage,
        PermissionCatalog.InventoryManage
    };

    public ApprovalThresholdsAndPurchaseClassificationIntegrationTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Approvals #26 Tenant", subdomain: "ap26-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "A26", "Main Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var product = Product.Create(_tenantId, "Mixer Grinder 750W", "Appliances", 3500m, 2000m, 18m, "85094010");
        db.Products.Add(product);
        _productId = product.Id;

        var supplier = Supplier.Create(_tenantId, "KitchenPro Wholesale", "9876543210", "Pune", "Appliances", null);
        typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(supplier, _supplierId);
        db.Suppliers.Add(supplier);

        db.ExpenseCategories.Add(ExpenseCategory.Create(_tenantId, "Utilities", DateTimeOffset.UtcNow));
        db.ExpenseCategories.Add(ExpenseCategory.Create(_tenantId, "Miscellaneous", DateTimeOffset.UtcNow));

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        db.Roles.Add(ownerRole);
        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));

        var workerRole = Role.Create(_tenantId, "Worker", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.Add(workerRole);
        foreach (var perm in WorkerPermissions)
            db.RolePermissions.Add(RolePermission.Create(_workerRoleId, perm));

        var owner = User.Create(_tenantId, "owner26@test.com", passwordHash, "Owner TwentySix");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker = User.Create(_tenantId, "worker26@test.com", passwordHash, "Worker One");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerId);
        var otherWorker = User.Create(_tenantId, "worker26b@test.com", passwordHash, "Worker Two");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(otherWorker, _otherWorkerId);
        db.Users.AddRange(owner, worker, otherWorker);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerId, _branchId, isDefault: true),
            UserBranch.Create(_workerId, _branchId, isDefault: true),
            UserBranch.Create(_otherWorkerId, _branchId, isDefault: true));

        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantId, "owner-dev", "Owner Phone", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, "worker-dev", "Worker Phone", DevicePlatform.Android, _workerId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, "other-worker-dev", "Other Worker Phone", DevicePlatform.Android, _otherWorkerId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES " +
            "(@oId, @oRole, NULL), (@wId, @wRole, @bId), (@owId, @wRole, @bId);", conn);
        cmd.Parameters.AddWithValue("oId", _ownerId);
        cmd.Parameters.AddWithValue("oRole", _ownerRoleId);
        cmd.Parameters.AddWithValue("wId", _workerId);
        cmd.Parameters.AddWithValue("owId", _otherWorkerId);
        cmd.Parameters.AddWithValue("wRole", _workerRoleId);
        cmd.Parameters.AddWithValue("bId", _branchId);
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
            "DELETE FROM credit_note_items WHERE tenant_id = @tId; " +
            "DELETE FROM credit_notes WHERE tenant_id = @tId; " +
            "DELETE FROM sales WHERE tenant_id = @tId; " +
            "DELETE FROM expenses WHERE tenant_id = @tId; " +
            "DELETE FROM expense_categories WHERE tenant_id = @tId; " +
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
            "DELETE FROM approval_thresholds WHERE tenant_id = @tId; " +
            "DELETE FROM approval_requests WHERE tenant_id = @tId; " +
            "DELETE FROM user_role_assignments WHERE user_id IN (@oId, @wId, @owId); " +
            "DELETE FROM user_branches WHERE user_id IN (@oId, @wId, @owId); " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE tenant_id = @tId; " +
            "DELETE FROM role_permissions WHERE role_id IN (@oRole, @wRole); " +
            "DELETE FROM roles WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE tenant_id = @tId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("bId", _branchId);
        cmd.Parameters.AddWithValue("oId", _ownerId);
        cmd.Parameters.AddWithValue("wId", _workerId);
        cmd.Parameters.AddWithValue("owId", _otherWorkerId);
        cmd.Parameters.AddWithValue("oRole", _ownerRoleId);
        cmd.Parameters.AddWithValue("wRole", _workerRoleId);
        await cmd.ExecuteNonQueryAsync();

        _factory.Dispose();
    }

    private HttpClient CreateClient(Guid userId, bool isOwner, string deviceId)
    {
        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var perms = isOwner ? PermissionCatalog.All.ToArray() : WorkerPermissions;
        var (token, _) = jwtService.IssueAccessToken(
            userId, _tenantId, allBranches: true, new[] { _branchId }, perms,
            tokenVersion: 1, isOwner: isOwner, deviceId: deviceId);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add(BranchContextMiddleware.HeaderName, _branchId.ToString());
        client.DefaultRequestHeaders.Add("X-Device-Id", deviceId);
        return client;
    }

    private async Task<string> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("code", out var codeEl)
            ? codeEl.GetString() ?? string.Empty
            : string.Empty;
    }

    [Fact]
    public async Task ExpenseThreshold_BlocksAboveLimit_EnforcesSelfApprovalAndReplay_SupportsPerWorkerOverride()
    {
        var owner = CreateClient(_ownerId, true, "owner-dev");
        var worker = CreateClient(_workerId, false, "worker-dev");
        var otherWorker = CreateClient(_otherWorkerId, false, "other-worker-dev");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Non-owner cannot configure thresholds
        var denied = await worker.PutAsJsonAsync("/api/approvals/thresholds",
            new SetApprovalThresholdBody(ApprovalOperationTypes.ExpenseThreshold, 500m));
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner sets global expense threshold = 500, and per-worker override for otherWorker = 1000
        (await owner.PutAsJsonAsync("/api/approvals/thresholds",
            new SetApprovalThresholdBody(ApprovalOperationTypes.ExpenseThreshold, 500m)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.PutAsJsonAsync("/api/approvals/thresholds",
            new SetApprovalThresholdBody(ApprovalOperationTypes.ExpenseThreshold, 1000m, _otherWorkerId)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Worker can post expense at exact threshold (500)
        var okWithin = await worker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Paper towels", 500m, "Miscellaneous", today, PaymentMode: ExpensePaymentMode.Cash));
        okWithin.StatusCode.Should().Be(HttpStatusCode.OK);

        // Other worker can post 900 under their per-worker override (1000)
        var okOverride = await otherWorker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Display stand", 900m, "Miscellaneous", today, PaymentMode: ExpensePaymentMode.Cash));
        okOverride.StatusCode.Should().Be(HttpStatusCode.OK);

        // Worker above global threshold (750 > 500) is blocked without posting
        var blocked = await worker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Electrician repair", 750m, "Utilities", today, PaymentMode: ExpensePaymentMode.Cash));
        blocked.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(blocked)).Should().Be("expense_approval_required");

        // Owner bypasses threshold directly
        var ownerDirect = await owner.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Owner urgent repair", 2500m, "Utilities", today, PaymentMode: ExpensePaymentMode.BankTransfer));
        ownerDirect.StatusCode.Should().Be(HttpStatusCode.OK);

        // Worker submits ExpenseThreshold approval request
        var reqResp = await worker.PostAsJsonAsync("/api/approvals",
            new CreateApprovalBody(
                ApprovalOperationTypes.ExpenseThreshold,
                "Expense",
                BranchId: _branchId,
                RequestedValue: 750m,
                BaselineValue: 500m,
                RequestReason: "AC repair quote"));
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var approval = await reqResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        approval.Should().NotBeNull();

        // Worker cannot self-approve (denied by owner guard and domain guard)
        var selfApprove = await worker.PostAsJsonAsync($"/api/approvals/{approval!.Id}/approve",
            new DecideApprovalBody("self ok"));
        selfApprove.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Verify domain rejects self-approval even when requester is owner
        var ownerSelfReq = await owner.PostAsJsonAsync("/api/approvals",
            new CreateApprovalBody(
                ApprovalOperationTypes.ExpenseThreshold,
                "Expense",
                BranchId: _branchId,
                RequestedValue: 900m,
                RequestReason: "Owner self-test"));
        var ownerSelfApproval = await ownerSelfReq.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        var ownerSelfApprove = await owner.PostAsJsonAsync($"/api/approvals/{ownerSelfApproval!.Id}/approve",
            new DecideApprovalBody("self ok"));
        ownerSelfApprove.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(ownerSelfApprove)).Should().Be("self_approval_not_allowed");

        // Owner approves worker's request
        var approveResp = await owner.PostAsJsonAsync($"/api/approvals/{approval.Id}/approve",
            new DecideApprovalBody("Approved for AC repair"));
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await approveResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        approved!.Decision.Should().Be(ApprovalDecision.Approved);
        approved.RequesterUserId.Should().Be(_workerId);
        approved.ApproverUserId.Should().Be(_ownerId);
        approved.DecisionComment.Should().Be("Approved for AC repair");

        // Worker cannot use approved request for an amount exceeding RequestedValue (800 > 750)
        var overApproved = await worker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Electrician repair", 800m, "Utilities", today,
                PaymentMode: ExpensePaymentMode.Cash, ApprovalRequestId: approval.Id));
        overApproved.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(overApproved)).Should().Be("expense_approval_required");

        // Rejected approval request retains reason and still blocks posting
        var rejectedReqResp = await worker.PostAsJsonAsync("/api/approvals",
            new CreateApprovalBody(
                ApprovalOperationTypes.ExpenseThreshold,
                "Expense",
                BranchId: _branchId,
                RequestedValue: 750m,
                BaselineValue: 500m,
                RequestReason: "Unverified quote"));
        var rejectedReq = await rejectedReqResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        var rejectResp = await owner.PostAsJsonAsync($"/api/approvals/{rejectedReq!.Id}/reject",
            new DecideApprovalBody("Need written invoice first"));
        rejectResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rejected = await rejectResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        rejected!.Decision.Should().Be(ApprovalDecision.Rejected);
        rejected.DecisionComment.Should().Be("Need written invoice first");
        rejected.ApproverUserId.Should().Be(_ownerId);

        var usingRejected = await worker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Blocked rejected", 750m, "Utilities", today,
                PaymentMode: ExpensePaymentMode.Cash, ApprovalRequestId: rejected.Id));
        usingRejected.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(usingRejected)).Should().Be("expense_approval_required");

        // Worker posts expense with approved request ID using 749.999m -> rounded consistently to 750.00 in both DB and audit
        var postedResp = await worker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Electrician repair", 749.999m, "Utilities", today,
                PaymentMode: ExpensePaymentMode.Cash, ApprovalRequestId: approval.Id));
        postedResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Replay of the same approval request is rejected with 409 Conflict
        var replayResp = await worker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Electrician repair dup", 750m, "Utilities", today,
                PaymentMode: ExpensePaymentMode.Cash, ApprovalRequestId: approval.Id));
        replayResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadErrorCodeAsync(replayResp)).Should().Be("expense_approval_already_used");

        // Verify expense list exposes approval linkage & audit row recorded with rounded amount matching DB
        var listResp = await owner.GetFromJsonAsync<PagedResult<ExpenseDto>>($"/api/expenses?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}", JsonOpts);
        listResp!.Items.Should().Contain(e => e.Description == "Electrician repair" && e.ApprovalRequestId == approval.Id && e.Amount == 750.00m);

        await using (var auditConn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await auditConn.OpenAsync();
            await using var auditCmd = new NpgsqlCommand(
                "SELECT (changes->>'Amount')::numeric FROM audit_log WHERE tenant_id = @tId AND action = 'expense.threshold_approval_used';",
                auditConn);
            auditCmd.Parameters.AddWithValue("tId", _tenantId);
            var auditedAmount = (decimal)(await auditCmd.ExecuteScalarAsync())!;
            auditedAmount.Should().Be(750.00m);
        }

        // Deleting per-worker override reverts otherWorker to global threshold (500)
        (await owner.DeleteAsync($"/api/approvals/thresholds?operationType={ApprovalOperationTypes.ExpenseThreshold}&workerUserId={_otherWorkerId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var revertedBlocked = await otherWorker.PostAsJsonAsync("/api/expenses",
            new CreateExpenseCommand("Over global now", 600m, "Miscellaneous", today, PaymentMode: ExpensePaymentMode.Cash));
        revertedBlocked.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(revertedBlocked)).Should().Be("expense_approval_required");
    }

    [Fact]
    public async Task SupplierPaymentThreshold_GatesStandaloneAndStockInUpfrontPayments_PreventsCrossTableReplay()
    {
        var owner = CreateClient(_ownerId, true, "owner-dev");
        var worker = CreateClient(_workerId, false, "worker-dev");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Configure supplier payment threshold = 1000
        (await owner.PutAsJsonAsync("/api/approvals/thresholds",
            new SetApprovalThresholdBody(ApprovalOperationTypes.SupplierPaymentThreshold, 1000m)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Credit purchase (AmountPaid = 0) succeeds for worker without approval
        var creditStockIn = await worker.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 2, 2000m, _supplierId, null, null, null, today, "INV-CR-1", null,
            AmountPaid: 0m, PaymentMode: SupplierPaymentMode.Credit));
        creditStockIn.StatusCode.Should().Be(HttpStatusCode.OK);

        // StockIn upfront payment above threshold (1500 > 1000) is blocked WITHOUT changing stock or supplier payable
        var blockedStockIn = await worker.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 2000m, _supplierId, null, null, null, today, "INV-UP-1", null,
            AmountPaid: 1500m, PaymentMode: SupplierPaymentMode.UPI));
        blockedStockIn.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(blockedStockIn)).Should().Be("supplier_payment_approval_required");

        // Confirm payable is still only 4000 (credit purchase only)
        var payableBefore = await owner.GetFromJsonAsync<SupplierPayableDto>($"/api/suppliers/{_supplierId}/payable", JsonOpts);
        payableBefore!.Balance.Should().Be(4000m);

        // Request & approve SupplierPaymentThreshold using N-format supplier GUID (must match D-format SupplierId)
        var stockInApprovalResp = await worker.PostAsJsonAsync("/api/approvals",
            new CreateApprovalBody(
                ApprovalOperationTypes.SupplierPaymentThreshold,
                "Supplier",
                _supplierId.ToString("N"),
                _branchId,
                RequestedValue: 1500m,
                BaselineValue: 1000m,
                RequestReason: "Upfront deposit for delivery"));
        var stockInApproval = await stockInApprovalResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        (await owner.PostAsJsonAsync($"/api/approvals/{stockInApproval!.Id}/approve",
            new DecideApprovalBody("Verified UPI transfer")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // StockIn with approved ID succeeds
        var approvedStockIn = await worker.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 2000m, _supplierId, null, null, null, today, "INV-UP-1", null,
            AmountPaid: 1500m, PaymentMode: SupplierPaymentMode.UPI,
            SupplierPaymentApprovalRequestId: stockInApproval.Id));
        approvedStockIn.StatusCode.Should().Be(HttpStatusCode.OK);
        var stockInResult = await approvedStockIn.Content.ReadFromJsonAsync<StockInResult>(JsonOpts);
        stockInResult!.SupplierPaymentApprovalRequestId.Should().Be(stockInApproval.Id);
        stockInResult.DocumentClassification.Should().Be(PurchaseDocumentClassification.Invoiced);

        // Cross-table replay via standalone RecordSupplierTransaction is rejected with 409
        var crossReplay = await worker.PostAsJsonAsync($"/api/suppliers/{_supplierId}/transactions",
            new RecordSupplierTransactionBody(SupplierTransactionType.Payment, 1500m, SupplierPaymentMode.UPI,
                "REF-DUP", today, ApprovalRequestId: stockInApproval.Id));
        crossReplay.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadErrorCodeAsync(crossReplay)).Should().Be("supplier_payment_approval_already_used");

        // Standalone payment above threshold blocked without approval
        var blockedStandalone = await worker.PostAsJsonAsync($"/api/suppliers/{_supplierId}/transactions",
            new RecordSupplierTransactionBody(SupplierTransactionType.Payment, 1200m, SupplierPaymentMode.BankTransfer,
                "REF-1200", today));
        blockedStandalone.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(blockedStandalone)).Should().Be("supplier_payment_approval_required");

        // Approve & post standalone payment
        var standaloneReq = await worker.PostAsJsonAsync("/api/approvals",
            new CreateApprovalBody(
                ApprovalOperationTypes.SupplierPaymentThreshold,
                "Supplier",
                _supplierId.ToString(),
                _branchId,
                RequestedValue: 1200m,
                RequestReason: "Settle overdue bill"));
        var standaloneApproval = await standaloneReq.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        (await owner.PostAsJsonAsync($"/api/approvals/{standaloneApproval!.Id}/approve",
            new DecideApprovalBody("OK to settle")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var okStandalone = await worker.PostAsJsonAsync($"/api/suppliers/{_supplierId}/transactions",
            new RecordSupplierTransactionBody(SupplierTransactionType.Payment, 1200m, SupplierPaymentMode.BankTransfer,
                "REF-1200", today, ApprovalRequestId: standaloneApproval.Id));
        okStandalone.StatusCode.Should().Be(HttpStatusCode.OK);

        // Supplier transactions history exposes ApprovalRequestId
        var txns = await owner.GetFromJsonAsync<PagedResult<SupplierTransactionDto>>(
            $"/api/suppliers/{_supplierId}/transactions", JsonOpts);
        txns!.Items.Should().Contain(t => t.ReferenceNo == "REF-1200" && t.ApprovalRequestId == standaloneApproval.Id);
        txns.Items.Should().Contain(t => t.ReferenceNo == "INV-UP-1" && t.Type == SupplierTransactionType.Payment && t.ApprovalRequestId == stockInApproval.Id);

        // Anonymous-supplier StockIn upfront payment (SupplierId = null) is also gated
        var blockedAnon = await worker.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 1500m, null, "Walk-in Vendor", null, null, today, null, null,
            AmountPaid: 1500m, PaymentMode: SupplierPaymentMode.Cash));
        blockedAnon.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadErrorCodeAsync(blockedAnon)).Should().Be("supplier_payment_approval_required");

        var anonReq = await worker.PostAsJsonAsync("/api/approvals",
            new CreateApprovalBody(
                ApprovalOperationTypes.SupplierPaymentThreshold,
                "Supplier",
                EntityId: null,
                BranchId: _branchId,
                RequestedValue: 1500m,
                RequestReason: "Cash vendor purchase"));
        var anonApproval = await anonReq.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts);
        (await owner.PostAsJsonAsync($"/api/approvals/{anonApproval!.Id}/approve",
            new DecideApprovalBody("Cash approved")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var okAnon = await worker.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 1500m, null, "Walk-in Vendor", null, null, today, null, null,
            AmountPaid: 1500m, PaymentMode: SupplierPaymentMode.Cash,
            SupplierPaymentApprovalRequestId: anonApproval.Id));
        okAnon.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PurchaseClassification_UnbilledReviewList_ReclassifyWithAudit_AndBackupRoundtrip()
    {
        var owner = CreateClient(_ownerId, true, "owner-dev");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Create unbilled purchase (no invoice no) and NO_FORMAL_INVOICE alias purchase
        var unbilledResp = await owner.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 2, 1800m, _supplierId, null, null, null, today, null, null));
        unbilledResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var unbilled = await unbilledResp.Content.ReadFromJsonAsync<StockInResult>(JsonOpts);
        unbilled!.DocumentClassification.Should().Be(PurchaseDocumentClassification.Unbilled);

        var aliasResp = await owner.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 1800m, _supplierId, null, null, null, today, null, null,
            DocumentClassification: PurchaseDocumentClassification.NoFormalInvoiceAlias));
        aliasResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var aliasResult = await aliasResp.Content.ReadFromJsonAsync<StockInResult>(JsonOpts);
        aliasResult!.DocumentClassification.Should().Be(PurchaseDocumentClassification.Unbilled);

        // Explicit INVOICED without invoice number is rejected
        var invalidInvoiced = await owner.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 1800m, _supplierId, null, null, null, today, null, null,
            DocumentClassification: PurchaseDocumentClassification.Invoiced));
        invalidInvoiced.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Create invoiced purchase
        var invoicedResp = await owner.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 1800m, _supplierId, null, null, null, today, "TAX-900", null));
        invoicedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var invoiced = await invoicedResp.Content.ReadFromJsonAsync<StockInResult>(JsonOpts);
        invoiced!.DocumentClassification.Should().Be(PurchaseDocumentClassification.Invoiced);

        // Review list endpoints return only UNBILLED purchases
        var reviewList = await owner.GetFromJsonAsync<PagedResult<PurchaseDto>>("/api/purchases/unbilled", JsonOpts);
        reviewList!.Items.Select(p => p.Id).Should().Contain(new[] { unbilled.PurchaseId, aliasResult.PurchaseId });
        reviewList.Items.Select(p => p.Id).Should().NotContain(invoiced.PurchaseId);

        var filteredList = await owner.GetFromJsonAsync<PagedResult<PurchaseDto>>("/api/purchases?documentClassification=NO_FORMAL_INVOICE", JsonOpts);
        filteredList!.Items.Select(p => p.Id).Should().Contain(unbilled.PurchaseId);

        // Missing invoice number or reason on reclassification is rejected
        var missingInvoice = await owner.PostAsJsonAsync($"/api/purchases/{unbilled.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("  ", "Received invoice"));
        missingInvoice.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var missingReason = await owner.PostAsJsonAsync($"/api/purchases/{unbilled.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("TAX-901", "  "));
        missingReason.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var nulInvoice = await owner.PostAsJsonAsync($"/api/purchases/{unbilled.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("INV\0X", "Received invoice"));
        nulInvoice.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var nulReason = await owner.PostAsJsonAsync($"/api/purchases/{unbilled.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("TAX-901", "received\0invoice"));
        nulReason.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Reclassify UNBILLED -> INVOICED with audit trail
        var reclassifyResp = await owner.PostAsJsonAsync($"/api/purchases/{unbilled.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("TAX-901", "Physical tax invoice received from courier"));
        reclassifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reclassified = await reclassifyResp.Content.ReadFromJsonAsync<PurchaseDto>(JsonOpts);
        reclassified!.DocumentClassification.Should().Be(PurchaseDocumentClassification.Invoiced);
        reclassified.SupplierInvoiceNo.Should().Be("TAX-901");
        reclassified.ReclassifiedByUserId.Should().Be(_ownerId);
        reclassified.ReclassificationReason.Should().Be("Physical tax invoice received from courier");
        reclassified.TotalAmount.Should().Be(3600m);

        // Reclassifying again is rejected with 409 Conflict
        var dupReclassify = await owner.PostAsJsonAsync($"/api/purchases/{unbilled.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("TAX-902", "Duplicate attempt"));
        dupReclassify.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadErrorCodeAsync(dupReclassify)).Should().Be("purchase_already_invoiced");

        // Reclassified purchase leaves the unbilled review list
        var reviewAfter = await owner.GetFromJsonAsync<PagedResult<PurchaseDto>>("/api/purchases/unbilled", JsonOpts);
        reviewAfter!.Items.Select(p => p.Id).Should().NotContain(unbilled.PurchaseId);
        reviewAfter.Items.Select(p => p.Id).Should().Contain(aliasResult.PurchaseId);

        // Configure a threshold and verify export -> import roundtrip preserves thresholds and classification audit
        (await owner.PutAsJsonAsync("/api/approvals/thresholds",
            new SetApprovalThresholdBody(ApprovalOperationTypes.ExpenseThreshold, 1234.50m)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var exportResp = await owner.PostAsync("/api/tenant/export", null);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts);
        backup.Should().NotBeNull();
        backup!.ApprovalThresholds.Should().NotBeNullOrEmpty();

        using var importReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backup)
        };
        importReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var importResp = await owner.SendAsync(importReq);
        var importBody = await importResp.Content.ReadAsStringAsync();
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, importBody);
        var importResult = JsonSerializer.Deserialize<ImportResultDto>(importBody, JsonOpts);
        importResult!.Success.Should().BeTrue(importResult.ErrorMessage);

        var thresholdsAfter = await owner.GetFromJsonAsync<IReadOnlyList<ApprovalThresholdDto>>("/api/approvals/thresholds", JsonOpts);
        thresholdsAfter.Should().Contain(t => t.OperationType == ApprovalOperationTypes.ExpenseThreshold && t.ThresholdAmount == 1234.50m);

        var purchasesAfter = await owner.GetFromJsonAsync<PagedResult<PurchaseDto>>("/api/purchases?documentClassification=INVOICED", JsonOpts);
        purchasesAfter!.Items.Should().Contain(p =>
            p.Id == unbilled.PurchaseId
            && p.SupplierInvoiceNo == "TAX-901"
            && p.ReclassifiedByUserId == _ownerId
            && p.ReclassificationReason == "Physical tax invoice received from courier");

        // Null threshold row in backup JSON must return 400 validation error, never 500
        var nullRowBackup = backup with { ApprovalThresholds = new object?[] { null }! };
        using var nullRowImportReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(nullRowBackup)
        };
        nullRowImportReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var nullRowImportResp = await owner.SendAsync(nullRowImportReq);
        nullRowImportResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await nullRowImportResp.Content.ReadAsStringAsync()).Should().Contain("invalid_approval_threshold");

        // Overlong ReclassificationReason (501 chars) in backup JSON must fail pre-delete with 400, never 500
        var purchaseListForReason = JsonSerializer.Deserialize<List<BackupPurchaseDto>>(
            JsonSerializer.Serialize(backup.Purchases, JsonOpts), JsonOpts)!;
        var overlongPurchases = purchaseListForReason
            .Select(p => p.Id == unbilled.PurchaseId
                ? p with { ReclassificationReason = new string('R', 501) }
                : p)
            .Cast<object>()
            .ToArray();
        var overlongBackup = backup with { Purchases = overlongPurchases };
        using var overlongImportReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(overlongBackup)
        };
        overlongImportReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var overlongImportResp = await owner.SendAsync(overlongImportReq);
        overlongImportResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await overlongImportResp.Content.ReadAsStringAsync()).Should().Contain("invalid_reclassification_reason");
    }

    [Fact]
    public async Task ReclassifyPurchaseDocument_DeniesCrossBranchPermissionEscalation()
    {
        var owner = CreateClient(_ownerId, true, "owner-dev");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var branchBId = Guid.NewGuid();

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var branchB = Branch.Create(_tenantId, "B26", "Other Shop");
            typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, branchBId);
            db.Branches.Add(branchB);
            await db.SaveChangesAsync();
        }

        // Create unbilled purchase in Branch B as owner
        var ownerBranchB = CreateClient(_ownerId, true, "owner-dev");
        ownerBranchB.DefaultRequestHeaders.Remove(BranchContextMiddleware.HeaderName);
        ownerBranchB.DefaultRequestHeaders.Add(BranchContextMiddleware.HeaderName, branchBId.ToString());
        var stockResp = await ownerBranchB.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 1800m, _supplierId, null, null, null, today, null, null));
        stockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var purchaseB = (await stockResp.Content.ReadFromJsonAsync<StockInResult>(JsonOpts))!;

        // Worker has purchases:manage only on _branchId (Branch A), NOT Branch B — sending X-Branch-Id: Branch A must fail!
        var workerOnBranchA = CreateClient(_workerId, false, "worker-dev");
        var bypassResp = await workerOnBranchA.PostAsJsonAsync(
            $"/api/purchases/{purchaseB.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("TAX-B1", "Attempted cross-branch reclassification"));
        bypassResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner can still reclassify Branch B purchase cleanly
        var ownerOk = await ownerBranchB.PostAsJsonAsync(
            $"/api/purchases/{purchaseB.PurchaseId}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("TAX-B1", "Owner verified invoice"));
        ownerOk.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BackupRoundtrip_WithConvertedEstimateAndApprovalLinkedUpfrontPurchase_Succeeds()
    {
        var owner = CreateClient(_ownerId, true, "owner-dev");
        var worker = CreateClient(_workerId, false, "worker-dev");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        (await owner.PutAsJsonAsync("/api/approvals/thresholds",
            new SetApprovalThresholdBody(ApprovalOperationTypes.SupplierPaymentThreshold, 1000m)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reqResp = await worker.PostAsJsonAsync("/api/approvals",
            new CreateApprovalBody(
                ApprovalOperationTypes.SupplierPaymentThreshold,
                "Supplier",
                _supplierId.ToString(),
                _branchId,
                RequestedValue: 2000m,
                BaselineValue: 1000m,
                RequestReason: "Upfront purchase before restore"));
        var approval = (await reqResp.Content.ReadFromJsonAsync<ApprovalRequestDto>(JsonOpts))!;
        (await owner.PostAsJsonAsync($"/api/approvals/{approval.Id}/approve",
            new DecideApprovalBody("Approved")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var stockResp = await worker.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _productId, 1, 2000m, _supplierId, null, null, null, today, "INV-EST-1", null,
            AmountPaid: 1500m, PaymentMode: SupplierPaymentMode.UPI,
            SupplierPaymentApprovalRequestId: approval.Id));
        stockResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Seed a converted estimate -> tax invoice pair directly so import triggers the intermediate sale flush
        var estimateId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        await using (var db = new MuhaasibDbContext(
            new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options,
            new NullAccessScope()))
        {
            var estimate = Sale.Rehydrate(
                estimateId, _tenantId, _branchId, "A26/E/2627/000001", InvoiceType.Estimate, DateTimeOffset.UtcNow,
                null, "Walk-in", null, 100m, 9m, 9m, 118m, 0m, 0m, SaleStatus.Active, null,
                null, null, null, null, null, _ownerId, DateTimeOffset.UtcNow,
                convertedFromEstimateId: null, linkedTaxInvoiceId: null);
            var taxInvoice = Sale.Rehydrate(
                invoiceId, _tenantId, _branchId, "A26/2627/000001", InvoiceType.TaxInvoice, DateTimeOffset.UtcNow,
                null, "Walk-in", null, 100m, 9m, 9m, 118m, 0m, 118m, SaleStatus.Active, "Cash",
                null, null, null, null, null, _ownerId, DateTimeOffset.UtcNow,
                convertedFromEstimateId: estimateId, linkedTaxInvoiceId: null);
            db.Sales.Add(estimate);
            await db.SaveChangesAsync();
            db.Sales.Add(taxInvoice);
            await db.SaveChangesAsync();
            estimate.MarkConvertedToTaxInvoice(invoiceId);
            await db.SaveChangesAsync();
        }

        var exportResp = await owner.PostAsync("/api/tenant/export", null);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = (await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts))!;

        using var importReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backup)
        };
        importReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var importResp = await owner.SendAsync(importReq);
        var importBody = await importResp.Content.ReadAsStringAsync();
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, importBody);
        var importResult = JsonSerializer.Deserialize<ImportResultDto>(importBody, JsonOpts);
        importResult!.Success.Should().BeTrue(importResult.ErrorMessage);
    }
}
