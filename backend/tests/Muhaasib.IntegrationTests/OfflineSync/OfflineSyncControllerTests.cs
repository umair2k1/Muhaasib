using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.OfflineSync;

[Collection("postgres")]
public class OfflineSyncControllerTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _coOwnerId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private Guid _productId;
    private Guid _customerId;

    private const string DeviceA = "android-pos-a";
    private const string DeviceB = "android-pos-b";
    private const string OwnerADevice = "web-owner-a";
    private const string CoOwnerDevice = "web-owner-b";
    private const string Password = "StrongPassword123!";

    private static readonly string[] AllPermissions =
    [
        "pos:checkout",
        "sales:void",
        "sales:refund",
        "purchases:manage",
        "expenses:manage",
        "inventory:manage",
        "inventory:adjustments",
        "liabilities:manage",
        "settings:manage"
    ];

    public OfflineSyncControllerTests(PostgresTestFixture fixture)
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
        var passwordHash = _hasher.Hash(Password);
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Offline Sync Tenant", subdomain: "sync-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "S01", "Sync Main Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var product = Product.Create(_tenantId, "Sync Test Cooker", "Cookware", 2200m, 1400m, 18m, "73239390");
        db.Products.Add(product);
        _productId = product.Id;

        var inventory = BranchInventory.Create(_tenantId, _branchId, _productId);
        inventory.IncreaseStock(50, 1400m);
        db.BranchInventories.Add(inventory);

        var customer = Customer.Create(_tenantId, "Offline Customer", "9876500001", null);
        db.Customers.Add(customer);
        _customerId = customer.Id;

        var role = Role.Create(_tenantId, StandardRoles.Owner, isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);

        var owner = User.Create(_tenantId, "owner-a@offline-sync.test", passwordHash, "Owner A");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        db.Users.Add(owner);

        var coOwner = User.Create(_tenantId, "owner-b@offline-sync.test", passwordHash, "Co-Owner B");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(coOwner, _coOwnerId);
        db.Users.Add(coOwner);

        db.UserBranches.Add(UserBranch.Create(_ownerId, _branchId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_coOwnerId, _branchId, isDefault: true));

        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantId, DeviceA, "POS A", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, DeviceB, "POS B", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, OwnerADevice, "Owner A Web", DevicePlatform.Web, _ownerId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, CoOwnerDevice, "Owner B Web", DevicePlatform.Web, _coOwnerId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@ownerId, @roleId, NULL), (@coOwnerId, @roleId, NULL);", conn);
        cmd.Parameters.AddWithValue("ownerId", _ownerId);
        cmd.Parameters.AddWithValue("coOwnerId", _coOwnerId);
        cmd.Parameters.AddWithValue("roleId", _roleId);
        await cmd.ExecuteNonQueryAsync();

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
            DELETE FROM audit_log WHERE tenant_id = @t;
            DELETE FROM idempotency_keys WHERE tenant_id = @t;
            DELETE FROM invoice_sequences WHERE tenant_id = @t;
            SELECT public.delete_tenant_data_for_restore(@t);
            DELETE FROM tenants WHERE id = @t;", conn);
        cmd.Parameters.AddWithValue("t", _tenantId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken(
        Guid userId,
        bool isOwner = true,
        string deviceId = DeviceA,
        string[]? permissions = null,
        bool allBranches = true)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwt.IssueAccessToken(
            userId,
            _tenantId,
            allBranches,
            new[] { _branchId },
            permissions ?? AllPermissions,
            tokenVersion: 1,
            isOwner,
            deviceId);
        return token;
    }

    private HttpRequestMessage NewRequest(
        HttpMethod method,
        string url,
        object? body,
        string token,
        string deviceId,
        string? idempotencyKey = null,
        string? operationId = null,
        bool offlineSync = false,
        Guid? branchId = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", (branchId ?? _branchId).ToString());
        req.Headers.Add("X-Device-Id", deviceId);
        if (idempotencyKey is not null) req.Headers.Add("Idempotency-Key", idempotencyKey);
        if (operationId is not null) req.Headers.Add("X-Operation-Id", operationId);
        if (offlineSync)
        {
            req.Headers.Add("X-Offline-Sync", "true");
            req.Headers.Add("X-Sync-Mode", "offline");
        }
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static object OfflineCheckoutBody(Guid productId, Guid customerId) => new
    {
        lines = new object[]
        {
            new
            {
                productId,
                qty = 1,
                imei = (string?)null,
                isGift = false,
                overridePricePerUnit = (decimal?)null
            }
        },
        customerId = (Guid?)customerId,
        walkInCustomerName = (string?)null,
        invoiceDiscount = 0m,
        invoiceType = "TaxInvoice",
        payments = Array.Empty<object>(),
        description = "Offline sale"
    };

    [Fact]
    public async Task OfflineQueueLimits_SetByOwner_ResolvesScopedPrecedence_Warns_AndRequiresApprovedException()
    {
        var ownerToken = IssueToken(_ownerId, deviceId: OwnerADevice);
        var coOwnerToken = IssueToken(_coOwnerId, deviceId: CoOwnerDevice);
        var workerToken = IssueToken(
            _ownerId,
            isOwner: false,
            deviceId: DeviceB,
            permissions: new[] { "pos:checkout" });

        // Worker without settings:manage cannot change limits.
        using (var forbiddenReq = NewRequest(
            HttpMethod.Put,
            "/api/sync/limits",
            new
            {
                @default = new { maxPendingValue = 1000m, maxPendingCount = 1, maxOfflineDurationMinutes = 30, warningPercent = 80 },
                scoped = Array.Empty<object>()
            },
            workerToken,
            DeviceB))
        {
            (await _client.SendAsync(forbiddenReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Owner sets default + shop/device/worker overrides.
        using (var setReq = NewRequest(
            HttpMethod.Put,
            "/api/sync/limits",
            new
            {
                @default = new { maxPendingValue = 10000m, maxPendingCount = 10, maxOfflineDurationMinutes = 240, warningPercent = 80 },
                scoped = new object[]
                {
                    new { scope = "Shop", scopeId = _branchId.ToString(), maxPendingValue = 5000m },
                    new { scope = "Device", scopeId = DeviceB, maxPendingCount = 2 },
                    new { scope = "Worker", scopeId = _ownerId.ToString(), warningPercent = 50 }
                }
            },
            ownerToken,
            OwnerADevice,
            branchId: null))
        {
            var setResp = await _client.SendAsync(setReq);
            setResp.StatusCode.Should().Be(HttpStatusCode.OK, await setResp.Content.ReadAsStringAsync());
            var saved = await setResp.Content.ReadFromJsonAsync<Muhaasib.Application.OfflineSync.OfflineQueueLimitsDto>();
            saved!.Scoped.Should().HaveCount(3);
            saved.Default.WarningPercent.Should().Be(80);
        }

        // Worker (pos:checkout only) can read effective limits; overrides combine with Worker > Device > Shop > Tenant precedence.
        Guid measuredApprovalId;
        using (var getReq = NewRequest(HttpMethod.Get, "/api/sync/limits?branchId=" + _branchId, null, workerToken, DeviceB))
        {
            var getResp = await _client.SendAsync(getReq);
            getResp.StatusCode.Should().Be(HttpStatusCode.OK, await getResp.Content.ReadAsStringAsync());
            var limits = await getResp.Content.ReadFromJsonAsync<Muhaasib.Application.OfflineSync.OfflineQueueLimitsDto>();
            limits!.Scoped.Should().HaveCount(3);
            limits.Effective.MaxPendingValue.Should().Be(5000m);
            limits.Effective.MaxPendingCount.Should().Be(2);
            limits.Effective.MaxOfflineDurationMinutes.Should().Be(240);
            limits.Effective.WarningPercent.Should().Be(50);
            limits.EffectiveScope.Should().Be("Worker");
        }

        var operationId = Guid.NewGuid().ToString();
        var now = DateTimeOffset.UtcNow;

        // 80% of 5000 = warning before hard limit (50% warning threshold from Worker scope).
        using (var warnReq = NewRequest(
            HttpMethod.Post,
            "/api/sync/policy/evaluate",
            new { operationId, branchId = _branchId, pendingValue = 4000m, pendingCount = 1, offlineSince = now.AddMinutes(-10) },
            workerToken,
            DeviceB))
        {
            var warnResp = await _client.SendAsync(warnReq);
            warnResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var decision = await warnResp.Content.ReadFromJsonAsync<Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisionDto>();
            decision!.Decision.Should().Be(Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisions.Warning);
            decision.Warning.Should().BeTrue();
            decision.HardLimitBreached.Should().BeFalse();
            decision.HighestUsagePercent.Should().Be(80m);
            decision.Reason.Should().NotBeNullOrWhiteSpace();
        }

        // Exceeding the device count hard limit requires owner review and does not delete work.
        using (var breachReq = NewRequest(
            HttpMethod.Post,
            "/api/sync/policy/evaluate",
            new { operationId, branchId = _branchId, pendingValue = 4000m, pendingCount = 3, offlineSince = now.AddMinutes(-10) },
            workerToken,
            DeviceB))
        {
            var breachResp = await _client.SendAsync(breachReq);
            breachResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var breach = await breachResp.Content.ReadFromJsonAsync<Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisionDto>();
            breach!.Decision.Should().Be(Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisions.OwnerReviewRequired);
            breach.HardLimitBreached.Should().BeTrue();
            breach.BreachedDimensions.Should().Contain("pending_count");
            breach.PendingApprovalRequestId.Should().BeNull();
            breach.Reason.Should().Contain("OfflineQueueLimitBreach");
        }

        // Requester submits owner-review approval (online-only shared approvals workflow).
        using (var approvalReq = NewRequest(
            HttpMethod.Post,
            "/api/approvals",
            new
            {
                operationType = ApprovalOperationTypes.OfflineQueueLimitBreach,
                entityType = "OfflineQueueOperation",
                entityId = operationId,
                branchId = _branchId,
                requestedValue = 4000m,
                requestReason = "Customer waiting at counter while offline queue limit exceeded"
            },
            workerToken,
            DeviceB))
        {
            var approvalResp = await _client.SendAsync(approvalReq);
            approvalResp.StatusCode.Should().Be(HttpStatusCode.Created, await approvalResp.Content.ReadAsStringAsync());
            var approval = await approvalResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();
            approval!.Decision.Should().Be(ApprovalDecision.Pending);
            measuredApprovalId = approval.Id;
        }

        // Pending approval still flags owner_review_required with the pending approval id.
        using (var pendingReq = NewRequest(
            HttpMethod.Post,
            "/api/sync/policy/evaluate",
            new { operationId, branchId = _branchId, pendingValue = 4000m, pendingCount = 3, offlineSince = now.AddMinutes(-10) },
            workerToken,
            DeviceB))
        {
            var pendingDecision = await (await _client.SendAsync(pendingReq))
                .Content.ReadFromJsonAsync<Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisionDto>();
            pendingDecision!.Decision.Should().Be(Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisions.OwnerReviewRequired);
            pendingDecision.PendingApprovalRequestId.Should().Be(measuredApprovalId.ToString());
            pendingDecision.Reason.Should().Contain("pending");
        }

        // Co-owner (different user, live owner role) approves.
        using (var approveReq = NewRequest(
            HttpMethod.Post,
            "/api/approvals/" + measuredApprovalId + "/approve",
            new { comment = "Approved exception for real counter transaction" },
            coOwnerToken,
            CoOwnerDevice))
        {
            var approveResp = await _client.SendAsync(approveReq);
            approveResp.StatusCode.Should().Be(HttpStatusCode.OK, await approveResp.Content.ReadAsStringAsync());
            var approved = await approveResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();
            approved!.Decision.Should().Be(ApprovalDecision.Approved);
        }

        // Approved exception unblocks the retained operation with audit-ready exception id.
        using (var approvedReq = NewRequest(
            HttpMethod.Post,
            "/api/sync/policy/evaluate",
            new { operationId, branchId = _branchId, pendingValue = 4000m, pendingCount = 3, offlineSince = now.AddMinutes(-10) },
            workerToken,
            DeviceB))
        {
            var approvedDecision = await (await _client.SendAsync(approvedReq))
                .Content.ReadFromJsonAsync<Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisionDto>();
            approvedDecision!.Decision.Should().Be(Muhaasib.Application.OfflineSync.OfflineQueuePolicyDecisions.ApprovedException);
            approvedDecision.HardLimitBreached.Should().BeTrue();
            approvedDecision.ApprovedExceptionId.Should().Be(measuredApprovalId.ToString());
            approvedDecision.PendingApprovalRequestId.Should().BeNull();
        }
    }

    [Fact]
    public async Task OfflineDuplicateSaleAcrossDevices_RequiresOwnerApproval_NeverAutoMerges_AndReplayIsIdempotent()
    {
        var ownerDeviceAToken = IssueToken(_ownerId, deviceId: DeviceA);
        var ownerDeviceBToken = IssueToken(_ownerId, deviceId: DeviceB);
        var coOwnerToken = IssueToken(_coOwnerId, deviceId: CoOwnerDevice);

        var op1 = Guid.NewGuid().ToString();
        var body = OfflineCheckoutBody(_productId, _customerId);
        Guid sale1Id;

        // First offline sale from Device A succeeds.
        using (var req1 = NewRequest(HttpMethod.Post, "/api/pos/checkout", body, ownerDeviceAToken, DeviceA, op1, op1, offlineSync: true))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.Created, await resp1.Content.ReadAsStringAsync());
            sale1Id = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
        }

        // Idempotent retry with the same key must replay the original sale, not trigger duplicate conflict.
        using (var replayReq = NewRequest(HttpMethod.Post, "/api/pos/checkout", body, ownerDeviceAToken, DeviceA, op1, op1, offlineSync: true))
        {
            var replayResp = await _client.SendAsync(replayReq);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
            replayResp.Headers.TryGetValues("Idempotent-Replayed", out var vals).Should().BeTrue();
            vals!.Single().Should().Be("true");
            (await replayResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid().Should().Be(sale1Id);
        }

        // Same device, new operation (before any different-device sale exists): allowed without owner review.
        var op3 = Guid.NewGuid().ToString();
        using (var sameDeviceReq = NewRequest(HttpMethod.Post, "/api/pos/checkout", body, ownerDeviceAToken, DeviceA, op3, op3, offlineSync: true))
        {
            var sameDeviceResp = await _client.SendAsync(sameDeviceReq);
            sameDeviceResp.StatusCode.Should().Be(HttpStatusCode.Created, await sameDeviceResp.Content.ReadAsStringAsync());
        }

        // Separate device, same shop/customer/product, new operation: suspected duplicate -> 409 with actionable reason.
        var op2 = Guid.NewGuid().ToString();
        using (var duplicateReq = NewRequest(HttpMethod.Post, "/api/pos/checkout", body, ownerDeviceAToken, DeviceB, op2, op2, offlineSync: true))
        {
            // Use a token whose device claim is Device B.
            duplicateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerDeviceBToken);
            var duplicateResp = await _client.SendAsync(duplicateReq);
            duplicateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var problem = await duplicateResp.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("code").GetString().Should().Be("offline_duplicate_sale_suspected");
            problem.GetProperty("title").GetString().Should().Contain("OfflineDuplicateSale");
        }

        // Nothing was auto-merged, deleted, or double-posted.
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sales = await db.Sales.IgnoreQueryFilters().Where(s => s.TenantId == _tenantId).ToListAsync();
            sales.Should().HaveCount(2);
            sales.Should().Contain(s => s.Id == sale1Id);
            sales.Should().OnlyContain(s => s.DeviceId == DeviceA);
        }

        // Create owner-review approval for OfflineDuplicateSale (online-only).
        Guid approvalId;
        using (var approvalReq = NewRequest(
            HttpMethod.Post,
            "/api/approvals",
            new
            {
                operationType = ApprovalOperationTypes.OfflineDuplicateSale,
                entityType = "SaleOperation",
                entityId = op2,
                branchId = _branchId,
                requestedValue = 2200m,
                requestReason = "Same customer bought another unit on a different offline device"
            },
            ownerDeviceBToken,
            DeviceB))
        {
            var approvalResp = await _client.SendAsync(approvalReq);
            approvalResp.StatusCode.Should().Be(HttpStatusCode.Created, await approvalResp.Content.ReadAsStringAsync());
            approvalId = (await approvalResp.Content.ReadFromJsonAsync<ApprovalRequestDto>())!.Id;
        }

        // Pending approval still blocks with a clear pending-review reason.
        using (var pendingReq = NewRequest(HttpMethod.Post, "/api/pos/checkout", body, ownerDeviceBToken, DeviceB, op2, op2, offlineSync: true))
        {
            var pendingResp = await _client.SendAsync(pendingReq);
            pendingResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var problem = await pendingResp.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("code").GetString().Should().Be("offline_duplicate_sale_suspected");
            problem.GetProperty("title").GetString().Should().Contain("pending");
        }

        // Co-owner approves the exception.
        using (var approveReq = NewRequest(
            HttpMethod.Post,
            "/api/approvals/" + approvalId + "/approve",
            new { comment = "Confirmed separate genuine sale" },
            coOwnerToken,
            CoOwnerDevice))
        {
            var approveResp = await _client.SendAsync(approveReq);
            approveResp.StatusCode.Should().Be(HttpStatusCode.OK, await approveResp.Content.ReadAsStringAsync());
        }

        // Approved exception lets Device B's retained operation sync without auto-merge.
        Guid sale2Id;
        using (var approvedReq = NewRequest(HttpMethod.Post, "/api/pos/checkout", body, ownerDeviceBToken, DeviceB, op2, op2, offlineSync: true))
        {
            var approvedResp = await _client.SendAsync(approvedReq);
            approvedResp.StatusCode.Should().Be(HttpStatusCode.Created, await approvedResp.Content.ReadAsStringAsync());
            sale2Id = (await approvedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
        }
        sale2Id.Should().NotBe(sale1Id);

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sales = await db.Sales.IgnoreQueryFilters().Where(s => s.TenantId == _tenantId).ToListAsync();
            sales.Should().HaveCount(3);
            sales.Should().Contain(s => s.Id == sale2Id && s.DeviceId == DeviceB && s.OperationId == op2);

            var audits = await db.AuditLogEntries.IgnoreQueryFilters()
                .Where(a => a.TenantId == _tenantId && a.OperationId == op2 && a.Action == "sale.checkout")
                .ToListAsync();
            audits.Should().HaveCount(1);
            audits[0].ChangesJson.Should().Contain(approvalId.ToString());
        }
    }

    [Fact]
    public async Task OfflineSync_DuplicateRetry_WithSameIdempotencyKey_NeverDoublePostsAcrossOfflineWriteEndpoints()
    {
        var token = IssueToken(_ownerId, isOwner: true, deviceId: DeviceA);

        // 1. Offline customer create retry with same Idempotency-Key
        var custOpId = Guid.NewGuid().ToString();
        var custBody = new { name = "Offline Retry Customer", phone = "9876543210" };
        Guid custId1;
        using (var req1 = NewRequest(HttpMethod.Post, "/api/customers", custBody, token, DeviceA, custOpId, custOpId, offlineSync: true))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.Created, await resp1.Content.ReadAsStringAsync());
            custId1 = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        using (var req2 = NewRequest(HttpMethod.Post, "/api/customers", custBody, token, DeviceA, custOpId, custOpId, offlineSync: true))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.Created, await resp2.Content.ReadAsStringAsync());
            resp2.Headers.TryGetValues("Idempotent-Replayed", out var replayVals).Should().BeTrue();
            replayVals!.First().Should().Be("true");
            var custId2 = (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            custId2.Should().Be(custId1);
        }

        // 2. Offline checkout retry with same Idempotency-Key (credit sale so payment can follow)
        var saleOpId = Guid.NewGuid().ToString();
        var saleBody = new
        {
            lines = new[] { new { productId = _productId, qty = 1, isGift = false } },
            customerId = custId1,
            invoiceDiscount = 0m,
            invoiceType = "TaxInvoice",
            payments = Array.Empty<object>(),
            description = "Offline idempotent sale",
        };
        Guid saleId1;
        using (var req1 = NewRequest(HttpMethod.Post, "/api/pos/checkout", saleBody, token, DeviceA, saleOpId, saleOpId, offlineSync: true))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.Created, await resp1.Content.ReadAsStringAsync());
            saleId1 = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
        }
        using (var req2 = NewRequest(HttpMethod.Post, "/api/pos/checkout", saleBody, token, DeviceA, saleOpId, saleOpId, offlineSync: true))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.Created, await resp2.Content.ReadAsStringAsync());
            resp2.Headers.TryGetValues("Idempotent-Replayed", out var replayVals).Should().BeTrue();
            replayVals!.First().Should().Be("true");
            var saleId2 = (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
            saleId2.Should().Be(saleId1);
        }

        // 3. Offline sale payment retry with same Idempotency-Key
        var payOpId = Guid.NewGuid().ToString();
        var payBody = new { amount = 100m, paymentMode = "UPI" };
        Guid payId1;
        using (var req1 = NewRequest(HttpMethod.Post, $"/api/sales/{saleId1}/payments", payBody, token, DeviceA, payOpId, payOpId, offlineSync: true))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK, await resp1.Content.ReadAsStringAsync());
            payId1 = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentId").GetGuid();
        }
        using (var req2 = NewRequest(HttpMethod.Post, $"/api/sales/{saleId1}/payments", payBody, token, DeviceA, payOpId, payOpId, offlineSync: true))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK, await resp2.Content.ReadAsStringAsync());
            resp2.Headers.TryGetValues("Idempotent-Replayed", out var replayVals).Should().BeTrue();
            replayVals!.First().Should().Be("true");
            var payId2 = (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentId").GetGuid();
            payId2.Should().Be(payId1);
        }

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());
        (await db.Customers.IgnoreQueryFilters().CountAsync(c => c.TenantId == _tenantId && c.Id == custId1)).Should().Be(1);
        (await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == _tenantId && s.Id == saleId1)).Should().Be(1);
        (await db.CustomerPayments.IgnoreQueryFilters().CountAsync(p => p.TenantId == _tenantId && p.SaleId == saleId1)).Should().Be(1);
    }
}