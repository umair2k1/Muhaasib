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

        var ownerToken = await LoginAsync(OwnerAEmail, _ownerAPassword);

        _coOwnerBId = await CreateUserViaApiAsync(ownerToken, CoOwnerBEmail, "Co-Owner B", ownerRoleId);
        _workerId = await CreateUserViaApiAsync(ownerToken, WorkerEmail, "Shop Worker", workerRoleId);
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

    private async Task<string> LoginAsync(string email, string password)
    {
        var resp = await _client.PostAsJsonAsync("/api/auth/login", new { email, password, tenantId = _tenantId });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task FullApprovalLifecycle_CoOwnerApproves_AndWorkerCannotApprove()
    {
        var workerToken = await LoginAsync(WorkerEmail, SharedPassword);
        var ownerAToken = await LoginAsync(OwnerAEmail, _ownerAPassword);
        var coOwnerBToken = await LoginAsync(CoOwnerBEmail, SharedPassword);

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
        var ownerAToken = await LoginAsync(OwnerAEmail, _ownerAPassword);
        var coOwnerBToken = await LoginAsync(CoOwnerBEmail, SharedPassword);

        // Owner A creates a request
        var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals");
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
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
        selfApprove.Content = JsonContent.Create(new { comment = "Self approve attempt" });
        var selfApproveResp = await _client.SendAsync(selfApprove);
        selfApproveResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await selfApproveResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("self_approval_not_allowed");

        var selfReject = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/reject");
        selfReject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        selfReject.Content = JsonContent.Create(new { comment = "Self reject attempt" });
        (await _client.SendAsync(selfReject)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Offline header or body flags block Co-Owner approval decisions
        var offlineHeaderApprove = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/approve");
        offlineHeaderApprove.Headers.Authorization = new AuthenticationHeaderValue("Bearer", coOwnerBToken);
        offlineHeaderApprove.Headers.Add("X-Offline-Sync", "true");
        offlineHeaderApprove.Content = JsonContent.Create(new { comment = "Queued offline" });
        var offlineResp1 = await _client.SendAsync(offlineHeaderApprove);
        offlineResp1.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await offlineResp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("offline_approval_not_allowed");

        var offlineBodyReject = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/reject");
        offlineBodyReject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", coOwnerBToken);
        offlineBodyReject.Content = JsonContent.Create(new { comment = "Offline flag", isOffline = true });
        (await _client.SendAsync(offlineBodyReject)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Owner A cancels own pending request cleanly
        var cancelReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{created.Id}/cancel");
        cancelReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        cancelReq.Content = JsonContent.Create(new { comment = "No longer needed" });
        var cancelResp = await _client.SendAsync(cancelReq);
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await cancelResp.Content.ReadFromJsonAsync<ApprovalRequestDto>())!.Decision.Should().Be(ApprovalDecision.Cancelled);
    }
}
