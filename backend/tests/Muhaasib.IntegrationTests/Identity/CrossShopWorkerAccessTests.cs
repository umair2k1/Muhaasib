using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory.Adjustments;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Tenancy.Branches;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;
using Muhaasib.Provisioning;

namespace Muhaasib.IntegrationTests.Identity;

[Collection("postgres")]
public class CrossShopWorkerAccessTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private Guid _shopB01Id;
    private Guid _shopB02Id;
    private Guid _productId;
    private Guid _workerRoleId;
    private Guid _ownerRoleId;
    private Guid _workerUserId;
    private string _ownerPassword = default!;

    private const string OwnerEmail = "owner@crossshop.example";
    private const string WorkerEmail = "worker@crossshop.example";
    private const string WorkerPassword = "WorkerPassword123!";

    public CrossShopWorkerAccessTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Device-Id", "cross-shop-device");
    }

    public async Task InitializeAsync()
    {
        var prov = new ProvisioningService(_fixture.OwnerConnectionString);
        var res = await prov.ProvisionAsync(new ProvisionRequest(
            Name: "Cross Shop Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "cs-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Primary Owner",
            BranchCode: "B01",
            BranchName: "Shop One"));
        res.Success.Should().BeTrue();

        _tenantId = res.TenantId;
        _shopB01Id = res.BranchId;
        _ownerPassword = res.OwnerPassword;

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());

        var b02 = Branch.Create(_tenantId, "B02", "Shop Two");
        _shopB02Id = b02.Id;
        await db.Branches.AddAsync(b02);

        var prod = Product.Create(_tenantId, "Induction Cooktop", "Cookware", 2999m, 2100m, 18m, "8516");
        _productId = prod.Id;
        await db.Products.AddAsync(prod);

        var inv1 = BranchInventory.Create(_tenantId, _shopB01Id, _productId);
        inv1.IncreaseStock(10, 2100m);
        var inv2 = BranchInventory.Create(_tenantId, _shopB02Id, _productId);
        inv2.IncreaseStock(10, 2100m);
        await db.BranchInventories.AddRangeAsync(inv1, inv2);

        var roles = await db.Roles.IgnoreQueryFilters().Where(r => r.TenantId == _tenantId).ToListAsync();
        _workerRoleId = roles.First(r => r.Name == StandardRoles.Worker).Id;
        _ownerRoleId = roles.First(r => r.Name == StandardRoles.Owner).Id;

        await db.SaveChangesAsync();

        // Create Worker via API using Owner token (with default branch B01)
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword);
        var createUserReq = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        createUserReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        createUserReq.Content = JsonContent.Create(new
        {
            email = WorkerEmail,
            displayName = "Cross Shop Worker",
            password = WorkerPassword,
            initialRoleId = _workerRoleId,
            initialBranchId = _shopB01Id
        });
        var createResp = await _client.SendAsync(createUserReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        _workerUserId = (await createResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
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

    private async Task<JsonElement> LoginRawAsync(string email, string password)
    {
        var resp = await _client.PostAsJsonAsync("/api/auth/login", new { email, password, tenantId = _tenantId });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return await resp.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<string> LoginAsync(string email, string password) =>
        (await LoginRawAsync(email, password)).GetProperty("accessToken").GetString()!;

    [Fact]
    public async Task Worker_AccessesAndTransactsAcrossAllShops_AttributedToActiveBranch()
    {
        var login = await LoginRawAsync(WorkerEmail, WorkerPassword);
        login.GetProperty("allBranches").GetBoolean().Should().BeTrue();
        login.GetProperty("isOwner").GetBoolean().Should().BeFalse();

        var workerToken = login.GetProperty("accessToken").GetString()!;

        // 1. Worker lists all branches across tenant
        var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        var listResp = await _client.SendAsync(listReq);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var branches = await listResp.Content.ReadFromJsonAsync<List<BranchDto>>();
        branches!.Select(b => b.Code).Should().BeEquivalentTo(new[] { "B01", "B02" });

        // 2. Worker sells at B01 AND switches context to B02 and sells at B02
        foreach (var targetShopId in new[] { _shopB01Id, _shopB02Id })
        {
            var checkoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout");
            checkoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
            checkoutReq.Headers.Add(BranchContextMiddleware.HeaderName, targetShopId.ToString());
            checkoutReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            checkoutReq.Content = JsonContent.Create(new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null,
                "Walk-in",
                0m,
                "TaxInvoice",
                new[] { new CheckoutPayment("Cash", 2999m) },
                null));
            var resp = await _client.SendAsync(checkoutReq);
            resp.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);

            var saleId = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
            var getSale = new HttpRequestMessage(HttpMethod.Get, $"/api/sales/{saleId}");
            getSale.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
            getSale.Headers.Add(BranchContextMiddleware.HeaderName, targetShopId.ToString());
            var saleResp = await _client.SendAsync(getSale);
            saleResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var sale = await saleResp.Content.ReadFromJsonAsync<SaleDetailDto>();
            sale.Should().NotBeNull();
            sale!.BranchId.Should().Be(targetShopId);
        }

        // 3. Worker lacks branches:manage -> blocked across any shop
        var forbiddenReq = new HttpRequestMessage(HttpMethod.Post, "/api/branches");
        forbiddenReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        forbiddenReq.Content = JsonContent.Create(new { code = "B03", name = "Blocked" });
        (await _client.SendAsync(forbiddenReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Owner_EditsWorkerPermissionMatrix_RefreshesPermissionsAndRevokesOldJwt()
    {
        var workerTokenBefore = await LoginAsync(WorkerEmail, WorkerPassword);
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword);

        // Grant inventory:adjustments to Worker role (and keep pos:checkout)
        var updateRoleReq = new HttpRequestMessage(HttpMethod.Put, $"/api/roles/{_workerRoleId}");
        updateRoleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        updateRoleReq.Content = JsonContent.Create(new
        {
            name = "Worker",
            permissionCodes = new[] { PermissionCatalog.PosCheckout, PermissionCatalog.InventoryAdjustments }
        });
        (await _client.SendAsync(updateRoleReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Old worker JWT is immediately invalidated due to TokenVersion bump
        var staleReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout");
        staleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerTokenBefore);
        staleReq.Headers.Add(BranchContextMiddleware.HeaderName, _shopB02Id.ToString());
        staleReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        staleReq.Content = JsonContent.Create(new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            null, "Walk-in", 0m, "TaxInvoice",
            new[] { new CheckoutPayment("Cash", 2999m) }, null));
        (await _client.SendAsync(staleReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Fresh login picks up inventory:adjustments across B02
        var workerTokenAfter = await LoginAsync(WorkerEmail, WorkerPassword);
        var adjReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/adjustments");
        adjReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerTokenAfter);
        adjReq.Headers.Add(BranchContextMiddleware.HeaderName, _shopB02Id.ToString());
        adjReq.Content = JsonContent.Create(new AdjustStockCommand(_productId, 2, "Recount"));
        (await _client.SendAsync(adjReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Owner role cannot be modified via PUT /api/roles/{id}, and failed updates preserve existing worker tokens
        var tamperOwnerReq = new HttpRequestMessage(HttpMethod.Put, $"/api/roles/{_ownerRoleId}");
        tamperOwnerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        tamperOwnerReq.Content = JsonContent.Create(new { name = "Owner", permissionCodes = new[] { PermissionCatalog.PosCheckout } });
        (await _client.SendAsync(tamperOwnerReq)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var stillValidReq = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        stillValidReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerTokenAfter);
        (await _client.SendAsync(stillValidReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // UpdateRole is online-only (rejects X-Offline-Sync)
        var offlineRoleUpdateReq = new HttpRequestMessage(HttpMethod.Put, $"/api/roles/{_workerRoleId}");
        offlineRoleUpdateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        offlineRoleUpdateReq.Headers.Add("X-Offline-Sync", "true");
        offlineRoleUpdateReq.Content = JsonContent.Create(new { name = "Worker", permissionCodes = new[] { PermissionCatalog.PosCheckout } });
        var offlineRoleResp = await _client.SendAsync(offlineRoleUpdateReq);
        offlineRoleResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await offlineRoleResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("offline_approval_not_allowed");
    }

    [Fact]
    public async Task BranchScopedOwnerAssignment_IsRejectedViaApi_AndDoesNotGrantOwnerAccessInLegacyRows()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword);

        // 1. API rejects assigning Owner role scoped to a specific branch
        var assignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/users/{_workerUserId}/roles");
        assignReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        assignReq.Content = JsonContent.Create(new
        {
            roleId = _ownerRoleId,
            branchId = _shopB01Id
        });
        var assignResp = await _client.SendAsync(assignReq);
        assignResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await assignResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("owner_role_tenant_wide_only");

        // 2. Even if a legacy DB row has branch_id IS NOT NULL for an Owner role, it must not grant IsOwner
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, @bId) ON CONFLICT DO NOTHING;",
                conn);
            cmd.Parameters.AddWithValue("uId", _workerUserId);
            cmd.Parameters.AddWithValue("rId", _ownerRoleId);
            cmd.Parameters.AddWithValue("bId", _shopB01Id);
            await cmd.ExecuteNonQueryAsync();
        }

        var login = await LoginRawAsync(WorkerEmail, WorkerPassword);
        login.GetProperty("isOwner").GetBoolean().Should().BeFalse();

        var workerToken = login.GetProperty("accessToken").GetString()!;
        var editMatrixReq = new HttpRequestMessage(HttpMethod.Put, $"/api/roles/{_workerRoleId}");
        editMatrixReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        editMatrixReq.Content = JsonContent.Create(new
        {
            name = "Worker",
            permissionCodes = new[] { PermissionCatalog.PosCheckout }
        });
        (await _client.SendAsync(editMatrixReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Stale JWT claiming isOwner=true cannot assign Owner role when live DB confirms no tenant-wide Owner assignment
        var grantUsersManageReq = new HttpRequestMessage(HttpMethod.Put, $"/api/roles/{_workerRoleId}");
        grantUsersManageReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        grantUsersManageReq.Content = JsonContent.Create(new
        {
            name = "Worker",
            permissionCodes = new[] { PermissionCatalog.PosCheckout, PermissionCatalog.UsersManage }
        });
        (await _client.SendAsync(grantUsersManageReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        int currentTokenVersion;
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            currentTokenVersion = await db.Users.IgnoreQueryFilters()
                .Where(u => u.Id == _workerUserId)
                .Select(u => u.TokenVersion)
                .FirstAsync();
        }

        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (staleOwnerToken, _) = jwt.IssueAccessToken(
            _workerUserId, _tenantId, allBranches: true, branchIds: new[] { _shopB01Id },
            permissions: new[] { PermissionCatalog.UsersManage }, tokenVersion: currentTokenVersion, isOwner: true, deviceId: "cross-shop-device");

        var escalateReq = new HttpRequestMessage(HttpMethod.Post, $"/api/users/{_workerUserId}/roles");
        escalateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleOwnerToken);
        escalateReq.Content = JsonContent.Create(new { roleId = _ownerRoleId });
        (await _client.SendAsync(escalateReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var createOwnerReq = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        createOwnerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleOwnerToken);
        createOwnerReq.Content = JsonContent.Create(new
        {
            email = $"escalate-{Guid.NewGuid():N}@worker.example",
            displayName = "Escalated Owner",
            password = WorkerPassword,
            initialRoleId = _ownerRoleId,
            initialBranchId = _shopB01Id
        });
        (await _client.SendAsync(createOwnerReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
