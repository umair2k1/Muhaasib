using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Customers.Udhaari;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.IntegrationTests;
using Muhaasib.Provisioning;
using Npgsql;

namespace Muhaasib.ConcurrencyTests;

[Collection("postgres")]
public class CustomerUdhaariConcurrencyTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private Guid _tenantId;
    private Guid _branchId;
    private string _ownerToken = default!;
    private string _workerToken = default!;
    private const string OwnerDeviceId = "web-owner-udh-conc";
    private const string WorkerDeviceId = "android-worker-udh-conc";
    private const string WorkerPass = "StrongPassword123!";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public CustomerUdhaariConcurrencyTests(PostgresTestFixture fixture)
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
            Name: "Udhaari Conc Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "udc-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: "owner@udconc.example",
            OwnerName: "Owner",
            BranchCode: "UC1",
            BranchName: "Main"));
        res.Success.Should().BeTrue();
        _tenantId = res.TenantId;
        _branchId = res.BranchId;
        await _fixture.ApplyPostMigrateAsync();

        _ownerToken = await LoginAsync("owner@udconc.example", res.OwnerPassword, OwnerDeviceId);

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var workerRole = Role.Create(_tenantId, "UdhConcWorker", false);
        db.Roles.Add(workerRole);
        db.RolePermissions.Add(RolePermission.Create(workerRole.Id, PermissionCatalog.CustomersUdhaariManage));
        await db.SaveChangesAsync();

        var createUserReq = Authed(HttpMethod.Post, "/api/users", _ownerToken, OwnerDeviceId);
        createUserReq.Content = JsonContent.Create(new
        {
            email = "worker@udconc.example",
            displayName = "Worker",
            password = WorkerPass,
            initialRoleId = workerRole.Id,
            initialBranchId = _branchId
        });
        var uResp = await _client.SendAsync(createUserReq);
        uResp.EnsureSuccessStatusCode();
        var workerId = (await uResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantId, WorkerDeviceId, "Phone", DevicePlatform.Android, workerId, TimeProvider.System.GetUtcNow()));
        await db.SaveChangesAsync();

        _workerToken = await LoginAsync("worker@udconc.example", WorkerPass, WorkerDeviceId);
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

    private HttpRequestMessage Authed(HttpMethod method, string url, string token, string deviceId, string? idemKey = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Device-Id", deviceId);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        if (idemKey is not null) req.Headers.Add("Idempotency-Key", idemKey);
        return req;
    }

    [Fact]
    public async Task ConcurrentApprovalAndAllocationVsReversal_ExecuteExactlyOnce()
    {
        // Set worker threshold to 100
        var tReq = Authed(HttpMethod.Put, "/api/approvals/thresholds", _ownerToken, OwnerDeviceId, Guid.NewGuid().ToString());
        tReq.Content = JsonContent.Create(new { operationType = "ManualUdhaariThreshold", thresholdAmount = 100m });
        (await _client.SendAsync(tReq)).EnsureSuccessStatusCode();

        // Worker submits 800 UnitemizedCredit with new customer -> PENDING_APPROVAL
        var pReq = Authed(HttpMethod.Post, "/api/customers/udhaari", _workerToken, WorkerDeviceId, Guid.NewGuid().ToString());
        pReq.Content = JsonContent.Create(new
        {
            newCustomer = new { name = "Conc Customer", phone = "9899001122" },
            branchId = _branchId,
            udhaariType = "UnitemizedCredit",
            amount = 800m,
            notes = "Concurrent approval test"
        });
        var pRes = await (await _client.SendAsync(pReq)).Content.ReadFromJsonAsync<CreateCustomerUdhaariResult>(WebJson);
        var approvalId = pRes!.ApprovalRequestId!.Value;

        // Fire two concurrent owner approvals -> exactly one succeeds
        var approveTasks = Enumerable.Range(0, 2).Select(_ =>
        {
            var req = Authed(HttpMethod.Post, $"/api/approvals/{approvalId}/approve", _ownerToken, OwnerDeviceId);
            req.Content = JsonContent.Create(new { comment = "ok" });
            return _client.SendAsync(req);
        }).ToArray();

        var approveResponses = await Task.WhenAll(approveTasks);
        approveResponses.Count(r => r.IsSuccessStatusCode).Should().Be(1);

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var udhaariRows = await db.CustomerUdhaari.IgnoreQueryFilters().Where(u => u.TenantId == _tenantId).ToListAsync();
        udhaariRows.Should().HaveCount(1);
        var udhaari = udhaariRows[0];

        // Create account payment of 500
        var payReq = Authed(HttpMethod.Post, $"/api/customers/{udhaari.CustomerId}/payments", _ownerToken, OwnerDeviceId, Guid.NewGuid().ToString());
        payReq.Content = JsonContent.Create(new { amount = 500m, paymentMode = "Cash", branchId = _branchId });
        var payJson = await (await _client.SendAsync(payReq)).Content.ReadFromJsonAsync<JsonElement>();
        var paymentId = payJson.GetProperty("paymentId").GetGuid();

        // Race manual allocation against reversal -> NEVER allow both to commit!
        var allocReq = Authed(HttpMethod.Post, $"/api/customers/{udhaari.CustomerId}/payments/{paymentId}/allocate", _ownerToken, OwnerDeviceId, Guid.NewGuid().ToString());
        allocReq.Content = JsonContent.Create(new { allocations = new[] { new { customerUdhaariId = udhaari.Id, amount = 500m } } });

        var revReq = Authed(HttpMethod.Post, $"/api/customers/udhaari/{udhaari.Id}/reverse", _ownerToken, OwnerDeviceId, Guid.NewGuid().ToString());
        revReq.Content = JsonContent.Create(new { reason = "Concurrent reversal" });

        var raceResults = await Task.WhenAll(_client.SendAsync(allocReq), _client.SendAsync(revReq));
        var succeeded = raceResults.Where(r => r.IsSuccessStatusCode).ToList();
        var failed = raceResults.Where(r => !r.IsSuccessStatusCode).ToList();
        succeeded.Should().HaveCount(1, "exactly one of allocation or reversal must succeed in the race");
        failed.Should().HaveCount(1);
        failed[0].StatusCode.Should().BeOneOf(HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity);
    }
}
