using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Platform;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;
using Muhaasib.Provisioning;

namespace Muhaasib.IntegrationTests.Approvals;

[Collection("postgres")]
public class ApprovalsControllerTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private Guid _branchId;
    private Guid _ownerAId;
    private Guid _coOwnerBId;
    private Guid _workerId;

    private string _ownerAPassword = default!;
    private const string OwnerAEmail = "ownera@apprtest.example";
    private const string CoOwnerBEmail = "ownerb@apprtest.example";
    private const string WorkerEmail = "worker@apprtest.example";
    private const string SharedPassword = "StrongPassword123!";

    public ApprovalsControllerTests(PostgresTestFixture fixture)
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
            Name: "Approval Test Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "appr-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerAEmail,
            OwnerName: "Owner A",
            BranchCode: "B01",
            BranchName: "Main Shop"));
        res.Success.Should().BeTrue();

        _tenantId = res.TenantId;
        _branchId = res.BranchId;
        _ownerAId = res.OwnerUserId;
        _ownerAPassword = res.OwnerPassword;

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var roles = await db.Roles.IgnoreQueryFilters().Where(r => r.TenantId == _tenantId).ToListAsync();
        var ownerRoleId = roles.First(r => r.Name == StandardRoles.Owner).Id;
        var workerRoleId = roles.First(r => r.Name == StandardRoles.Worker).Id;

        var ownerToken = await LoginAsync(OwnerAEmail, _ownerAPassword, "web-owner-a");

        _coOwnerBId = await CreateUserViaApiAsync(ownerToken, CoOwnerBEmail, "Co-Owner B", ownerRoleId);
        _workerId = await CreateUserViaApiAsync(ownerToken, WorkerEmail, "Shop Worker", workerRoleId);

        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantId, "web-owner-b", "Owner B Web", DevicePlatform.Web, _coOwnerBId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, "mobile-owner-a", "Owner A Mobile", DevicePlatform.Android, _ownerAId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, "android-pos-01", "POS 01", DevicePlatform.Android, _workerId, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_tenantId != Guid.Empty)
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"
                DELETE FROM audit_log WHERE tenant_id = @t;
                DELETE FROM idempotency_keys WHERE tenant_id = @t;
                DELETE FROM invoice_sequences WHERE tenant_id = @t;
                DELETE FROM inventory_transfer_discrepancies WHERE tenant_id = @t;
                DELETE FROM inventory_transfer_receipts WHERE tenant_id = @t;
                DELETE FROM inventory_transfers WHERE tenant_id = @t;
                SELECT public.delete_tenant_data_for_restore(@t);
                DELETE FROM tenants WHERE id = @t;", conn);
            cmd.Parameters.AddWithValue("t", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<Guid> CreateUserViaApiAsync(string ownerToken, string email, string displayName, Guid roleId)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        req.Content = JsonContent.Create(new
        {
            email,
            displayName,
            password = SharedPassword,
            initialRoleId = roleId,
            initialBranchId = _branchId
        });
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<string> LoginAsync(string email, string password, string deviceId = "web-owner-a")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email, password, tenantId = _tenantId })
        };
        req.Headers.Add("X-Device-Id", deviceId);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task FullApprovalLifecycle_CoOwnerApproves_AndWorkerCannotApprove()
    {
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, "android-pos-01");
        var ownerAToken = await LoginAsync(OwnerAEmail, _ownerAPassword, "web-owner-a");
        var coOwnerBToken = await LoginAsync(CoOwnerBEmail, SharedPassword, "web-owner-b");

        // 1. Worker submits NoBillReturn approval request with device metadata
        var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        createReq.Headers.Add(BranchContextMiddleware.HeaderName, _branchId.ToString());
        createReq.Headers.Add("X-Device-Id", "android-pos-01");
        createReq.Content = JsonContent.Create(new
        {
            operationType = ApprovalOperationTypes.NoBillReturn,
            entityType = "SaleReturn",
            entityId = "NBR-9001",
            requestedValue = 1200m,
            baselineValue = 0m,
            requestReason = "Customer lost receipt"
        });
        var createResp = await _client.SendAsync(createReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync());
        var created = await createResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();
        created!.Decision.Should().Be(ApprovalDecision.Pending);
        created.RequesterUserId.Should().Be(_workerId);
        created.RequesterDeviceId.Should().Be("android-pos-01");
        created.BranchId.Should().Be(_branchId);

        // 2. Worker cannot approve
        var workerApprove = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        workerApprove.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        workerApprove.Content = JsonContent.Create(new { comment = "Self" });
        (await _client.SendAsync(workerApprove)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Worker lists own approvals via GET /api/approvals
        var workerList = new HttpRequestMessage(HttpMethod.Get, "/api/approvals");
        workerList.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        var workerPage = await (await _client.SendAsync(workerList)).Content.ReadFromJsonAsync<PagedResult<ApprovalRequestDto>>();
        workerPage!.Items.Should().Contain(x => x.Id == created.Id);

        // 4. Co-Owner B approves -> stores approver user, device, server timestamp & audit entry
        var approveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        approveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", coOwnerBToken);
        approveReq.Headers.Add("X-Device-Id", "web-owner-b");
        approveReq.Content = JsonContent.Create(new { comment = "Verified serial in box" });
        var approveResp = await _client.SendAsync(approveReq);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await approveResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();
        approved!.Decision.Should().Be(ApprovalDecision.Approved);
        approved.ApproverUserId.Should().Be(_coOwnerBId);
        approved.ApproverDeviceId.Should().Be("web-owner-b");
        approved.DecidedAt.Should().NotBeNull();
        approved.DecisionComment.Should().Be("Verified serial in box");

        // 5. Re-deciding an already approved request fails cleanly
        var secondReject = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/reject");
        secondReject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        secondReject.Headers.Add("X-Device-Id", "web-owner-a");
        secondReject.Content = JsonContent.Create(new { comment = "Late reject" });
        (await _client.SendAsync(secondReject)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 6. Verify audit log entries persisted in DB
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var logs = await db.AuditLogEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantId && a.EntityId == created.Id.ToString())
            .Select(a => a.Action)
            .ToListAsync();
        logs.Should().Contain(new[] { "approval_requested", "approval_approved" });
    }

    [Fact]
    public async Task SelfApproval_AndOfflineApprovalAttempts_AreBlocked()
    {
        var ownerAToken = await LoginAsync(OwnerAEmail, _ownerAPassword, "web-owner-a");
        var ownerAMobileToken = await LoginAsync(OwnerAEmail, _ownerAPassword, "mobile-owner-a");
        var coOwnerBToken = await LoginAsync(CoOwnerBEmail, SharedPassword, "web-owner-b");

        // Owner A creates a request from desktop device
        var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        createReq.Headers.Add("X-Device-Id", "web-owner-a");
        createReq.Content = JsonContent.Create(new
        {
            operationType = ApprovalOperationTypes.ShopDayReopen,
            entityType = "ShopDayClose",
            entityId = "DAY-2026-12-15",
            requestReason = "Missed cash payout entry"
        });
        var ownerCreateResp = await _client.SendAsync(createReq);
        ownerCreateResp.StatusCode.Should().Be(HttpStatusCode.Created, await ownerCreateResp.Content.ReadAsStringAsync());
        var created = await ownerCreateResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();

        // Owner A cannot self-approve or self-reject
        var selfApprove = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created!.Id}/approve");
        selfApprove.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        selfApprove.Headers.Add("X-Device-Id", "web-owner-a");
        selfApprove.Content = JsonContent.Create(new { comment = "Self approve attempt" });
        var selfApproveResp = await _client.SendAsync(selfApprove);
        selfApproveResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await selfApproveResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("self_approval_not_allowed");

        var selfReject = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/reject");
        selfReject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        selfReject.Headers.Add("X-Device-Id", "web-owner-a");
        selfReject.Content = JsonContent.Create(new { comment = "Self reject attempt" });
        (await _client.SendAsync(selfReject)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Offline header or body flags block Co-Owner approval decisions
        var offlineHeaderApprove = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        offlineHeaderApprove.Headers.Authorization = new AuthenticationHeaderValue("Bearer", coOwnerBToken);
        offlineHeaderApprove.Headers.Add("X-Device-Id", "web-owner-b");
        offlineHeaderApprove.Headers.Add("X-Offline-Sync", "true");
        offlineHeaderApprove.Content = JsonContent.Create(new { comment = "Queued offline" });
        var offlineResp1 = await _client.SendAsync(offlineHeaderApprove);
        offlineResp1.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await offlineResp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("offline_approval_not_allowed");

        var offlineBodyReject = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/reject");
        offlineBodyReject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", coOwnerBToken);
        offlineBodyReject.Headers.Add("X-Device-Id", "web-owner-b");
        offlineBodyReject.Content = JsonContent.Create(new { comment = "Offline flag", isOffline = true });
        (await _client.SendAsync(offlineBodyReject)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Owner A cancels own pending request from a different device -> retains RequesterDeviceId and records CancelledDeviceId
        var cancelReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/cancel");
        cancelReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAMobileToken);
        cancelReq.Headers.Add("X-Device-Id", "mobile-owner-a");
        cancelReq.Content = JsonContent.Create(new { comment = "No longer needed" });
        var cancelResp = await _client.SendAsync(cancelReq);
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelledDto = await cancelResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();
        cancelledDto!.Decision.Should().Be(ApprovalDecision.Cancelled);
        cancelledDto.RequesterDeviceId.Should().Be("web-owner-a");
        cancelledDto.ApproverUserId.Should().BeNull();
        cancelledDto.ApproverDeviceId.Should().BeNull();

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var cancelAudit = await db.AuditLogEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantId && a.EntityId == created.Id.ToString() && a.Action == "approval_cancelled")
            .FirstOrDefaultAsync();
        cancelAudit.Should().NotBeNull();
        using var changesDoc = JsonDocument.Parse(cancelAudit!.ChangesJson!);
        changesDoc.RootElement.GetProperty("RequesterDeviceId").GetString().Should().Be("web-owner-a");
        changesDoc.RootElement.GetProperty("CancelledDeviceId").GetString().Should().Be("mobile-owner-a");
    }

    [Fact]
    public async Task MissingDeviceId_InvalidPayload_AndStaleRowVersion_AreRejectedCleanly()
    {
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword, "android-pos-01");
        var ownerAToken = await LoginAsync(OwnerAEmail, _ownerAPassword, "web-owner-a");

        // 1. Missing X-Device-Id on create -> 400 device_id_required
        var noDevCreate = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
        noDevCreate.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        noDevCreate.Content = JsonContent.Create(new
        {
            operationType = ApprovalOperationTypes.ExcessDiscount,
            entityType = "Sale",
            entityId = "INV-1",
            requestedValue = 100m
        });
        var noDevResp = await _client.SendAsync(noDevCreate);
        noDevResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await noDevResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_id_required");

        // 2. Validator checks: EntityId > 100 chars, invalid JSON metadata, decoded NUL / lone surrogates in jsonb metadata, out-of-range decimal
        foreach (var badPayload in new object[]
        {
            new { operationType = ApprovalOperationTypes.ExcessDiscount, entityType = "Sale", entityId = new string('X', 101) },
            new { operationType = ApprovalOperationTypes.ExcessDiscount, entityType = "Sale", entityId = "INV-1", metadataJson = "{not-json" },
            new { operationType = ApprovalOperationTypes.ExcessDiscount, entityType = "Sale", entityId = "INV-1", metadataJson = "{\"note\":\"\\u0000\"}" },
            new { operationType = ApprovalOperationTypes.ExcessDiscount, entityType = "Sale", entityId = "INV-1", metadataJson = "{\"\\u0000\":1}" },
            new { operationType = ApprovalOperationTypes.ExcessDiscount, entityType = "Sale", entityId = "INV-1", metadataJson = "{\"note\":\"\\uD800\"}" },
            new { operationType = ApprovalOperationTypes.ExcessDiscount, entityType = "Sale", entityId = "INV-1", metadataJson = "{\"\\uD800\":1}" },
            new { operationType = ApprovalOperationTypes.ExcessDiscount, entityType = "Sale", entityId = "INV-1", requestedValue = 10_000_000_000_000_000m }
        })
        {
            var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
            badReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
            badReq.Headers.Add("X-Device-Id", "android-pos-01");
            badReq.Content = JsonContent.Create(badPayload);
            (await _client.SendAsync(badReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // Literal "\\u0000" text and valid UTF-16 surrogate pairs are preserved safely
        foreach (var validMetadata in new[] { "{\"note\":\"\\\\u0000\"}", "{\"note\":\"\\uD83D\\uDE00\"}" })
        {
            var validMetaReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
            validMetaReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
            validMetaReq.Headers.Add("X-Device-Id", "android-pos-01");
            validMetaReq.Content = JsonContent.Create(new
            {
                operationType = ApprovalOperationTypes.ExcessDiscount,
                entityType = "Sale",
                entityId = "INV-ESCAPED",
                requestedValue = 100m,
                metadataJson = validMetadata
            });
            var validMetaResp = await _client.SendAsync(validMetaReq);
            validMetaResp.StatusCode.Should().Be(HttpStatusCode.Created, await validMetaResp.Content.ReadAsStringAsync());
        }

        // 3. Create valid request and check missing X-Device-Id on cancel/approve/reject + comment > 500 chars
        var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        createReq.Headers.Add("X-Device-Id", "android-pos-01");
        createReq.Content = JsonContent.Create(new
        {
            operationType = ApprovalOperationTypes.ExcessDiscount,
            entityType = "Sale",
            entityId = "INV-CONC-1",
            requestedValue = 400m,
            baselineValue = 200m,
            metadataJson = "{\"channel\":\"counter\"}"
        });
        var createResp = await _client.SendAsync(createReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();

        var noDevCancel = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created!.Id}/cancel");
        noDevCancel.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        noDevCancel.Content = JsonContent.Create(new { comment = "cancel" });
        (await _client.SendAsync(noDevCancel)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var noDevApprove = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        noDevApprove.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        noDevApprove.Content = JsonContent.Create(new { comment = "approve" });
        (await _client.SendAsync(noDevApprove)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var noDevReject = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/reject");
        noDevReject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        noDevReject.Content = JsonContent.Create(new { comment = "reject" });
        (await _client.SendAsync(noDevReject)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var longCommentReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        longCommentReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        longCommentReq.Headers.Add("X-Device-Id", "web-owner-a");
        longCommentReq.Content = JsonContent.Create(new { comment = new string('C', 501) });
        (await _client.SendAsync(longCommentReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Stale expectedRowVersion returns 409 approval_stale_state, while current rowVersion succeeds
        var staleReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        staleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        staleReq.Headers.Add("X-Device-Id", "web-owner-a");
        staleReq.Content = JsonContent.Create(new { comment = "Stale check", expectedRowVersion = created.RowVersion + 1 });
        var staleResp = await _client.SendAsync(staleReq);
        staleResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await staleResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("approval_stale_state");

        var freshReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        freshReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        freshReq.Headers.Add("X-Device-Id", "web-owner-a");
        freshReq.Content = JsonContent.Create(new { comment = "Fresh check", expectedRowVersion = created.RowVersion });
        var freshResp = await _client.SendAsync(freshReq);
        freshResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Stale expectedRowVersion on cancel returns 409 approval_stale_state, while current rowVersion succeeds
        var createCancelTargetReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
        createCancelTargetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        createCancelTargetReq.Headers.Add("X-Device-Id", "android-pos-01");
        createCancelTargetReq.Content = JsonContent.Create(new
        {
            operationType = ApprovalOperationTypes.ExcessDiscount,
            entityType = "Sale",
            entityId = "INV-CANCEL-CONC",
            requestedValue = 100m
        });
        var cancelTargetResp = await _client.SendAsync(createCancelTargetReq);
        cancelTargetResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cancelTarget = await cancelTargetResp.Content.ReadFromJsonAsync<ApprovalRequestDto>();

        var staleCancelReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{cancelTarget!.Id}/cancel");
        staleCancelReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        staleCancelReq.Headers.Add("X-Device-Id", "android-pos-01");
        staleCancelReq.Content = JsonContent.Create(new { comment = "Stale cancel", expectedRowVersion = cancelTarget.RowVersion + 1 });
        var staleCancelResp = await _client.SendAsync(staleCancelReq);
        staleCancelResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await staleCancelResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("approval_stale_state");

        var freshCancelReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{cancelTarget.Id}/cancel");
        freshCancelReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        freshCancelReq.Headers.Add("X-Device-Id", "android-pos-01");
        freshCancelReq.Content = JsonContent.Create(new { comment = "Fresh cancel", expectedRowVersion = cancelTarget.RowVersion });
        var freshCancelResp = await _client.SendAsync(freshCancelReq);
        freshCancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await freshCancelResp.Content.ReadFromJsonAsync<ApprovalRequestDto>())!.Decision.Should().Be(ApprovalDecision.Cancelled);
    }
}
