using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;
using Muhaasib.Application.Inventory.Transfers.GetTransferById;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;
using Muhaasib.Application.Inventory.Transfers.TransferOut;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Inventory;

namespace Muhaasib.IntegrationTests.Inventory;

[Collection("postgres")]
public class BranchTransferTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _branchCId = Guid.NewGuid();

    private readonly Guid _userAId = Guid.NewGuid();
    private readonly Guid _userBId = Guid.NewGuid();
    private readonly Guid _userCId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();

    private Guid _prodPhoneId;
    private const string TargetImei = "358888001234567";

    public BranchTransferTests(PostgresTestFixture fixture)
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
        var passwordHash = _hasher.Hash("Password123!");

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Transfer Test Tenant", subdomain: "trf-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "TA1", "Branch A");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "TB1", "Branch B");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        var branchC = Branch.Create(_tenantId, "TC1", "Branch C");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchC, _branchCId);
        db.Branches.Add(branchC);

        var product = Product.Create(_tenantId, "Transfer Cooker", "Pressure Cooker", 8000m, 6000m, 18m, "76151011");
        db.Products.Add(product);
        _prodPhoneId = product.Id;

        // Seed stock at Branch A = 10, Branch B = 0, Branch C = 0
        var invA = BranchInventory.Create(_tenantId, _branchAId, _prodPhoneId);
        invA.IncreaseStock(10, 70000m);
        db.BranchInventories.Add(invA);

        var pool = InventoryCostPool.Create(_tenantId, _prodPhoneId, null, 70000m, 10, DateTimeOffset.UtcNow);
        db.InventoryCostPools.Add(pool);

        // Seed 1 InStock IMEI at Branch A
        var imei = InventoryImei.Create(_tenantId, _branchAId, _prodPhoneId, null, TargetImei, new DateOnly(2026, 10, 1), 70000m);
        db.InventoryImeis.Add(imei);

        var role = Role.Create(_tenantId, "TransferManager");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);

        var perm = RolePermission.Create(_roleId, "inventory:manage");
        db.RolePermissions.Add(perm);

        // User A (assigned to branch A)
        var userA = User.Create(_tenantId, "usera@trftest.com", passwordHash, "User A");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(userA, _userAId);
        db.Users.Add(userA);
        db.UserBranches.Add(UserBranch.Create(_userAId, _branchAId, isDefault: true));

        // User B (assigned to branch B)
        var userB = User.Create(_tenantId, "userb@trftest.com", passwordHash, "User B");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(userB, _userBId);
        db.Users.Add(userB);
        db.UserBranches.Add(UserBranch.Create(_userBId, _branchBId, isDefault: true));

        // User C (assigned to branch C)
        var userC = User.Create(_tenantId, "userc@trftest.com", passwordHash, "User C");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(userC, _userCId);
        db.Users.Add(userC);
        db.UserBranches.Add(UserBranch.Create(_userCId, _branchCId, isDefault: true));

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "test-device", "Test Device", DevicePlatform.Web, _userAId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES " +
            "(@uA, @rId, @bA), " +
            "(@uB, @rId, @bB), " +
            "(@uC, @rId, @bC);", conn);
        cmd.Parameters.AddWithValue("uA", _userAId);
        cmd.Parameters.AddWithValue("uB", _userBId);
        cmd.Parameters.AddWithValue("uC", _userCId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        cmd.Parameters.AddWithValue("bA", _branchAId);
        cmd.Parameters.AddWithValue("bB", _branchBId);
        cmd.Parameters.AddWithValue("bC", _branchCId);
        await cmd.ExecuteNonQueryAsync();

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM user_role_assignments WHERE user_id IN (@uA, @uB, @uC); " +
            "DELETE FROM user_branches WHERE user_id IN (@uA, @uB, @uC); " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE id IN (@uA, @uB, @uC); " +
            "DELETE FROM role_permissions WHERE role_id = @rId; " +
            "DELETE FROM roles WHERE id = @rId; " +
            "DELETE FROM inventory_transfer_discrepancies WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfer_receipts WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfers WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_pools WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_imeis WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_movements WHERE tenant_id = @tId; " +
            "DELETE FROM branch_inventory WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE id IN (@bA, @bB, @bC); " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("uA", _userAId);
        cmd.Parameters.AddWithValue("uB", _userBId);
        cmd.Parameters.AddWithValue("uC", _userCId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        cmd.Parameters.AddWithValue("bA", _branchAId);
        cmd.Parameters.AddWithValue("bB", _branchBId);
        cmd.Parameters.AddWithValue("bC", _branchCId);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken(Guid userId, Guid branchId)
    {
        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwtService.IssueAccessToken(
            userId, _tenantId, allBranches: false, new[] { branchId }, new[] { "inventory:manage" }, tokenVersion: 1, deviceId: "test-device");
        return token;
    }

    private class TestAccessScope : IAccessScope
    {
        public Guid TenantId { get; init; }
        public bool HasTenantContext => TenantId != Guid.Empty;
        public Guid UserId { get; init; }
        public IReadOnlySet<Guid> BranchIds { get; init; } = new HashSet<Guid>();
        public bool AllBranches => false;
        public IReadOnlySet<string> Permissions => new HashSet<string> { "inventory:manage" };
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;

        public bool HasBranchAccess(Guid branchId) => BranchIds.Contains(branchId);
        public bool HasPermission(string permissionCode) => true;
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    [Fact]
    public async Task CompleteTransferLifecycle_TransfersStockAndImeis_PreservingTenantWideTotal()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        // Measure initial tenant-wide stock
        decimal initialTenantStock;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            initialTenantStock = await db.BranchInventories.IgnoreQueryFilters()
                .Where(bi => bi.TenantId == _tenantId && bi.ProductId == _prodPhoneId)
                .SumAsync(bi => bi.StockQty);
        }
        initialTenantStock.Should().Be(10);

        var tokenA = IssueToken(_userAId, _branchAId);
        var tokenB = IssueToken(_userBId, _branchBId);
        var tokenC = IssueToken(_userCId, _branchCId);

        // 1. Transfer Out 2 phones (including 1 IMEI) from Branch A to Branch B
        var transferOutCmd = new TransferOutCommand(
            ToBranchId: _branchBId,
            ProductId: _prodPhoneId,
            Qty: 2,
            ImeiStrings: new[] { TargetImei, "NON_EXISTENT_WOULD_FAIL" }[..1]); // exactly 1 IMEI for tests or 1 phone?
        // Wait, command has Qty = 1 with TargetImei:
        var transferOut1PhoneCmd = new TransferOutCommand(
            ToBranchId: _branchBId,
            ProductId: _prodPhoneId,
            Qty: 1,
            ImeiStrings: new[] { TargetImei });

        var reqOut = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        reqOut.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqOut.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        reqOut.Content = JsonContent.Create(transferOut1PhoneCmd);

        var resOut = await _client.SendAsync(reqOut);
        resOut.StatusCode.Should().Be(HttpStatusCode.Created);

        var jsonOut = await resOut.Content.ReadFromJsonAsync<JsonElement>();
        var transferId = jsonOut.GetProperty("id").GetGuid();

        // Verify Branch A stock decreased to 9
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var invA = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchAId && bi.ProductId == _prodPhoneId);
            invA.StockQty.Should().Be(9);

            var imei = await db.InventoryImeis.IgnoreQueryFilters()
                .FirstAsync(i => i.TenantId == _tenantId && i.Imei == TargetImei);
            imei.Status.Should().Be(ImeiStatus.InTransit);
        }

        // 2. Verify InTransit IMEI is UNSELLABLE at BOTH Branch A and Branch B
        var testScopeA = new TestAccessScope { TenantId = _tenantId, UserId = _userAId, BranchIds = new HashSet<Guid> { _branchAId } };
        var interceptorA = new RlsSessionInterceptor(testScopeA);
        var optionsA = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .AddInterceptors(interceptorA)
            .Options;

        await using (var dbA = new MuhaasibDbContext(optionsA, testScopeA))
        {
            await using var txA = await dbA.Database.BeginTransactionAsync();
            var stockServiceA = new InventoryStockService(dbA, testScopeA);
            var actA = async () => await stockServiceA.LoadImeiForSaleAsync(_branchAId, TargetImei, CancellationToken.None);
            await actA.Should().ThrowAsync<DomainValidationException>()
                .Where(ex => ex.Code == "imei_not_available");
        }

        var testScopeB = new TestAccessScope { TenantId = _tenantId, UserId = _userBId, BranchIds = new HashSet<Guid> { _branchBId } };
        var interceptorB = new RlsSessionInterceptor(testScopeB);
        var optionsB = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .AddInterceptors(interceptorB)
            .Options;

        await using (var dbB = new MuhaasibDbContext(optionsB, testScopeB))
        {
            await using var txB = await dbB.Database.BeginTransactionAsync();
            var stockServiceB = new InventoryStockService(dbB, testScopeB);
            var actB = async () => await stockServiceB.LoadImeiForSaleAsync(_branchBId, TargetImei, CancellationToken.None);
            await actB.Should().ThrowAsync<DomainValidationException>()
                .Where(ex => ex.Code == "imei_not_found");
        }

        // 3. Attempt to receive transfer at WRONG branch (Branch C) -> fails with 422
        var reqWrong = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive");
        reqWrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenC);
        reqWrong.Headers.Add(BranchContextMiddleware.HeaderName, _branchCId.ToString());

        var resWrong = await _client.SendAsync(reqWrong);
        ((int)resWrong.StatusCode).Should().BeOneOf((int)HttpStatusCode.NotFound, (int)HttpStatusCode.UnprocessableEntity, (int)HttpStatusCode.Forbidden);

        // 4. Receive transfer at CORRECT branch (Branch B) -> succeeds
        var reqReceive = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive");
        reqReceive.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqReceive.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());

        var resReceive = await _client.SendAsync(reqReceive);
        var body = await resReceive.Content.ReadAsStringAsync();
        if (resReceive.StatusCode != HttpStatusCode.OK)
        {
            throw new Exception("RECEIVE ERROR: " + body);
        }

        // 5. Verify Branch B stock increased to 1, IMEI is InStock at Branch B
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var invB = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchBId && bi.ProductId == _prodPhoneId);
            invB.StockQty.Should().Be(1);

            var imei = await db.InventoryImeis.IgnoreQueryFilters()
                .FirstAsync(i => i.TenantId == _tenantId && i.Imei == TargetImei);
            imei.Status.Should().Be(ImeiStatus.InStock);
            imei.BranchId.Should().Be(_branchBId);

            var transfer = await db.InventoryTransfers.IgnoreQueryFilters().FirstAsync(t => t.Id == transferId);
            transfer.Status.Should().Be(TransferStatus.Received);
            transfer.ReceivedBy.Should().Be(_userBId);
            transfer.ReceivedAt.Should().NotBeNull();
        }

        // 6. Attempt to receive an ALREADY-received transfer -> transfer_already_received (422)
        var reqDoubleReceive = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive");
        reqDoubleReceive.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqDoubleReceive.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());

        var resDouble = await _client.SendAsync(reqDoubleReceive);
        resDouble.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var jsonDouble = await resDouble.Content.ReadFromJsonAsync<JsonElement>();
        jsonDouble.GetProperty("code").GetString().Should().Be("transfer_already_received");

        // 7. Verify TENANT-WIDE total stock is IDENTICAL before and after (Plan §10.6)
        decimal finalTenantStock;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            finalTenantStock = await db.BranchInventories.IgnoreQueryFilters()
                .Where(bi => bi.TenantId == _tenantId && bi.ProductId == _prodPhoneId)
                .SumAsync(bi => bi.StockQty);
        }
        finalTenantStock.Should().Be(initialTenantStock, because: "transfers between branches never change tenant-level total stock");
    }

    [Fact]
    public async Task WarehouseToShopTransfer_PartialAndDamagedReceipt_AndShortageClose_PreservesPooledCostAndAuditTrail()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        var tokenA = IssueToken(_userAId, _branchAId);
        var tokenB = IssueToken(_userBId, _branchBId);

        // 1. Create Draft transfer for 8 units (warehouse Branch A -> shop Branch B), then Dispatch
        var createDraftCmd = new TransferOutCommand(
            ToBranchId: _branchBId,
            ProductId: _prodPhoneId,
            Qty: 8,
            DispatchImmediately: false);

        var reqDraft = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        reqDraft.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqDraft.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        reqDraft.Content = JsonContent.Create(createDraftCmd);

        var resDraft = await _client.SendAsync(reqDraft);
        resDraft.StatusCode.Should().Be(HttpStatusCode.Created);
        var transferId = (await resDraft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Draft has not moved stock yet
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var invA = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchAId && bi.ProductId == _prodPhoneId);
            invA.StockQty.Should().Be(10);
            invA.InTransitQty.Should().Be(0);
        }

        // Dispatch transfer: moves 8 from available -> in-transit at Branch A
        var reqDispatch = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/dispatch");
        reqDispatch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqDispatch.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());

        var resDispatch = await _client.SendAsync(reqDispatch);
        resDispatch.StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var invA = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchAId && bi.ProductId == _prodPhoneId);
            invA.StockQty.Should().Be(2);
            invA.InTransitQty.Should().Be(8);
        }

        // Destination (Branch B) sees pending in-transit amount
        var reqPending = new HttpRequestMessage(HttpMethod.Get, "/api/inventory/transfers/pending");
        reqPending.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqPending.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        var resPending = await _client.SendAsync(reqPending);
        resPending.StatusCode.Should().Be(HttpStatusCode.OK);
        var pendingList = await resPending.Content.ReadFromJsonAsync<List<InventoryTransferDto>>();
        pendingList.Should().ContainSingle(t => t.Id == transferId && t.RemainingInTransitQty == 8 && t.Status == TransferStatus.Pending);

        // 2. Partial + Damaged receipt at Branch B: 4 good, 2 damaged, 2 remaining in-transit
        var reqPartial = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive");
        reqPartial.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqPartial.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        reqPartial.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        reqPartial.Content = JsonContent.Create(new
        {
            receivedQty = 4,
            damagedQty = 2,
            discrepancyReason = "2 boxes crushed during transit",
            notes = "First delivery batch"
        });

        var resPartial = await _client.SendAsync(reqPartial);
        resPartial.StatusCode.Should().Be(HttpStatusCode.OK);
        var partialResult = await resPartial.Content.ReadFromJsonAsync<ReceiveTransferResultDto>();
        partialResult!.Status.Should().Be(TransferStatus.PartiallyReceived);
        partialResult.ReceivedQty.Should().Be(4);
        partialResult.DamagedQty.Should().Be(2);
        partialResult.RemainingInTransitQty.Should().Be(2);

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var invA = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchAId && bi.ProductId == _prodPhoneId);
            invA.StockQty.Should().Be(2);
            invA.InTransitQty.Should().Be(2);

            var invB = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchBId && bi.ProductId == _prodPhoneId);
            invB.StockQty.Should().Be(4);
            invB.DamagedQty.Should().Be(2);
        }

        // 3. Close remaining 2 in-transit units as shortage discrepancy with reason
        var reqClose = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/close-discrepancy");
        reqClose.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqClose.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        reqClose.Content = JsonContent.Create(new { reason = "2 units missing on final manifest" });

        var resClose = await _client.SendAsync(reqClose);
        resClose.StatusCode.Should().Be(HttpStatusCode.OK);
        var closeResult = await resClose.Content.ReadFromJsonAsync<ReceiveTransferResultDto>();
        closeResult!.Status.Should().Be(TransferStatus.ClosedWithDiscrepancy);
        closeResult.ShortQty.Should().Be(2);
        closeResult.RemainingInTransitQty.Should().Be(0);

        // 4. Verify final per-location quantities, unchanged pooled WAC, and full audit trail
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var invA = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchAId && bi.ProductId == _prodPhoneId);
            invA.StockQty.Should().Be(2);
            invA.InTransitQty.Should().Be(0);

            var invB = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchBId && bi.ProductId == _prodPhoneId);
            invB.StockQty.Should().Be(4);
            invB.DamagedQty.Should().Be(2);
            invB.CostPrice.Should().Be(70000m);

            var pool = await db.InventoryCostPools.IgnoreQueryFilters()
                .FirstAsync(p => p.TenantId == _tenantId && p.ProductId == _prodPhoneId && p.ProductVariantId == null);
            pool.AverageUnitCost.Should().Be(70000m, because: "transfers and discrepancies must never recalculate pooled WAC");
        }

        var reqDetail = new HttpRequestMessage(HttpMethod.Get, $"/api/inventory/transfers/{transferId}");
        reqDetail.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqDetail.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        var resDetail = await _client.SendAsync(reqDetail);
        resDetail.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail = await resDetail.Content.ReadFromJsonAsync<InventoryTransferDetailDto>();
        detail!.Receipts.Should().HaveCount(1);
        detail.Discrepancies.Should().HaveCount(2);
        detail.Discrepancies.Should().Contain(d => d.DiscrepancyType == TransferDiscrepancyType.Damaged && d.Qty == 2);
        detail.Discrepancies.Should().Contain(d => d.DiscrepancyType == TransferDiscrepancyType.Shortage && d.Qty == 2);
    }

    [Fact]
    public async Task ListTransfers_FiltersByStatusDirectionAndBranch_AndDetailIncludesImeis()
    {
        var tokenA = IssueToken(_userAId, _branchAId);
        var tokenB = IssueToken(_userBId, _branchBId);
        var tokenC = IssueToken(_userCId, _branchCId);

        // 1. Create one Draft (A -> B, with TargetImei) and one Dispatched (A -> B, qty 2)
        var reqDraft = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        reqDraft.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqDraft.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        reqDraft.Content = JsonContent.Create(new TransferOutCommand(
            ToBranchId: _branchBId,
            ProductId: _prodPhoneId,
            Qty: 1,
            ImeiStrings: new[] { TargetImei },
            DispatchImmediately: false));
        var resDraft = await _client.SendAsync(reqDraft);
        resDraft.StatusCode.Should().Be(HttpStatusCode.Created);
        var draftId = (await resDraft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var reqPending = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        reqPending.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqPending.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        reqPending.Content = JsonContent.Create(new TransferOutCommand(
            ToBranchId: _branchBId,
            ProductId: _prodPhoneId,
            Qty: 2,
            DispatchImmediately: true));
        var resPending = await _client.SendAsync(reqPending);
        resPending.StatusCode.Should().Be(HttpStatusCode.Created);
        var pendingId = (await resPending.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 2. Branch A lists outgoing Draft transfers -> finds draftId only
        var reqListDraft = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/inventory/transfers?status={TransferStatus.Draft}&direction=outgoing&branchId={_branchAId}");
        reqListDraft.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqListDraft.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        var resListDraft = await _client.SendAsync(reqListDraft);
        resListDraft.StatusCode.Should().Be(HttpStatusCode.OK);
        var draftPage = await resListDraft.Content.ReadFromJsonAsync<PagedResult<InventoryTransferDto>>();
        draftPage!.Items.Should().ContainSingle(x => x.Id == draftId && x.Status == TransferStatus.Draft);

        // 3. Branch B lists incoming Pending transfers -> finds pendingId only
        var reqListIncoming = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/inventory/transfers?status={TransferStatus.Pending}&direction=incoming");
        reqListIncoming.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqListIncoming.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        var resListIncoming = await _client.SendAsync(reqListIncoming);
        resListIncoming.StatusCode.Should().Be(HttpStatusCode.OK);
        var incomingPage = await resListIncoming.Content.ReadFromJsonAsync<PagedResult<InventoryTransferDto>>();
        incomingPage!.Items.Should().ContainSingle(x => x.Id == pendingId && x.Status == TransferStatus.Pending);

        // 4. Branch C cannot query Branch A transfers or view A->B detail
        var reqForbiddenList = new HttpRequestMessage(HttpMethod.Get, $"/api/inventory/transfers?branchId={_branchAId}");
        reqForbiddenList.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenC);
        reqForbiddenList.Headers.Add(BranchContextMiddleware.HeaderName, _branchCId.ToString());
        (await _client.SendAsync(reqForbiddenList)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var reqForbiddenDetail = new HttpRequestMessage(HttpMethod.Get, $"/api/inventory/transfers/{draftId}");
        reqForbiddenDetail.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenC);
        reqForbiddenDetail.Headers.Add(BranchContextMiddleware.HeaderName, _branchCId.ToString());
        // RLS hides out-of-branch transfers (404), and handler guard returns 403 if visible
        (await _client.SendAsync(reqForbiddenDetail)).StatusCode
            .Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);

        // 5. Invalid status / direction return 422
        var reqBadStatus = new HttpRequestMessage(HttpMethod.Get, "/api/inventory/transfers?status=Unknown");
        reqBadStatus.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqBadStatus.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        (await _client.SendAsync(reqBadStatus)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var reqBadDir = new HttpRequestMessage(HttpMethod.Get, "/api/inventory/transfers?direction=sideways");
        reqBadDir.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqBadDir.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        (await _client.SendAsync(reqBadDir)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 5b. Overflowing page offset returns empty page instead of wrapping to earlier rows
        var reqOverflow = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/inventory/transfers?page=42949674&pageSize=100");
        reqOverflow.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqOverflow.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        var resOverflow = await _client.SendAsync(reqOverflow);
        resOverflow.StatusCode.Should().Be(HttpStatusCode.OK);
        var overflowPage = await resOverflow.Content.ReadFromJsonAsync<PagedResult<InventoryTransferDto>>();
        overflowPage!.Items.Should().BeEmpty();

        // 6. Transfer detail for serialized draft exposes Imeis to source branch (RLS hides InStock IMEIs from destination until dispatched)
        var reqDetailA = new HttpRequestMessage(HttpMethod.Get, $"/api/inventory/transfers/{draftId}");
        reqDetailA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqDetailA.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        var resDetailA = await _client.SendAsync(reqDetailA);
        resDetailA.StatusCode.Should().Be(HttpStatusCode.OK);
        var detailA = await resDetailA.Content.ReadFromJsonAsync<InventoryTransferDetailDto>();
        detailA!.Imeis.Should().NotBeNull();
        detailA.Imeis!.Should().ContainSingle(i => i.Imei == TargetImei && i.Status == ImeiStatus.InStock && !i.IsReceivableOnTransfer);

        // Once dispatched, IMEI becomes InTransit so destination branch sees it as receivable on this transfer
        var reqDispatch = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{draftId}/dispatch");
        reqDispatch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqDispatch.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        (await _client.SendAsync(reqDispatch)).StatusCode.Should().Be(HttpStatusCode.OK);

        var reqDetailB = new HttpRequestMessage(HttpMethod.Get, $"/api/inventory/transfers/{draftId}");
        reqDetailB.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqDetailB.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        var resDetailB = await _client.SendAsync(reqDetailB);
        resDetailB.StatusCode.Should().Be(HttpStatusCode.OK);
        var detailB = await resDetailB.Content.ReadFromJsonAsync<InventoryTransferDetailDto>();
        detailB!.Imeis.Should().NotBeNull();
        detailB.Imeis!.Should().ContainSingle(i => i.Imei == TargetImei && i.Status == ImeiStatus.InTransit && i.IsReceivableOnTransfer);

        // Receive at B and re-dispatch B -> C: original A->B transfer must NOT mark IMEI as receivable even though live status is InTransit
        var reqRecvB = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{draftId}/receive");
        reqRecvB.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqRecvB.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        (await _client.SendAsync(reqRecvB)).StatusCode.Should().Be(HttpStatusCode.OK);

        var reqRedispatch = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        reqRedispatch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        reqRedispatch.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        reqRedispatch.Content = JsonContent.Create(new TransferOutCommand(
            ToBranchId: _branchCId,
            ProductId: _prodPhoneId,
            Qty: 1,
            ImeiStrings: new[] { TargetImei },
            DispatchImmediately: true));
        (await _client.SendAsync(reqRedispatch)).StatusCode.Should().Be(HttpStatusCode.Created);

        var reqOldDetail = new HttpRequestMessage(HttpMethod.Get, $"/api/inventory/transfers/{draftId}");
        reqOldDetail.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        reqOldDetail.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        var oldDetail = await (await _client.SendAsync(reqOldDetail)).Content.ReadFromJsonAsync<InventoryTransferDetailDto>();
        oldDetail!.Imeis!.Should().ContainSingle(i => i.Imei == TargetImei && i.Status == ImeiStatus.InTransit && !i.IsReceivableOnTransfer);
    }
}
