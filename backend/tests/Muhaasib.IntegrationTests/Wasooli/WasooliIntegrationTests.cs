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
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Wasooli;
using Muhaasib.Application.Wasooli.Assignments.CreateWasooliAssignments;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Wasooli;

[Collection("postgres")]
public class WasooliIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _shopAId = Guid.NewGuid();
    private readonly Guid _shopBId = Guid.NewGuid();
    private readonly Guid _godownId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _worker1Id = Guid.NewGuid();
    private readonly Guid _worker2Id = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _customer1Id = Guid.NewGuid();
    private readonly Guid _customer2Id = Guid.NewGuid();
    private readonly Guid _unassignedCustomerId = Guid.NewGuid();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public WasooliIntegrationTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Wasooli #10 Tenant", subdomain: "ws10-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var shopA = Branch.Create(_tenantId, "SA1", "Shop A", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(shopA, _shopAId);
        var shopB = Branch.Create(_tenantId, "SB1", "Shop B", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(shopB, _shopBId);
        var godown = Branch.Create(_tenantId, "GD1", "Central Godown", locationType: LocationTypeCodes.Godown, maintainsCashBalance: false);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(godown, _godownId);
        db.Branches.AddRange(shopA, shopB, godown);

        var c1 = Customer.Create(_tenantId, "Ramesh Traders", "9800000001", gstin: null, address: "MG Road, Shop 12");
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(c1, _customer1Id);
        var c2 = Customer.Create(_tenantId, "Suresh Electronics", "9800000002", gstin: null, address: "Station Road");
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(c2, _customer2Id);
        var c3 = Customer.Create(_tenantId, "Unassigned Customer", "9800000003", gstin: null, address: "Market Lane");
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(c3, _unassignedCustomerId);
        db.Customers.AddRange(c1, c2, c3);

        // Give customer 1 ₹4,000 opening udhaar across Shop A (₹2,500) and Shop B (₹1,500)
        var today = new DateOnly(2026, 12, 22);
        db.CustomerLedgerEntries.AddRange(
            CustomerLedgerEntry.CreateDebit(_tenantId, _customer1Id, null, CustomerLedgerEntryType.OpeningBalance, 2500m, _shopAId, today, "OB-1A"),
            CustomerLedgerEntry.CreateDebit(_tenantId, _customer1Id, null, CustomerLedgerEntryType.OpeningBalance, 1500m, _shopBId, today, "OB-1B"),
            CustomerLedgerEntry.CreateDebit(_tenantId, _customer2Id, null, CustomerLedgerEntryType.OpeningBalance, 2000m, _shopAId, today, "OB-2A"));

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        db.Roles.Add(ownerRole);
        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));

        var workerRole = Role.Create(_tenantId, "Worker", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.Add(workerRole);
        foreach (var perm in StandardRoles.DefaultWorkerPermissions)
            db.RolePermissions.Add(RolePermission.Create(_workerRoleId, perm));

        var owner = User.Create(_tenantId, "owner10@test.com", passwordHash, "Owner Ten");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker1 = User.Create(_tenantId, "worker10a@test.com", passwordHash, "Raju Collector");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker1, _worker1Id);
        var worker2 = User.Create(_tenantId, "worker10b@test.com", passwordHash, "Imran Collector");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker2, _worker2Id);
        db.Users.AddRange(owner, worker1, worker2);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerId, _shopAId, isDefault: true),
            UserBranch.Create(_worker1Id, _shopAId, isDefault: true),
            UserBranch.Create(_worker2Id, _shopBId, isDefault: true));

        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantId, "owner10-dev", "Owner Phone", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, "worker10a-dev", "Raju Phone", DevicePlatform.Android, _worker1Id, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, "worker10b-dev", "Imran Phone", DevicePlatform.Android, _worker2Id, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES " +
            "(@oId, @oRole, NULL), (@w1Id, @wRole, @saId), (@w2Id, @wRole, @sbId);", conn);
        cmd.Parameters.AddWithValue("oId", _ownerId);
        cmd.Parameters.AddWithValue("oRole", _ownerRoleId);
        cmd.Parameters.AddWithValue("w1Id", _worker1Id);
        cmd.Parameters.AddWithValue("w2Id", _worker2Id);
        cmd.Parameters.AddWithValue("wRole", _workerRoleId);
        cmd.Parameters.AddWithValue("saId", _shopAId);
        cmd.Parameters.AddWithValue("sbId", _shopBId);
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
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password123!" });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await loginResp.Content.ReadAsStringAsync());
        var token = doc.RootElement.GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add("X-Branch-Id", (branchId ?? _shopAId).ToString());
        return client;
    }

    private static HttpRequestMessage WithIdempotency(HttpMethod method, string url, object body, string? key = null)
    {
        var req = new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body)
        };
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString("N"));
        return req;
    }

    [Fact]
    public async Task EndToEnd_Wasooli_Assignments_Collections_Deposits_DirectEntry_Report_AppendOnly_And_Backup()
    {
        var owner = await CreateClientAsync("owner10@test.com", "owner10-dev", _shopAId);
        var worker1 = await CreateClientAsync("worker10a@test.com", "worker10a-dev", _shopAId);
        var worker2 = await CreateClientAsync("worker10b@test.com", "worker10b-dev", _shopBId);

        // 1. Owner assigns customer 1 to worker 1 (cross-shop, target ₹2,000) and customer 2 to worker 2
        var assignResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/assignments",
            new CreateWasooliAssignmentsBody(_worker1Id, new[]
            {
                new WasooliAssignmentItemInput(_customer1Id, BranchId: null, TargetAmount: 2000m, Notes: "Priority visit")
            })));
        assignResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdAssignments = (await assignResp.Content.ReadFromJsonAsync<List<WasooliAssignmentDto>>(JsonOpts))!;
        createdAssignments.Should().HaveCount(1);
        var assignment1 = createdAssignments[0];
        assignment1.CustomerName.Should().Be("Ramesh Traders");
        assignment1.CustomerPhone.Should().Be("9800000001");
        assignment1.CustomerAddress.Should().Be("MG Road, Shop 12");
        assignment1.ConsolidatedOutstandingBalance.Should().Be(4000m);
        assignment1.TargetAmount.Should().Be(2000m);
        assignment1.RemainingTargetAmount.Should().Be(2000m);

        // Duplicate active assignment rejected
        var dupAssignResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/assignments",
            new CreateWasooliAssignmentsBody(_worker1Id, new[]
            {
                new WasooliAssignmentItemInput(_customer1Id, BranchId: null, TargetAmount: 500m)
            })));
        dupAssignResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var assign2Resp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/assignments",
            new CreateWasooliAssignmentsBody(_worker2Id, new[]
            {
                new WasooliAssignmentItemInput(_customer2Id, BranchId: _shopAId, TargetAmount: 1000m)
            })));
        assign2Resp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 2. Worker 1 sees ONLY their own assignment; requesting worker 2's assignments/ledger/report is 403
        var w1List = (await worker1.GetFromJsonAsync<PagedResult<WasooliAssignmentDto>>("/api/wasooli/assignments", JsonOpts))!;
        w1List.Items.Should().ContainSingle();
        w1List.Items.Should().OnlyContain(a => a.CustomerId == _customer1Id && a.WorkerUserId == _worker1Id);
        // Huge page number safely returns empty page instead of overflowing int multiplication
        var hugePage = (await worker1.GetFromJsonAsync<PagedResult<WasooliAssignmentDto>>("/api/wasooli/assignments?page=99999999&pageSize=50", JsonOpts))!;
        hugePage.Items.Should().BeEmpty();
        hugePage.TotalCount.Should().Be(1);
        // Null item in bulk assignment request returns 400 validation error
        var nullItemResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/assignments",
            new { workerUserId = _worker1Id, items = new object?[] { null } }));
        nullItemResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await worker1.GetAsync($"/api/wasooli/assignments?workerUserId={_worker2Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await worker1.GetAsync($"/api/wasooli/cash-ledger?workerUserId={_worker2Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await worker1.GetAsync($"/api/wasooli/reports/workers?workerUserId={_worker2Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Worker 1 cannot collect from unassigned customer
        var unassignedResp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections",
            new RecordWasooliCollectionBody(_unassignedCustomerId, 100m, "Cash", _shopAId)));
        unassignedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Spec example: worker 1 declares ₹1,500 cash collected (with idempotency replay)
        var collectKey = Guid.NewGuid().ToString("D");
        var col1Resp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections",
            new RecordWasooliCollectionBody(_customer1Id, 1500m, "Cash", _shopAId, assignment1.Id, "RCPT-1", "Collected morning"), collectKey));
        col1Resp.StatusCode.Should().Be(HttpStatusCode.Created, await col1Resp.Content.ReadAsStringAsync());
        var col1 = (await col1Resp.Content.ReadFromJsonAsync<WasooliCollectionDto>(JsonOpts))!;
        col1.AffectsWorkerCashInHand.Should().BeTrue();
        col1.WorkerCashInHandAfter.Should().Be(1500m);
        col1.CustomerConsolidatedBalanceAfter.Should().Be(2500m);

        var col1Replay = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections",
            new RecordWasooliCollectionBody(_customer1Id, 1500m, "Cash", _shopAId, assignment1.Id, "RCPT-1", "Collected morning"), collectKey));
        col1Replay.StatusCode.Should().Be(HttpStatusCode.Created);
        var col1ReplayDto = (await col1Replay.Content.ReadFromJsonAsync<WasooliCollectionDto>(JsonOpts))!;
        col1ReplayDto.CollectionId.Should().Be(col1.CollectionId);

        // Customer ledger balance reduced to ₹2,500 (₹4,000 - ₹1,500)
        var custBalance = (await owner.GetFromJsonAsync<CustomerBalanceSummaryDto>($"/api/customers/{_customer1Id}/balance-summary", JsonOpts))!;
        custBalance.OutstandingBalance.Should().Be(2500m);

        // Non-cash UPI collection (₹500) reduces customer balance to ₹2,000 WITHOUT inflating worker cash-in-hand
        var upiResp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections",
            new RecordWasooliCollectionBody(_customer1Id, 500m, "UPI", _shopBId, assignment1.Id, "UPI-123")));
        upiResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var upiCol = (await upiResp.Content.ReadFromJsonAsync<WasooliCollectionDto>(JsonOpts))!;
        upiCol.AffectsWorkerCashInHand.Should().BeFalse();
        upiCol.WorkerCashInHandAfter.Should().Be(1500m);
        upiCol.CustomerConsolidatedBalanceAfter.Should().Be(2000m);

        // Worker assignment view reflects updated outstanding & payment history
        var w1Detail = (await worker1.GetFromJsonAsync<WasooliAssignmentDto>($"/api/wasooli/assignments/{assignment1.Id}", JsonOpts))!;
        w1Detail.CollectedAgainstAssignment.Should().Be(2000m);
        w1Detail.RemainingTargetAmount.Should().Be(0m);
        w1Detail.RecentPayments.Should().HaveCount(2);

        // 4. Deposit at godown rejected (non-cash location)
        var godownDeposit = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(1000m, _godownId)));
        godownDeposit.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Deposit exceeding cash-in-hand rejected
        var tooBigDeposit = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(1600m, _shopAId)));
        tooBigDeposit.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Spec example: worker 1 deposits ₹1,000 at Shop A
        var dep1Resp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(1000m, _shopAId, Notes: "Afternoon handover")));
        dep1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dep1 = (await dep1Resp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;
        dep1.Status.Should().Be(WasooliDepositStatus.PendingVerification);
        dep1.WorkerCashInHandAfter.Should().Be(1500m); // pending does not clear worker cash yet

        // Double-submit exceeding remaining available (1500 - 1000 = 500) rejected
        var excessPending = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(600m, _shopAId)));
        excessPending.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Worker cannot verify own deposit
        var selfVerify = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{dep1.Id}/verify",
            new VerifyWasooliDepositBody(1000m)));
        selfVerify.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner verifies ₹1,000 -> ₹500 remains in worker cash-in-hand!
        var verify1Resp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{dep1.Id}/verify",
            new VerifyWasooliDepositBody(1000m, "Counted and received", dep1.RowVersion)));
        verify1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var verify1 = (await verify1Resp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;
        verify1.Status.Should().Be(WasooliDepositStatus.Verified);
        verify1.VerifiedAmount.Should().Be(1000m);
        verify1.DiscrepancyAmount.Should().Be(0m);
        verify1.WorkerCashInHandAfter.Should().Be(500m);

        // 5. Shortfall deposit: worker submits ₹300, owner counts ₹250
        var dep2Resp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(300m, _shopAId)));
        dep2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dep2 = (await dep2Resp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;

        var noReasonShortfall = await owner.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{dep2.Id}/verify",
            new VerifyWasooliDepositBody(250m)));
        noReasonShortfall.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var verify2Resp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{dep2.Id}/verify",
            new VerifyWasooliDepositBody(250m, "₹50 short in bundle")));
        verify2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var verify2 = (await verify2Resp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;
        verify2.VerifiedAmount.Should().Be(250m);
        verify2.DiscrepancyAmount.Should().Be(50m);
        verify2.WorkerCashInHandAfter.Should().Be(250m);

        // 6. Rejected deposit: worker submits ₹100, owner rejects -> cash-in-hand unchanged (₹250)
        var dep3Resp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(100m, _shopAId)));
        dep3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dep3 = (await dep3Resp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;

        var rejectResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{dep3.Id}/reject",
            new RejectWasooliDepositBody("Bundle never handed over")));
        rejectResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rejected = (await rejectResp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;
        rejected.Status.Should().Be(WasooliDepositStatus.Rejected);
        rejected.WorkerCashInHandAfter.Should().Be(250m);

        // 7. Owner direct entry: worker 2 denied; owner succeeds with attribution and immediate handover
        var workerDirect = await worker2.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections/direct-entry",
            new RecordDirectOwnerCollectionBody(_worker2Id, _customer2Id, 400m, "Cash", _shopBId)));
        workerDirect.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var directResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections/direct-entry",
            new RecordDirectOwnerCollectionBody(_worker2Id, _customer2Id, 400m, "Cash", _shopBId, DepositImmediately: true, Reference: "DIRECT-1", Notes: "Handed directly to owner")));
        directResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var direct = (await directResp.Content.ReadFromJsonAsync<WasooliCollectionDto>(JsonOpts))!;
        direct.Source.Should().Be(WasooliCollectionSource.OwnerDirectEntry);
        direct.EnteredByUserId.Should().Be(_ownerId);
        direct.WorkerUserId.Should().Be(_worker2Id);
        direct.DirectDepositId.Should().NotBeNull();
        direct.WorkerCashInHandAfter.Should().Be(0m);
        direct.CustomerConsolidatedBalanceAfter.Should().Be(1600m);

        // 8. Worker-wise report verifies disclaimer, labels, collected, deposited, cash-in-hand, discrepancies
        var report = (await owner.GetFromJsonAsync<WasooliWorkerReportDto>("/api/wasooli/reports/workers", JsonOpts))!;
        report.CollectionBasisLabel.Should().Be(WasooliReportLabels.CollectionBasisLabel);
        report.Disclaimer.Should().Contain("cannot detect undeclared physical cash");

        var r1 = report.Workers.Single(w => w.WorkerUserId == _worker1Id);
        r1.DeclaredCashCollected.Should().Be(1500m);
        r1.NonCashCollected.Should().Be(500m);
        r1.TotalRecordedCollected.Should().Be(2000m);
        r1.VerifiedCashDeposited.Should().Be(1250m);
        r1.RejectedDepositAmount.Should().Be(100m);
        r1.DepositShortfallDiscrepancy.Should().Be(50m);
        r1.CashInHandAsOfNow.Should().Be(250m);

        var r2 = report.Workers.Single(w => w.WorkerUserId == _worker2Id);
        r2.OwnerDirectCashCollected.Should().Be(400m);
        r2.VerifiedCashDeposited.Should().Be(400m);
        r2.CashInHandAsOfNow.Should().Be(0m);

        // 9. Append-only enforcement on storeos_app role (separate transactions so the first 42501 doesn't abort the second)
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using (var tx1 = await appConn.BeginTransactionAsync())
            {
                await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tId, true);", appConn, tx1))
                {
                    setCmd.Parameters.AddWithValue("tId", _tenantId.ToString());
                    await setCmd.ExecuteScalarAsync();
                }

                var updateCol = async () =>
                {
                    await using var cmd = new NpgsqlCommand("UPDATE public.wasooli_collections SET amount = 1;", appConn, tx1);
                    await cmd.ExecuteNonQueryAsync();
                };
                await updateCol.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "42501");
                await tx1.RollbackAsync();
            }

            await using (var tx2 = await appConn.BeginTransactionAsync())
            {
                await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tId, true);", appConn, tx2))
                {
                    setCmd.Parameters.AddWithValue("tId", _tenantId.ToString());
                    await setCmd.ExecuteScalarAsync();
                }

                var deleteLedger = async () =>
                {
                    await using var cmd = new NpgsqlCommand("DELETE FROM public.wasooli_worker_cash_ledger_entries;", appConn, tx2);
                    await cmd.ExecuteNonQueryAsync();
                };
                await deleteLedger.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "42501");
                await tx2.RollbackAsync();
            }
        }

        // 10. Backup export & restore roundtrip preserves all 4 wasooli tables
        var exportResp = await owner.PostAsync("/api/tenant/export", null);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var backupDto = (await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts))!;
        backupDto.WasooliAssignments.Should().HaveCount(2);
        backupDto.WasooliCollections.Should().HaveCount(3);
        backupDto.WasooliDeposits.Should().HaveCount(4);
        backupDto.WorkerCashLedgerEntries.Should().HaveCount(5);

        var importResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/tenant/import", backupDto));
        importResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var importResult = (await importResp.Content.ReadFromJsonAsync<ImportResultDto>(JsonOpts))!;
        importResult.Success.Should().BeTrue(importResult.ErrorMessage);
        importResult.RecordCounts["wasooli_assignments"].Should().Be(2);
        importResult.RecordCounts["wasooli_collections"].Should().Be(3);
        importResult.RecordCounts["wasooli_deposits"].Should().Be(4);
        importResult.RecordCounts["wasooli_worker_cash_ledger_entries"].Should().Be(5);

        // Verify live worker report matches after restore
        var restoredReport = (await owner.GetFromJsonAsync<WasooliWorkerReportDto>("/api/wasooli/reports/workers", JsonOpts))!;
        var rr1 = restoredReport.Workers.Single(w => w.WorkerUserId == _worker1Id);
        rr1.CashInHandAsOfNow.Should().Be(250m);
        rr1.DepositShortfallDiscrepancy.Should().Be(50m);

        // Malformed null row rejected cleanly before deleting tenant data
        var badBackup = backupDto with { WasooliDeposits = new object?[] { null }! };
        var badImportResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/tenant/import", badBackup));
        badImportResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Missing ledger postings rejected cleanly before deleting tenant data
        var missingLedgerBackup = backupDto with { WorkerCashLedgerEntries = Array.Empty<object>() };
        var missingLedgerResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/tenant/import", missingLedgerBackup));
        missingLedgerResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ManageOnly_Role_And_BranchScoped_Deposit_Decision_Are_Enforced()
    {
        var passwordHash = _hasher.Hash("Password123!");
        var manageOnlyRoleId = Guid.NewGuid();
        var manageOnlyUserId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var role = Role.Create(_tenantId, "ShopAManager", isOwner: false);
            typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, manageOnlyRoleId);
            db.Roles.Add(role);
            db.RolePermissions.Add(RolePermission.Create(manageOnlyRoleId, PermissionCatalog.WasooliManage));

            var manager = User.Create(_tenantId, "mgr-shopa@test.com", passwordHash, "Shop A Manager");
            typeof(User).GetProperty(nameof(User.Id))!.SetValue(manager, manageOnlyUserId);
            db.Users.Add(manager);
            db.UserBranches.Add(UserBranch.Create(manageOnlyUserId, _shopAId, isDefault: true));
            db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "mgra-dev", "Mgr A Phone", DevicePlatform.Android, manageOnlyUserId, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, @bId);", conn);
            cmd.Parameters.AddWithValue("uId", manageOnlyUserId);
            cmd.Parameters.AddWithValue("rId", manageOnlyRoleId);
            cmd.Parameters.AddWithValue("bId", _shopAId);
            await cmd.ExecuteNonQueryAsync();
        }

        var owner = await CreateClientAsync("owner10@test.com", "owner10-dev", _shopAId);
        var worker1 = await CreateClientAsync("worker10a@test.com", "worker10a-dev", _shopAId);
        var mgrA = await CreateClientAsync("mgr-shopa@test.com", "mgra-dev", _shopAId);

        // Manage-only role (without wasooli:collect) can list assignments & record collection
        var assignResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/assignments",
            new CreateWasooliAssignmentsBody(_worker1Id, new[]
            {
                new WasooliAssignmentItemInput(_customer1Id, _shopAId, TargetAmount: 1000m)
            })));
        assignResp.StatusCode.Should().Be(HttpStatusCode.Created);

        (await mgrA.GetAsync("/api/wasooli/assignments")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await mgrA.GetAsync("/api/wasooli/collections")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await mgrA.GetAsync("/api/wasooli/deposits")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await mgrA.GetAsync("/api/wasooli/cash-ledger")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await mgrA.GetAsync("/api/wasooli/reports/workers")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Worker collects ₹1,000 and submits deposit at Shop B
        (await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections",
            new RecordWasooliCollectionBody(_customer1Id, 1000m, "Cash", _shopAId))))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var depBResp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(500m, _shopBId)));
        depBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var depB = (await depBResp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;

        // Shop A-scoped delegate cannot verify or reject Shop B's deposit
        var crossVerify = await mgrA.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{depB.Id}/verify",
            new VerifyWasooliDepositBody(500m)));
        crossVerify.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var crossReject = await mgrA.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{depB.Id}/reject",
            new RejectWasooliDepositBody("Not my branch")));
        crossReject.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Concurrent_Deposit_Verification_Only_Succeeds_Once_And_Preserves_Cash_In_Hand()
    {
        var owner = await CreateClientAsync("owner10@test.com", "owner10-dev", _shopAId);
        var worker1 = await CreateClientAsync("worker10a@test.com", "worker10a-dev", _shopAId);

        var assignResp = await owner.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/assignments",
            new CreateWasooliAssignmentsBody(_worker1Id, new[]
            {
                new WasooliAssignmentItemInput(_customer1Id, _shopAId, TargetAmount: 1000m)
            })));
        assignResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var colResp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/collections",
            new RecordWasooliCollectionBody(_customer1Id, 1000m, "Cash", _shopAId)));
        colResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var depResp = await worker1.SendAsync(WithIdempotency(HttpMethod.Post, "/api/wasooli/deposits",
            new SubmitWasooliDepositBody(800m, _shopAId)));
        depResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dep = (await depResp.Content.ReadFromJsonAsync<WasooliDepositDto>(JsonOpts))!;

        var task1 = owner.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{dep.Id}/verify",
            new VerifyWasooliDepositBody(800m, "Count A", dep.RowVersion)));
        var task2 = owner.SendAsync(WithIdempotency(HttpMethod.Post, $"/api/wasooli/deposits/{dep.Id}/verify",
            new VerifyWasooliDepositBody(800m, "Count B", dep.RowVersion)));

        var results = await Task.WhenAll(task1, task2);
        results.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        results.Count(r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity).Should().Be(1);

        var ledger = (await worker1.GetFromJsonAsync<WorkerCashLedgerResultDto>("/api/wasooli/cash-ledger", JsonOpts))!;
        ledger.CurrentCashInHand.Should().Be(200m);
        ledger.Entries.Should().HaveCount(2);
    }

    [Fact]
    public async Task List_Workers_Requires_Manage_Permission_And_Excludes_Inactive_By_Default()
    {
        var inactiveUserId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var inactive = User.Create(_tenantId, "inactive10@test.com", _hasher.Hash("Password123!"), "Inactive Collector");
            typeof(User).GetProperty(nameof(User.Id))!.SetValue(inactive, inactiveUserId);
            inactive.Deactivate();
            db.Users.Add(inactive);
            await db.SaveChangesAsync();
        }

        var owner = await CreateClientAsync("owner10@test.com", "owner10-dev", _shopAId);
        var worker1 = await CreateClientAsync("worker10a@test.com", "worker10a-dev", _shopAId);

        (await worker1.GetAsync("/api/wasooli/workers")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var activeResp = await owner.GetAsync("/api/wasooli/workers");
        activeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var activeWorkers = (await activeResp.Content.ReadFromJsonAsync<List<WasooliWorkerOptionDto>>(JsonOpts))!;
        activeWorkers.Select(w => w.Id).Should().Contain(new[] { _ownerId, _worker1Id, _worker2Id });
        activeWorkers.Select(w => w.Id).Should().NotContain(inactiveUserId);
        activeWorkers.Should().AllSatisfy(w => w.IsActive.Should().BeTrue());

        var allResp = await owner.GetAsync("/api/wasooli/workers?includeInactive=true");
        allResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var allWorkers = (await allResp.Content.ReadFromJsonAsync<List<WasooliWorkerOptionDto>>(JsonOpts))!;
        allWorkers.Should().Contain(w => w.Id == inactiveUserId && !w.IsActive);
    }
}
