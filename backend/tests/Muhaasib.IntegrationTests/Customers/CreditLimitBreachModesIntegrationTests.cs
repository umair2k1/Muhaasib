using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;
using Muhaasib.Application.Customers.Crud.GetCustomerById;
using Muhaasib.Application.Customers.GetCreditBalance;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.ExchangeSale;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Provisioning;
using Npgsql;

namespace Muhaasib.IntegrationTests.Customers;

[Collection("postgres")]
public class CreditLimitBreachModesIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private Guid _branchId;
    private Guid _ownerId;
    private Guid _workerId;
    private Guid _otherWorkerId;
    private Guid _workerRoleId;
    private Guid _overrideRoleId;
    private Guid _productId;

    private string _ownerPassword = default!;
    private const string OwnerEmail = "owner@creditmodes.example";
    private const string WorkerEmail = "worker@creditmodes.example";
    private const string OtherWorkerEmail = "other@creditmodes.example";
    private const string SharedPassword = "StrongPassword123!";
    private const string OwnerDeviceId = "web-owner-creditmodes";
    private const string WorkerDeviceId = "android-worker-creditmodes";
    private const string OtherWorkerDeviceId = "android-other-creditmodes";

    public CreditLimitBreachModesIntegrationTests(PostgresTestFixture fixture)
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
            Name: "Credit Modes Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "cmode-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Owner Credit",
            BranchCode: "CM1",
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

        var overrideRole = Role.Create(_tenantId, "CreditOverrideWorker", isOwner: false);
        db.Roles.Add(overrideRole);
        db.RolePermissions.Add(RolePermission.Create(overrideRole.Id, PermissionCatalog.PosCheckout));
        db.RolePermissions.Add(RolePermission.Create(overrideRole.Id, PermissionCatalog.SalesRefund));
        db.RolePermissions.Add(RolePermission.Create(overrideRole.Id, PermissionCatalog.SalesCreditOverride));
        await db.SaveChangesAsync();
        _overrideRoleId = overrideRole.Id;

        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        _workerId = await CreateUserAsync(ownerToken, WorkerEmail, "Shop Worker", _overrideRoleId);
        _otherWorkerId = await CreateUserAsync(ownerToken, OtherWorkerEmail, "Other Worker", _workerRoleId);

        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantId, WorkerDeviceId, "Worker POS", DevicePlatform.Android, _workerId, DateTimeOffset.UtcNow));
        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantId, OtherWorkerDeviceId, "Other POS", DevicePlatform.Android, _otherWorkerId, DateTimeOffset.UtcNow));

        var product = Product.Create(
            _tenantId, "Mixer Grinder 750W", "Appliances",
            sellPrice: 1000m, purchasePrice: 600m, gstRate: 18m, hsnCode: "8509");
        db.Products.Add(product);
        _productId = product.Id;

        var inv = BranchInventory.Create(_tenantId, _branchId, _productId);
        inv.IncreaseStock(200, 600m);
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
                DELETE FROM credit_note_items WHERE tenant_id = @tid;
                DELETE FROM credit_notes WHERE tenant_id = @tid;
                DELETE FROM sale_exchange_items WHERE tenant_id = @tid;
                DELETE FROM sale_exchanges WHERE tenant_id = @tid;
                SELECT public.delete_tenant_data_for_restore(@tid);
                DELETE FROM tenants WHERE id = @tid;", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task GlobalPolicy_And_CustomerOverride_Persist_Validate_Preserve_Clear_And_Audit()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        // Spec default is REQUIRE_OWNER_APPROVAL when unset
        var initialRes = await SendAsync(HttpMethod.Get, "/api/settings/credit-limit-policy", workerToken, WorkerDeviceId);
        initialRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialPolicy = await initialRes.Content.ReadFromJsonAsync<CreditLimitPolicyDto>();
        initialPolicy!.DefaultBreachMode.Should().Be(CreditLimitBreachMode.RequireOwnerApproval);
        initialPolicy.AllowedModes.Should().BeEquivalentTo(CreditLimitBreachMode.Ordered);

        // Worker cannot change global policy
        var forbiddenRes = await SendAsync(
            HttpMethod.Put, "/api/settings/credit-limit-policy", workerToken, WorkerDeviceId,
            new { defaultBreachMode = "WARN_ONLY" });
        forbiddenRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Invalid mode rejected with 422
        var invalidRes = await SendAsync(
            HttpMethod.Put, "/api/settings/credit-limit-policy", ownerToken, OwnerDeviceId,
            new { defaultBreachMode = "ALLOW_ALL" });
        invalidRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await invalidRes.Content.ReadAsStringAsync()).Should().Contain("invalid_credit_limit_breach_mode");

        // Owner sets global policy to WARN_ONLY (case-insensitive normalized)
        var setRes = await SendAsync(
            HttpMethod.Put, "/api/settings/credit-limit-policy", ownerToken, OwnerDeviceId,
            new { defaultBreachMode = " warn_only " });
        setRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedPolicy = await setRes.Content.ReadFromJsonAsync<CreditLimitPolicyDto>();
        updatedPolicy!.DefaultBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);

        // Generic PATCH endpoint rejects branch-scoped and invalid payloads
        var branchPatchRes = await SendAsync(
            HttpMethod.Patch, $"/api/settings/credit_limit_policy?branchId={_branchId}", ownerToken, OwnerDeviceId,
            new { defaultBreachMode = "HARD_BLOCK" });
        branchPatchRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await branchPatchRes.Content.ReadAsStringAsync()).Should().Contain("invalid_credit_limit_policy");

        var invalidPatchRes = await SendAsync(
            HttpMethod.Patch, "/api/settings/credit_limit_policy", ownerToken, OwnerDeviceId,
            new { defaultBreachMode = "NOPE" });
        invalidPatchRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await invalidPatchRes.Content.ReadAsStringAsync()).Should().Contain("invalid_credit_limit_breach_mode");

        var missingPropPatchRes = await SendAsync(
            HttpMethod.Patch, "/api/settings/credit_limit_policy", ownerToken, OwnerDeviceId,
            new { other = "HARD_BLOCK" });
        missingPropPatchRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Generic PATCH accepts valid payload and normalizes
        var validPatchRes = await SendAsync(
            HttpMethod.Patch, "/api/settings/credit_limit_policy", ownerToken, OwnerDeviceId,
            new { defaultBreachMode = "hard_block" });
        validPatchRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Create customer, verify inherits global HARD_BLOCK
        var customerId = await CreateCustomerAsync(ownerToken, "Policy Customer");
        var detail0 = await GetCustomerDetailAsync(ownerToken, customerId);
        detail0.CreditLimitBreachMode.Should().BeNull();
        detail0.EffectiveCreditLimitBreachMode.Should().Be(CreditLimitBreachMode.HardBlock);

        // Set invalid override -> 422
        var badOverrideRes = await SendAsync(
            HttpMethod.Patch, $"/api/customers/{customerId}/credit-limit", ownerToken, OwnerDeviceId,
            new { creditLimit = 5000m, creditLimitBreachMode = "INVALID" });
        badOverrideRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await badOverrideRes.Content.ReadAsStringAsync()).Should().Contain("invalid_credit_limit_breach_mode");

        // Set limit + override to WARN_ONLY
        var setCustRes = await SendAsync(
            HttpMethod.Patch, $"/api/customers/{customerId}/credit-limit", ownerToken, OwnerDeviceId,
            new { creditLimit = 5000m, creditLimitBreachMode = " warn_only " });
        setCustRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Update limit only (omitted breach mode) -> preserves WARN_ONLY override!
        var preserveRes = await SendAsync(
            HttpMethod.Patch, $"/api/customers/{customerId}/credit-limit", ownerToken, OwnerDeviceId,
            new { creditLimit = 6000m });
        preserveRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var detail1 = await GetCustomerDetailAsync(ownerToken, customerId);
        detail1.CreditLimit.Should().Be(6000m);
        detail1.CreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);
        detail1.EffectiveCreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);

        var balanceDto = await SendGetAsync<CreditBalanceDto>($"/api/customers/{customerId}/credit-balance", ownerToken, OwnerDeviceId);
        balanceDto.CreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);
        balanceDto.EffectiveCreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);

        var summaryDto = await SendGetAsync<CustomerBalanceSummaryDto>($"/api/customers/{customerId}/balance-summary", ownerToken, OwnerDeviceId);
        summaryDto.CreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);
        summaryDto.EffectiveCreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);

        // Clear override with whitespace -> inherits global HARD_BLOCK again
        var clearRes = await SendAsync(
            HttpMethod.Patch, $"/api/customers/{customerId}/credit-limit", ownerToken, OwnerDeviceId,
            new { creditLimit = 6000m, creditLimitBreachMode = "   " });
        clearRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var detail2 = await GetCustomerDetailAsync(ownerToken, customerId);
        detail2.CreditLimitBreachMode.Should().BeNull();
        detail2.EffectiveCreditLimitBreachMode.Should().Be(CreditLimitBreachMode.HardBlock);

        // Reset global back to default for isolation
        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.RequireOwnerApproval);

        // Verify audit entries persisted
        var actions = await QueryAuditActionsAsync();
        actions.Should().Contain("settings.credit_limit_policy_updated");
        actions.Should().Contain("customer.credit_limit_updated");
    }

    [Fact]
    public async Task StoredMalformedPolicyJson_FailsClosed()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"
                INSERT INTO settings (tenant_id, branch_id, key, value)
                VALUES (@tid, NULL, 'credit_limit_policy', '{""defaultBreachMode"": ""BOGUS""}'::jsonb)
                ON CONFLICT (tenant_id, branch_id_key, key)
                DO UPDATE SET value = EXCLUDED.value;", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }

        var res = await SendAsync(HttpMethod.Get, "/api/settings/credit-limit-policy", ownerToken, OwnerDeviceId);
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await res.Content.ReadAsStringAsync()).Should().Contain("invalid_credit_limit_policy");

        // Restore valid policy
        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.RequireOwnerApproval);
    }

    [Fact]
    public async Task WarnOnly_AllowsSale_ReturnsWarningWithAlreadyOverLimit_AndAudits()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.WarnOnly);
        var customerId = await CreateCustomerAsync(ownerToken, "Warn Customer");
        await SetCustomerLimitAsync(ownerToken, customerId, 1500m, null);

        // First credit sale: 2000 > 1500 (deviation = 500, alreadyOverLimit = false)
        var res1 = await CheckoutAsync(workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m);
        res1.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto1 = await res1.Content.ReadFromJsonAsync<CheckoutResult>();
        dto1!.CreditLimitWarning.Should().NotBeNull();
        dto1.CreditLimitWarning!.BreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);
        dto1.CreditLimitWarning.CreditLimit.Should().Be(1500m);
        dto1.CreditLimitWarning.ExistingBalance.Should().Be(0m);
        dto1.CreditLimitWarning.NewCreditAmount.Should().Be(2000m);
        dto1.CreditLimitWarning.ProjectedBalance.Should().Be(2000m);
        dto1.CreditLimitWarning.Deviation.Should().Be(500m);
        dto1.CreditLimitWarning.AlreadyOverLimit.Should().BeFalse();
        dto1.CreditLimitWarning.Message.Should().Contain("WARN_ONLY");

        // Second credit sale: already over limit (2000 > 1500), new credit = 1000 -> projected = 3000, deviation = 1500
        var res2 = await CheckoutAsync(workerToken, WorkerDeviceId, customerId, qty: 1, paymentAmount: 0m);
        res2.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto2 = await res2.Content.ReadFromJsonAsync<CheckoutResult>();
        dto2!.CreditLimitWarning.Should().NotBeNull();
        dto2.CreditLimitWarning!.AlreadyOverLimit.Should().BeTrue();
        dto2.CreditLimitWarning.ProjectedBalance.Should().Be(3000m);
        dto2.CreditLimitWarning.Deviation.Should().Be(1500m);

        var actions = await QueryAuditActionsAsync();
        actions.Should().Contain("sales.credit_limit_warned");

        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.RequireOwnerApproval);
    }

    [Fact]
    public async Task HardBlock_RejectsCreditEvenForOwnerAndWithApproval_AllowsFullyPaidAndPartialWithinLimit()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.WarnOnly);
        var customerId = await CreateCustomerAsync(ownerToken, "Hard Block Customer");
        await SetCustomerLimitAsync(ownerToken, customerId, 1500m, CreditLimitBreachMode.HardBlock);

        // Even with global WARN_ONLY, customer override HARD_BLOCK rejects worker
        var workerRes = await CheckoutAsync(workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m);
        workerRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var workerBody = await workerRes.Content.ReadAsStringAsync();
        workerBody.Should().Contain("credit_limit_hard_blocked");
        workerBody.Should().Contain("HARD_BLOCK");

        // Owner is also blocked on HARD_BLOCK
        var ownerRes = await CheckoutAsync(ownerToken, OwnerDeviceId, customerId, qty: 2, paymentAmount: 0m);
        ownerRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ownerRes.Content.ReadAsStringAsync()).Should().Contain("credit_limit_hard_blocked");

        // Even with an owner-approved CreditLimitBreach approval request, HARD_BLOCK rejects outright
        var approvalId = await CreateApprovalAsync(
            workerToken, WorkerDeviceId, customerId, requestedProjectedBalance: 5000m, baselineLimit: 1500m);
        await ApproveAsync(ownerToken, OwnerDeviceId, approvalId);

        var approvedRes = await CheckoutAsync(
            workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m, creditLimitApprovalRequestId: approvalId);
        approvedRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await approvedRes.Content.ReadAsStringAsync()).Should().Contain("credit_limit_hard_blocked");

        // Partial payment keeping credit portion <= 1500 succeeds (total 2000, paid 600, credit 1400 <= 1500)
        var partialRes = await CheckoutAsync(workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 600m);
        partialRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var partialDto = await partialRes.Content.ReadFromJsonAsync<CheckoutResult>();
        partialDto!.CreditLimitWarning.Should().BeNull();

        // Fully paid sale always succeeds even when credit portion would exceed remaining headroom (100 left)
        var fullPaidRes = await CheckoutAsync(workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 2000m);
        fullPaidRes.StatusCode.Should().Be(HttpStatusCode.Created);

        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.RequireOwnerApproval);
    }

    [Fact]
    public async Task RequireOwnerApproval_ValidatesApproval_RecordsAudit_PreventsReplay_AndAllowsOwnerDirect()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);
        var otherWorkerToken = await LoginAsync(OtherWorkerEmail, SharedPassword, OtherWorkerDeviceId);

        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.RequireOwnerApproval);
        var customerId = await CreateCustomerAsync(ownerToken, "Approval Customer");
        var otherCustomerId = await CreateCustomerAsync(ownerToken, "Other Customer");
        await SetCustomerLimitAsync(ownerToken, customerId, 1500m, null);

        // Worker (even with sales:credit:override role) cannot bypass without approval
        var rejectedRes = await CheckoutAsync(workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m);
        rejectedRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var rejectedBody = await rejectedRes.Content.ReadAsStringAsync();
        rejectedBody.Should().Contain("credit_limit_approval_required");
        rejectedBody.Should().Contain("REQUIRE_OWNER_APPROVAL");
        rejectedBody.Should().Contain("CreditLimitBreach");

        // Pending (not yet approved) request is rejected
        var pendingId = await CreateApprovalAsync(
            workerToken, WorkerDeviceId, customerId, requestedProjectedBalance: 2500m, baselineLimit: 1500m);
        var pendingRes = await CheckoutAsync(
            workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m, creditLimitApprovalRequestId: pendingId);
        pendingRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Wrong customer approval is rejected
        var wrongCustApproval = await CreateApprovalAsync(
            workerToken, WorkerDeviceId, otherCustomerId, requestedProjectedBalance: 5000m, baselineLimit: 1500m);
        await ApproveAsync(ownerToken, OwnerDeviceId, wrongCustApproval);
        var wrongCustRes = await CheckoutAsync(
            workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m, creditLimitApprovalRequestId: wrongCustApproval);
        wrongCustRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Wrong requester approval is rejected
        var otherReqApproval = await CreateApprovalAsync(
            otherWorkerToken, OtherWorkerDeviceId, customerId, requestedProjectedBalance: 5000m, baselineLimit: 1500m);
        await ApproveAsync(ownerToken, OwnerDeviceId, otherReqApproval);
        var otherReqRes = await CheckoutAsync(
            workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m, creditLimitApprovalRequestId: otherReqApproval);
        otherReqRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Insufficient approved ceiling (1800 < projected 2000) is rejected
        var lowCeilingApproval = await CreateApprovalAsync(
            workerToken, WorkerDeviceId, customerId, requestedProjectedBalance: 1800m, baselineLimit: 1500m);
        await ApproveAsync(ownerToken, OwnerDeviceId, lowCeilingApproval);
        var lowCeilingRes = await CheckoutAsync(
            workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m, creditLimitApprovalRequestId: lowCeilingApproval);
        lowCeilingRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Owner approves pendingId (ceiling 2500 >= projected 2000) -> worker checkout succeeds!
        await ApproveAsync(ownerToken, OwnerDeviceId, pendingId);
        var okRes = await CheckoutAsync(
            workerToken, WorkerDeviceId, customerId, qty: 2, paymentAmount: 0m, creditLimitApprovalRequestId: pendingId);
        okRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var okDto = await okRes.Content.ReadFromJsonAsync<CheckoutResult>();

        // Verify Sale links approval ID and audit records requester/approver/deviation
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "SELECT credit_limit_approval_request_id FROM sales WHERE tenant_id = @tid AND id = @sid", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            cmd.Parameters.AddWithValue("sid", okDto!.SaleId);
            var storedApprovalId = (Guid?)await cmd.ExecuteScalarAsync();
            storedApprovalId.Should().Be(pendingId);

            await using var auditCmd = new NpgsqlCommand(
                "SELECT changes::text FROM audit_log WHERE tenant_id = @tid AND action = 'sales.credit_limit_approval_used' ORDER BY occurred_at DESC LIMIT 1", conn);
            auditCmd.Parameters.AddWithValue("tid", _tenantId);
            var auditJson = (string?)await auditCmd.ExecuteScalarAsync();
            auditJson.Should().NotBeNull();
            using var doc = JsonDocument.Parse(auditJson!);
            var root = doc.RootElement;
            root.GetProperty("ApprovalRequestId").GetGuid().Should().Be(pendingId);
            root.GetProperty("RequesterUserId").GetGuid().Should().Be(_workerId);
            root.GetProperty("RequesterDeviceId").GetString().Should().Be(WorkerDeviceId);
            root.GetProperty("ApproverUserId").GetGuid().Should().Be(_ownerId);
            root.GetProperty("ApproverDeviceId").GetString().Should().Be(OwnerDeviceId);
            root.GetProperty("Deviation").GetDecimal().Should().Be(500m);
            root.GetProperty("ProjectedBalance").GetDecimal().Should().Be(2000m);
        }

        // Replaying the same approval ID on a second sale returns 409 Conflict
        var replayRes = await CheckoutAsync(
            workerToken, WorkerDeviceId, customerId, qty: 1, paymentAmount: 0m, creditLimitApprovalRequestId: pendingId);
        replayRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await replayRes.Content.ReadAsStringAsync()).Should().Contain("credit_limit_approval_already_used");

        // Owner direct checkout bypasses approval request requirement and audits sales.credit_limit_overridden
        var ownerOkRes = await CheckoutAsync(ownerToken, OwnerDeviceId, customerId, qty: 1, paymentAmount: 0m);
        ownerOkRes.StatusCode.Should().Be(HttpStatusCode.Created);
        (await QueryAuditActionsAsync()).Should().Contain("sales.credit_limit_overridden");
    }

    [Fact]
    public async Task EstimateConversion_And_ExchangeSale_EnforceBreachModes()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.RequireOwnerApproval);
        var customerId = await CreateCustomerAsync(ownerToken, "Estimate Exchange Customer");
        await SetCustomerLimitAsync(ownerToken, customerId, 1500m, CreditLimitBreachMode.HardBlock);

        // Creating an estimate skips credit check even under HARD_BLOCK
        var estRes = await SendAsync(HttpMethod.Post, "/api/pos/estimate", workerToken, WorkerDeviceId, new
        {
            lines = new[] { new { productId = _productId, qty = 2, isGift = false } },
            customerId,
            invoiceDiscount = 0m,
            payments = Array.Empty<object>(),
            description = "Over-limit estimate"
        }, idempotencyKey: Guid.NewGuid().ToString());
        estRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var estDto = await estRes.Content.ReadFromJsonAsync<CheckoutResult>();

        // Converting under HARD_BLOCK is rejected
        var convertBlocked = await SendAsync(
            HttpMethod.Post, $"/api/pos/estimate/{estDto!.SaleId}/convert", workerToken, WorkerDeviceId,
            new { payments = Array.Empty<object>() },
            idempotencyKey: Guid.NewGuid().ToString());
        convertBlocked.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await convertBlocked.Content.ReadAsStringAsync()).Should().Contain("credit_limit_hard_blocked");

        // Switch customer to WARN_ONLY -> convert succeeds with creditLimitWarning
        await SetCustomerLimitAsync(ownerToken, customerId, 1500m, CreditLimitBreachMode.WarnOnly);
        var convertWarn = await SendAsync(
            HttpMethod.Post, $"/api/pos/estimate/{estDto.SaleId}/convert", workerToken, WorkerDeviceId,
            new { payments = Array.Empty<object>() },
            idempotencyKey: Guid.NewGuid().ToString());
        convertWarn.StatusCode.Should().Be(HttpStatusCode.Created);
        var convertJson = await convertWarn.Content.ReadFromJsonAsync<JsonElement>();
        convertJson.GetProperty("creditLimitWarning").GetProperty("breachMode").GetString()
            .Should().Be(CreditLimitBreachMode.WarnOnly);

        // Paid original sale of 1 item (1000) to test payable exchange (return 1000, take 2000 -> +1000 credit -> projected 3000 > 1500)
        var paidSaleRes = await CheckoutAsync(workerToken, WorkerDeviceId, customerId, qty: 1, paymentAmount: 1000m);
        paidSaleRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var paidSaleDto = await paidSaleRes.Content.ReadFromJsonAsync<CheckoutResult>();

        Guid saleItemId;
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand("SELECT id FROM sale_items WHERE tenant_id = @tid AND sale_id = @sid LIMIT 1", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            cmd.Parameters.AddWithValue("sid", paidSaleDto!.SaleId);
            saleItemId = (Guid)(await cmd.ExecuteScalarAsync())!;
        }

        // Switch customer to REQUIRE_OWNER_APPROVAL -> payable exchange without approval is rejected
        await SetCustomerLimitAsync(ownerToken, customerId, 1500m, CreditLimitBreachMode.RequireOwnerApproval);
        var exchangeBlocked = await SendAsync(
            HttpMethod.Post, $"/api/sales/{paidSaleDto.SaleId}/exchange", workerToken, WorkerDeviceId,
            new
            {
                returnSaleItemIds = new[] { saleItemId },
                replacementLines = new[] { new { productId = _productId, qty = 2, isGift = false } },
                reason = "Upgrade to 2 units"
            },
            idempotencyKey: Guid.NewGuid().ToString());
        exchangeBlocked.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await exchangeBlocked.Content.ReadAsStringAsync()).Should().Contain("credit_limit_approval_required");

        // With owner approval -> exchange succeeds and attaches approval ID to replacement sale
        var exchangeApprovalId = await CreateApprovalAsync(
            workerToken, WorkerDeviceId, customerId, requestedProjectedBalance: 3000m, baselineLimit: 1500m);
        await ApproveAsync(ownerToken, OwnerDeviceId, exchangeApprovalId);

        var exchangeOk = await SendAsync(
            HttpMethod.Post, $"/api/sales/{paidSaleDto.SaleId}/exchange", workerToken, WorkerDeviceId,
            new
            {
                returnSaleItemIds = new[] { saleItemId },
                replacementLines = new[] { new { productId = _productId, qty = 2, isGift = false } },
                reason = "Upgrade to 2 units",
                creditLimitApprovalRequestId = exchangeApprovalId
            },
            idempotencyKey: Guid.NewGuid().ToString());
        exchangeOk.StatusCode.Should().Be(HttpStatusCode.OK);
        var exchangeDto = await exchangeOk.Content.ReadFromJsonAsync<ExchangeSaleResult>();

        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "SELECT credit_limit_approval_request_id FROM sales WHERE tenant_id = @tid AND id = @sid", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            cmd.Parameters.AddWithValue("sid", exchangeDto!.ReplacementSaleId);
            ((Guid?)await cmd.ExecuteScalarAsync()).Should().Be(exchangeApprovalId);
        }
    }

    [Fact]
    public async Task DatabaseConstraints_RejectInvalidBreachMode_AndDuplicateActiveApprovalId()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var customerId = await CreateCustomerAsync(ownerToken, "Constraint Customer");

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        // CHECK constraint on customers.credit_limit_breach_mode
        var checkAct = async () =>
        {
            await using var cmd = new NpgsqlCommand(
                "UPDATE customers SET credit_limit_breach_mode = 'BOGUS_MODE' WHERE tenant_id = @tid AND id = @cid", conn);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            cmd.Parameters.AddWithValue("cid", customerId);
            await cmd.ExecuteNonQueryAsync();
        };
        var checkEx = await checkAct.Should().ThrowAsync<PostgresException>();
        checkEx.Which.SqlState.Should().Be("23514");

        // Partial unique index on sales(tenant_id, credit_limit_approval_request_id) WHERE status <> 'Voided'
        var sharedApprovalId = Guid.NewGuid();
        var sale1Id = Guid.NewGuid();
        var sale2Id = Guid.NewGuid();
        var voidedSaleId = Guid.NewGuid();

        await InsertMinimalSaleAsync(conn, sale1Id, "CM1-DUP-1", SaleStatus.Active, sharedApprovalId);
        // Voided sale with same approval ID is allowed
        await InsertMinimalSaleAsync(conn, voidedSaleId, "CM1-DUP-V", SaleStatus.Voided, sharedApprovalId);

        var dupAct = () => InsertMinimalSaleAsync(conn, sale2Id, "CM1-DUP-2", SaleStatus.Active, sharedApprovalId);
        var dupEx = await dupAct.Should().ThrowAsync<PostgresException>();
        dupEx.Which.SqlState.Should().Be("23505");
    }

    [Fact]
    public async Task BlankInvoiceType_StillEnforcesHardBlockAndWarnOnly_AndIssuesTaxInvoiceNumber()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, WorkerDeviceId);

        var customerId = await CreateCustomerAsync(ownerToken, "Blank Invoice Type Customer");
        await SetCustomerLimitAsync(ownerToken, customerId, 500m, CreditLimitBreachMode.HardBlock);

        // Blank and whitespace invoiceType must NOT bypass HARD_BLOCK
        foreach (var invoiceType in new[] { "", "   " })
        {
            var blocked = await SendAsync(HttpMethod.Post, "/api/pos/checkout", workerToken, WorkerDeviceId, new
            {
                lines = new[] { new { productId = _productId, qty = 1, isGift = false } },
                customerId,
                invoiceDiscount = 0m,
                invoiceType,
                payments = Array.Empty<object>(),
                description = "Blank invoiceType hard-block test"
            }, idempotencyKey: Guid.NewGuid().ToString());

            blocked.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await blocked.Content.ReadAsStringAsync()).Should().Contain("credit_limit_hard_blocked");
        }

        // Under WARN_ONLY, blank invoiceType emits a real TaxInvoice (not EST-) with creditLimitWarning
        await SetCustomerLimitAsync(ownerToken, customerId, 500m, CreditLimitBreachMode.WarnOnly);
        var warned = await SendAsync(HttpMethod.Post, "/api/pos/checkout", workerToken, WorkerDeviceId, new
        {
            lines = new[] { new { productId = _productId, qty = 1, isGift = false } },
            customerId,
            invoiceDiscount = 0m,
            invoiceType = "",
            payments = Array.Empty<object>(),
            description = "Blank invoiceType warn-only test"
        }, idempotencyKey: Guid.NewGuid().ToString());

        warned.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await warned.Content.ReadFromJsonAsync<CheckoutResult>();
        dto!.InvoiceNumber.Should().NotStartWith("EST-");
        dto.CreditLimitWarning.Should().NotBeNull();
        dto.CreditLimitWarning!.BreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);
    }

    [Fact]
    public async Task BackupRestore_RejectsInvalidOrBranchScopedOrDuplicateCreditLimitPolicy_AndNormalizesValid()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.HardBlock);

        var exportRes = await SendAsync(HttpMethod.Post, "/api/tenant/export", ownerToken, OwnerDeviceId);
        var exportBody = await exportRes.Content.ReadAsStringAsync();
        exportRes.StatusCode.Should().Be(HttpStatusCode.OK, exportBody);
        var backup = JsonSerializer.Deserialize<TenantBackupDto>(exportBody, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var existingSettings = (backup.Settings ?? Array.Empty<object>())
            .Select(x => JsonSerializer.Deserialize<BackupSettingDto>(JsonSerializer.Serialize(x), new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            .Where(s => !string.Equals(s.Key.Trim(), CreditLimitPolicySupport.SettingKey, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // 1. Invalid mode rejected pre-delete
        var badModeBackup = backup with
        {
            Settings = existingSettings.Append(new BackupSettingDto(_tenantId, null, "credit_limit_policy", "{\"defaultBreachMode\":\"BOGUS\"}")).Cast<object>().ToArray()
        };
        var badModeRes = await SendAsync(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId, badModeBackup, idempotencyKey: Guid.NewGuid().ToString());
        var badModeResult = await badModeRes.Content.ReadFromJsonAsync<ImportResultDto>();
        badModeResult!.Success.Should().BeFalse();
        badModeResult.ErrorMessage.Should().Contain("invalid_credit_limit_breach_mode");

        // 2. Branch-scoped policy rejected pre-delete
        var branchScopedBackup = backup with
        {
            Settings = existingSettings.Append(new BackupSettingDto(_tenantId, _branchId, "credit_limit_policy", "{\"defaultBreachMode\":\"WARN_ONLY\"}")).Cast<object>().ToArray()
        };
        var branchScopedRes = await SendAsync(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId, branchScopedBackup, idempotencyKey: Guid.NewGuid().ToString());
        var branchScopedResult = await branchScopedRes.Content.ReadFromJsonAsync<ImportResultDto>();
        branchScopedResult!.Success.Should().BeFalse();
        branchScopedResult.ErrorMessage.Should().Contain("invalid_credit_limit_policy");

        // 3. Duplicate differing-case policy rejected pre-delete
        var dupBackup = backup with
        {
            Settings = existingSettings
                .Append(new BackupSettingDto(_tenantId, null, "credit_limit_policy", "{\"defaultBreachMode\":\"WARN_ONLY\"}"))
                .Append(new BackupSettingDto(_tenantId, null, "CREDIT_LIMIT_POLICY", "{\"defaultBreachMode\":\"HARD_BLOCK\"}"))
                .Cast<object>().ToArray()
        };
        var dupRes = await SendAsync(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId, dupBackup, idempotencyKey: Guid.NewGuid().ToString());
        var dupResult = await dupRes.Content.ReadFromJsonAsync<ImportResultDto>();
        dupResult!.Success.Should().BeFalse();
        dupResult.ErrorMessage.Should().Contain("invalid_credit_limit_policy");

        // Existing policy remained untouched after rejected imports
        var afterRejected = await SendGetAsync<CreditLimitPolicyDto>("/api/settings/credit-limit-policy", ownerToken, OwnerDeviceId);
        afterRejected.DefaultBreachMode.Should().Be(CreditLimitBreachMode.HardBlock);

        // 4. Valid mixed-case policy restores normalized under canonical key
        var validMixedBackup = backup with
        {
            Settings = existingSettings.Append(new BackupSettingDto(_tenantId, null, " CREDIT_LIMIT_POLICY ", "{\"defaultBreachMode\":\" warn_only \"}")).Cast<object>().ToArray()
        };
        var validRes = await SendAsync(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId, validMixedBackup, idempotencyKey: Guid.NewGuid().ToString());
        validRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var validResult = await validRes.Content.ReadFromJsonAsync<ImportResultDto>();
        validResult!.Success.Should().BeTrue();

        var afterValid = await SendGetAsync<CreditLimitPolicyDto>("/api/settings/credit-limit-policy", ownerToken, OwnerDeviceId);
        afterValid.DefaultBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);

        // Restore default for isolation
        await SetGlobalPolicyAsync(ownerToken, CreditLimitBreachMode.RequireOwnerApproval);
    }

    private async Task InsertMinimalSaleAsync(
        NpgsqlConnection conn, Guid saleId, string invoiceNumber, string status, Guid approvalId)
    {
        await using var cmd = new NpgsqlCommand(@"
            INSERT INTO sales (
                id, tenant_id, branch_id, invoice_number, invoice_type, sale_date,
                total_taxable, total_cgst, total_sgst, grand_total, discount, amount_paid,
                status, created_by, created_at, credit_limit_approval_request_id
            ) VALUES (
                @id, @tid, @bid, @inv, 'TaxInvoice', now(),
                100, 9, 9, 118, 0, 0,
                @status, @uid, now(), @aid
            );", conn);
        cmd.Parameters.AddWithValue("id", saleId);
        cmd.Parameters.AddWithValue("tid", _tenantId);
        cmd.Parameters.AddWithValue("bid", _branchId);
        cmd.Parameters.AddWithValue("inv", invoiceNumber);
        cmd.Parameters.AddWithValue("status", status);
        cmd.Parameters.AddWithValue("uid", _ownerId);
        cmd.Parameters.AddWithValue("aid", approvalId);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> QueryAuditActionsAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT DISTINCT action FROM audit_log WHERE tenant_id = @tid", conn);
        cmd.Parameters.AddWithValue("tid", _tenantId);
        var list = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(reader.GetString(0));
        }
        return list;
    }

    private async Task<string> LoginAsync(string email, string password, string deviceId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        req.Headers.Add("X-Device-Id", deviceId);
        req.Content = JsonContent.Create(new { email, password });
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("accessToken").GetString()!;
    }

    private async Task<Guid> CreateUserAsync(string ownerToken, string email, string displayName, Guid roleId)
    {
        var res = await SendAsync(HttpMethod.Post, "/api/users", ownerToken, OwnerDeviceId, new
        {
            email,
            password = SharedPassword,
            displayName,
            initialRoleId = roleId,
            initialBranchId = _branchId
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateCustomerAsync(string ownerToken, string name)
    {
        var res = await SendAsync(HttpMethod.Post, "/api/customers", ownerToken, OwnerDeviceId, new
        {
            name,
            phone = "98765" + Random.Shared.Next(10000, 99999)
        }, idempotencyKey: Guid.NewGuid().ToString());
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("id").GetGuid();
    }

    private async Task SetGlobalPolicyAsync(string ownerToken, string mode)
    {
        var res = await SendAsync(HttpMethod.Put, "/api/settings/credit-limit-policy", ownerToken, OwnerDeviceId,
            new { defaultBreachMode = mode });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task SetCustomerLimitAsync(string ownerToken, Guid customerId, decimal? limit, string? mode)
    {
        var res = await SendAsync(HttpMethod.Patch, $"/api/customers/{customerId}/credit-limit", ownerToken, OwnerDeviceId,
            new { creditLimit = limit, creditLimitBreachMode = mode });
        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private Task<CustomerDetailDto> GetCustomerDetailAsync(string token, Guid customerId) =>
        SendGetAsync<CustomerDetailDto>($"/api/customers/{customerId}", token, OwnerDeviceId);

    private async Task<Guid> CreateApprovalAsync(
        string token, string deviceId, Guid customerId, decimal requestedProjectedBalance, decimal baselineLimit)
    {
        var res = await SendAsync(HttpMethod.Post, "/api/approvals", token, deviceId, new
        {
            operationType = ApprovalOperationTypes.CreditLimitBreach,
            entityType = "Customer",
            entityId = customerId.ToString(),
            branchId = _branchId,
            requestedValue = requestedProjectedBalance,
            baselineValue = baselineLimit,
            requestReason = "Customer requested udhaar above limit"
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await res.Content.ReadFromJsonAsync<ApprovalRequestDto>();
        return dto!.Id;
    }

    private async Task ApproveAsync(string ownerToken, string deviceId, Guid approvalId)
    {
        var res = await SendAsync(HttpMethod.Post, $"/api/approvals/{approvalId}/approve", ownerToken, deviceId,
            new { comment = "Approved credit limit breach" });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private Task<HttpResponseMessage> CheckoutAsync(
        string token,
        string deviceId,
        Guid customerId,
        int qty,
        decimal paymentAmount,
        Guid? creditLimitApprovalRequestId = null)
    {
        var payments = paymentAmount > 0m
            ? new[] { new { paymentMode = "Cash", amount = paymentAmount } }
            : Array.Empty<object>();

        return SendAsync(HttpMethod.Post, "/api/pos/checkout", token, deviceId, new
        {
            lines = new[] { new { productId = _productId, qty, isGift = false } },
            customerId,
            invoiceDiscount = 0m,
            invoiceType = InvoiceType.TaxInvoice,
            payments,
            description = "Credit limit test checkout",
            creditLimitApprovalRequestId
        }, idempotencyKey: Guid.NewGuid().ToString());
    }

    private async Task<T> SendGetAsync<T>(string path, string token, string deviceId)
    {
        var res = await SendAsync(HttpMethod.Get, path, token, deviceId);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        string token,
        string deviceId,
        object? body = null,
        string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", deviceId);
        if (idempotencyKey is not null)
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return await _client.SendAsync(req);
    }
}
