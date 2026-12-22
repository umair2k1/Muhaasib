using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.OpeningBalances;

[Collection("postgres")]
public class OpeningBalanceIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _shopAId = Guid.NewGuid();
    private readonly Guid _godownId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _workerId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly string _subdomain;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public OpeningBalanceIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _subdomain = "ob15-" + _tenantId.ToString("N")[..8];
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IObjectStorageService>();
                services.AddSingleton<IObjectStorageService, NoOpObjectStorage>();
            });
        });
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("Password123!");
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());
        var now = DateTimeOffset.UtcNow;

        var tenant = Tenant.Create("OpeningBalance #15 Tenant", subdomain: _subdomain);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var shopA = Branch.Create(_tenantId, "S1", "Main Shop", locationType: LocationTypeCodes.Shop, maintainsCashBalance: true);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(shopA, _shopAId);
        var godown = Branch.Create(_tenantId, "G1", "Central Godown", locationType: LocationTypeCodes.Godown, maintainsCashBalance: false);
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(godown, _godownId);
        db.Branches.AddRange(shopA, godown);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Worker", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.AddRange(ownerRole, workerRole);

        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));
        foreach (var perm in StandardRoles.DefaultWorkerPermissions)
            db.RolePermissions.Add(RolePermission.Create(_workerRoleId, perm));

        var owner = User.Create(_tenantId, "owner@ob15.test", passwordHash, "Owner One");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker = User.Create(_tenantId, "worker@ob15.test", passwordHash, "Collector One");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerId);
        db.Users.AddRange(owner, worker);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerId, _shopAId, true),
            UserBranch.Create(_ownerId, _godownId, false),
            UserBranch.Create(_workerId, _shopAId, true));

        var ownerDev = Device.CreateApprovedBootstrap(_tenantId, "dev-owner-15", "Owner Phone", DevicePlatform.Android, _ownerId, now);
        var workerDev = Device.CreateApprovedBootstrap(_tenantId, "dev-worker-15", "Worker Phone", DevicePlatform.Android, _workerId, now);
        db.Devices.AddRange(ownerDev, workerDev);

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@oId, @oRole, NULL), (@wId, @wRole, NULL);", conn);
        cmd.Parameters.AddWithValue("oId", _ownerId);
        cmd.Parameters.AddWithValue("oRole", _ownerRoleId);
        cmd.Parameters.AddWithValue("wId", _workerId);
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

    private async Task<HttpClient> LoginAsync(string email, string deviceId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Device-Id", deviceId);
        client.DefaultRequestHeaders.Add("X-Branch-Id", _shopAId.ToString());
        client.DefaultRequestHeaders.Host = $"{_subdomain}.localhost";

        var resp = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password123!" });
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString()!);
        return client;
    }

    private static HttpRequestMessage WithIdem(HttpMethod method, string url, object? payload = null, string? key = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (payload is not null)
            req.Content = JsonContent.Create(payload);
        return req;
    }

    private static MultipartFormDataContent MakeFileForm(string category, string fileName, byte[] bytes, string contentType)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(category), "category");
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        return form;
    }

    [Fact]
    public async Task FullOpeningBalanceMigration_AllCategories_Validation_Duplicates_TrialBalance_SignOff_And_BackupRoundtrip()
    {
        using var owner = await LoginAsync("owner@ob15.test", "dev-owner-15");
        using var worker = await LoginAsync("worker@ob15.test", "dev-worker-15");

        var cutover = new DateOnly(2026, 4, 1);

        // 1. Worker is strictly denied (403)
        var workerStatus = await worker.GetAsync("/api/opening-balances/status");
        workerStatus.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Templates download works for CSV, single XLSX, and combined multi-sheet XLSX workbook
        var csvTpl = await owner.GetAsync("/api/opening-balances/templates/Customers?format=csv");
        csvTpl.StatusCode.Should().Be(HttpStatusCode.OK);
        (await csvTpl.Content.ReadAsStringAsync()).Should().Contain("opening_balance");

        var xlsxTpl = await owner.GetAsync("/api/opening-balances/templates/workbook");
        xlsxTpl.StatusCode.Should().Be(HttpStatusCode.OK);
        var workbookBytes = await xlsxTpl.Content.ReadAsByteArrayAsync();
        workbookBytes.Length.Should().BeGreaterThan(500);

        // 3. Configure session with entered control totals
        var configureResp = await owner.SendAsync(WithIdem(HttpMethod.Put, "/api/opening-balances/session", new
        {
            asOfDate = cutover,
            controlTotals = new[]
            {
                new { category = "Customers", enteredTotal = 15000.00m },
                new { category = "Suppliers", enteredTotal = 10000.00m },
                new { category = "Savings", enteredTotal = 2500.00m },
                new { category = "Inventory", enteredTotal = 3000.00m },   // 10 @ 100 (S1) + 10 @ 200 (G1) => pooled WAC = 150
                new { category = "ShopCash", enteredTotal = 5000.00m },
                new { category = "WorkerCash", enteredTotal = 1200.00m },
                new { category = "Bank", enteredTotal = 20000.00m },
                new { category = "Upi", enteredTotal = 3500.00m },
                new { category = "CardClearing", enteredTotal = 800.00m }
            }
        }));
        configureResp.StatusCode.Should().Be(HttpStatusCode.OK, await configureResp.Content.ReadAsStringAsync());

        // 4. Stage invalid + duplicate CSV batch -> surfaces validation errors & blocks commit; discard it
        var badCsv = """
            external_ref,name,phone,opening_balance
            C1,Ramesh,9876543210,10000.00
            C2,Ramesh Dup,9876543210,5000.00
            C3,,9999999999,-50.00
            """;
        var badStageReq = WithIdem(HttpMethod.Post, "/api/opening-balances/batches/import");
        badStageReq.Content = MakeFileForm("Customers", "bad-customers.csv", Encoding.UTF8.GetBytes(badCsv), "text/csv");
        var badStageResp = await owner.SendAsync(badStageReq);
        badStageResp.StatusCode.Should().Be(HttpStatusCode.Created, await badStageResp.Content.ReadAsStringAsync());
        var badBatch = (await badStageResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        badBatch.Summary.CanCommit.Should().BeFalse();
        badBatch.Summary.DuplicateRows.Should().Be(1);
        badBatch.Summary.InvalidRows.Should().Be(1);

        var badCommitResp = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/opening-balances/batches/{badBatch.Summary.Id}/commit"));
        badCommitResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var discardResp = await owner.PostAsync($"/api/opening-balances/batches/{badBatch.Summary.Id}/discard", null);
        discardResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Stage & commit valid Customers CSV (idempotent retry verified!)
        var custCsv = """
            external_ref,name,phone,address,labels,credit_limit,opening_balance,notes
            CUST-1,Ramesh Traders,9876543210,Main Bazaar,Wholesale;VIP,50000,10000.00,Legacy udhaar
            CUST-2,Sita Stores,9876500001,Station Road,Retail,20000,5000.00,Legacy udhaar
            """;
        var custBatch = await StageAndCommitFileAsync(owner, "Customers", "customers.csv", Encoding.UTF8.GetBytes(custCsv), "text/csv");
        custBatch.Summary.TotalAmount.Should().Be(15000.00m);

        // Retry commit with a new Idempotency-Key -> still idempotent, zero double posting!
        var retryCommit = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/opening-balances/batches/{custBatch.Summary.Id}/commit"));
        retryCommit.StatusCode.Should().Be(HttpStatusCode.OK);
        var retryDto = (await retryCommit.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        retryDto.Summary.IdempotentReplay.Should().BeTrue();

        // 6. Stage & commit Suppliers via .xlsx
        var suppXlsx = OpeningBalanceXlsxCodec.WriteWorkbook(new[]
        {
            new OpeningBalanceXlsxCodec.SheetSpec(
                "Suppliers",
                new[] { "external_ref", "name", "phone", "opening_balance", "notes" },
                new IReadOnlyList<string>[]
                {
                    new[] { "SUP-1", "Metro Distributors", "9811122233", "10000.00", "Opening payable" }
                })
        });
        var suppBatch = await StageAndCommitFileAsync(owner, "Suppliers", "suppliers.xlsx", suppXlsx, OpeningBalanceXlsxCodec.ContentType);
        suppBatch.Summary.TotalAmount.Should().Be(10000.00m);

        // 7. Stage & commit Savings (manual entry)
        var savBatch = await StageAndCommitManualAsync(owner, "Savings", new[]
        {
            new Dictionary<string, string>
            {
                ["external_ref"] = "SAV-1",
                ["customer_phone"] = "9876543210",
                ["customer_name"] = "Ramesh Traders",
                ["opening_balance"] = "2500.00",
                ["notes"] = "Opening savings liability"
            }
        });
        savBatch.Summary.TotalAmount.Should().Be(2500.00m);

        // 8. Stage & commit Inventory across Shop S1 and Godown G1 -> pooled WAC = 150.00!
        var invCsv = """
            external_ref,branch_code,sku,product_name,category,sell_price,gst_rate,qty,unit_cost,notes
            INV-1,S1,SKU-OB1,Charger 25W,Accessories,1200.00,18.00,10,100.00,Shop opening stock
            INV-2,G1,SKU-OB1,Charger 25W,Accessories,1200.00,18.00,10,200.00,Godown opening stock
            """;
        var invBatch = await StageAndCommitFileAsync(owner, "Inventory", "inventory.csv", Encoding.UTF8.GetBytes(invCsv), "text/csv");
        invBatch.Summary.TotalAmount.Should().Be(3000.00m);

        // 9. Stage & commit ShopCash, WorkerCash, Bank, Upi, CardClearing
        await StageAndCommitManualAsync(owner, "ShopCash", new[]
        {
            new Dictionary<string, string> { ["external_ref"] = "SC-1", ["branch_code"] = "S1", ["opening_balance"] = "5000.00" }
        });
        await StageAndCommitManualAsync(owner, "WorkerCash", new[]
        {
            new Dictionary<string, string> { ["external_ref"] = "WC-1", ["worker_email"] = "worker@ob15.test", ["branch_code"] = "S1", ["opening_balance"] = "1200.00" }
        });
        await StageAndCommitManualAsync(owner, "Bank", new[]
        {
            new Dictionary<string, string> { ["external_ref"] = "BK-1", ["account_code"] = "BANK-HDFC", ["account_name"] = "HDFC Current", ["bank_name"] = "HDFC", ["account_last4"] = "4321", ["opening_balance"] = "20000.00" }
        });
        await StageAndCommitManualAsync(owner, "Upi", new[]
        {
            new Dictionary<string, string> { ["external_ref"] = "UP-1", ["account_code"] = "UPI-MAIN", ["account_name"] = "Main UPI", ["upi_vpa"] = "shop@upi", ["opening_balance"] = "3500.00" }
        });

        // Before CardClearing is committed, sign-off MUST fail (reconciliation mismatch!)
        var prematureSignOff = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/sign-off", new { notes = "too early" }));
        prematureSignOff.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        await StageAndCommitManualAsync(owner, "CardClearing", new[]
        {
            new Dictionary<string, string> { ["external_ref"] = "CC-1", ["account_code"] = "CLR-CARD", ["account_name"] = "Card Clearing", ["opening_balance"] = "800.00" }
        });

        // 10. Check Reconciliation Report & Trial Balance
        var reconResp = await owner.GetAsync("/api/opening-balances/reconciliation");
        reconResp.StatusCode.Should().Be(HttpStatusCode.OK, await reconResp.Content.ReadAsStringAsync());
        var recon = (await reconResp.Content.ReadFromJsonAsync<OpeningBalanceReconciliationReportDto>(JsonOpts))!;

        recon.TrialBalance.TotalAssets.Should().Be(48500.00m);      // 15000 + 3000 + 5000 + 1200 + 20000 + 3500 + 800
        recon.TrialBalance.TotalLiabilities.Should().Be(12500.00m); // 10000 + 2500
        recon.TrialBalance.NetOpeningEquity.Should().Be(36000.00m); // 48500 - 12500
        recon.TrialBalance.TotalDebits.Should().Be(48500.00m);
        recon.TrialBalance.TotalCredits.Should().Be(48500.00m);
        recon.TrialBalance.IsBalanced.Should().BeTrue();
        recon.Categories.Should().OnlyContain(c => c.Matches);
        recon.CanSignOff.Should().BeTrue();

        // 11. Zero-difference sign-off closes onboarding (keep idempotency key to verify replay after backup restore!)
        var signOffKey = Guid.NewGuid().ToString();
        var signOffResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/sign-off", new { notes = "Matched legacy register" }, signOffKey));
        signOffResp.StatusCode.Should().Be(HttpStatusCode.OK, await signOffResp.Content.ReadAsStringAsync());
        var signedOff = (await signOffResp.Content.ReadFromJsonAsync<OpeningBalanceReconciliationReportDto>(JsonOpts))!;
        signedOff.Status.Should().Be(OpeningBalanceSessionStatus.Completed);

        // Post-signoff stage is blocked (409 Conflict)
        var afterCloseResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/batches/manual", new
        {
            category = "Customers",
            rows = new[] { new Dictionary<string, string> { ["name"] = "Late Customer", ["phone"] = "9000000000", ["opening_balance"] = "100" } }
        }));
        afterCloseResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 12. Verify database invariants: ZERO fabricated Sales/Purchases/WasooliCollections, pooled WAC = 150.00, append-only journal!
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            (await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == _tenantId)).Should().Be(0);
            (await db.Purchases.IgnoreQueryFilters().CountAsync(p => p.TenantId == _tenantId)).Should().Be(0);
            (await db.WasooliCollections.IgnoreQueryFilters().CountAsync(c => c.TenantId == _tenantId)).Should().Be(0);

            var pool = await db.InventoryCostPools.IgnoreQueryFilters().SingleAsync(p => p.TenantId == _tenantId);
            pool.TotalQty.Should().Be(20);
            pool.AverageUnitCost.Should().Be(150.00m);

            var obMovements = await db.InventoryMovements.IgnoreQueryFilters()
                .Where(m => m.TenantId == _tenantId).ToListAsync();
            obMovements.Should().HaveCount(2);
            obMovements.Should().OnlyContain(m => m.MovementType == MovementType.OpeningBalance);

            var savEntry = await db.CustomerSavingsLedgerEntries.IgnoreQueryFilters()
                .SingleAsync(e => e.TenantId == _tenantId);
            savEntry.EntryType.Should().Be(SavingsLedgerEntryType.OpeningBalance);
            savEntry.PaymentMode.Should().BeNull();
            savEntry.Credit.Should().Be(2500.00m);

            var workerEntry = await db.WorkerCashLedgerEntries.IgnoreQueryFilters()
                .SingleAsync(e => e.TenantId == _tenantId);
            workerEntry.EntryType.Should().Be(WorkerCashLedgerEntryType.OpeningBalance);
            workerEntry.CollectionId.Should().BeNull();
            workerEntry.Debit.Should().Be(1200.00m);

            var journalSum = await db.OpeningBalanceJournalEntries.IgnoreQueryFilters()
                .Where(j => j.TenantId == _tenantId)
                .GroupBy(_ => 1)
                .Select(g => new { Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
                .SingleAsync();
            journalSum.Debit.Should().Be(journalSum.Credit);
        }

        // Verify storeos_app CANNOT update/delete opening_balance_journal_entries (append-only!)
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var setTenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tId, false);", appConn);
            setTenant.Parameters.AddWithValue("tId", _tenantId.ToString());
            await setTenant.ExecuteNonQueryAsync();

            var actDelete = async () =>
            {
                await using var del = new NpgsqlCommand("DELETE FROM public.opening_balance_journal_entries;", appConn);
                await del.ExecuteNonQueryAsync();
            };
            await actDelete.Should().ThrowAsync<PostgresException>()
                .Where(ex => ex.SqlState == "42501");
        }

        // 13. Full Backup Export + Import roundtrip preserves all opening balance state AND InventoryCostPool/History
        var exportResp = await owner.PostAsync("/api/tenant/export", null);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK, await exportResp.Content.ReadAsStringAsync());
        var backup = (await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>(JsonOpts))!;
        backup.OpeningBalanceSessions.Should().NotBeNullOrEmpty();
        backup.OpeningBalanceBatches.Should().NotBeNullOrEmpty();
        backup.OpeningBalanceStagedLines.Should().NotBeNullOrEmpty();
        backup.OpeningBalanceJournalEntries.Should().NotBeNullOrEmpty();
        backup.InventoryCostPools.Should().NotBeNullOrEmpty();
        backup.InventoryCostHistories.Should().NotBeNullOrEmpty();

        // Tampered backup dropping journal entries for posted batches MUST be rejected before deleting data.
        var tamperedBackup = backup with { OpeningBalanceJournalEntries = Array.Empty<object>() };
        var tamperedResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/tenant/import", tamperedBackup));
        tamperedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tamperedResp.Content.ReadAsStringAsync()).Should().Contain("missing journal entries");

        var importResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/tenant/import", backup));
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, await importResp.Content.ReadAsStringAsync());

        // Verify InventoryCostPool and InventoryCostHistory survived restore cleanly
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var poolAfter = await db.InventoryCostPools.IgnoreQueryFilters().SingleAsync(p => p.TenantId == _tenantId);
            poolAfter.TotalQty.Should().Be(20);
            poolAfter.AverageUnitCost.Should().Be(150.00m);
            (await db.InventoryCostHistories.IgnoreQueryFilters().CountAsync(h => h.TenantId == _tenantId)).Should().Be(2);
        }

        // Retrying the signed-off request with the same Idempotency-Key after restore replays the saved response!
        var replaySignOff = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/sign-off", new { notes = "Matched legacy register" }, signOffKey));
        replaySignOff.StatusCode.Should().Be(HttpStatusCode.OK, await replaySignOff.Content.ReadAsStringAsync());

        // Re-read reconciliation after restore to confirm exact equality
        var postRestoreReconResp = await owner.GetAsync("/api/opening-balances/reconciliation");
        postRestoreReconResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var postRestoreRecon = (await postRestoreReconResp.Content.ReadFromJsonAsync<OpeningBalanceReconciliationReportDto>(JsonOpts))!;
        postRestoreRecon.Status.Should().Be(OpeningBalanceSessionStatus.Completed);
        postRestoreRecon.TrialBalance.TotalAssets.Should().Be(48500.00m);
        postRestoreRecon.TrialBalance.TotalLiabilities.Should().Be(12500.00m);
        postRestoreRecon.TrialBalance.NetOpeningEquity.Should().Be(36000.00m);
        postRestoreRecon.TrialBalance.IsBalanced.Should().BeTrue();
    }

    [Fact]
    public async Task StagingDiagnostics_OversizedRef_InvalidAddress_InventoryOverflow_And_ResolvedEntityDuplicates()
    {
        using var owner = await LoginAsync("owner@ob15.test", "dev-owner-15");

        // Pre-create one customer to test resolved-entity duplicate detection (phone vs blank phone matching same customer)
        var seedResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/batches/manual", new
        {
            category = "Customers",
            rows = new[]
            {
                new Dictionary<string, string> { ["external_ref"] = "SEED-1", ["name"] = "Asha", ["phone"] = "9811199999", ["opening_balance"] = "0" }
            }
        }));
        var seedBatch = (await seedResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        (await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/opening-balances/batches/{seedBatch.Summary.Id}/commit")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Oversized external_ref (>128), oversized address (>500), and duplicate resolved entity (different keys!) must stage cleanly with row issues
        var diagResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/batches/manual", new
        {
            category = "Customers",
            rows = new[]
            {
                new Dictionary<string, string> { ["external_ref"] = new string('R', 140), ["name"] = "Long Ref Cust", ["phone"] = "9100000001", ["address"] = new string('A', 510), ["opening_balance"] = "100" },
                new Dictionary<string, string> { ["external_ref"] = "DUP-A", ["name"] = "Asha", ["phone"] = "9811199999", ["opening_balance"] = "100" },
                new Dictionary<string, string> { ["external_ref"] = "DUP-B", ["name"] = "Asha", ["phone"] = "", ["opening_balance"] = "200" }
            }
        }));
        diagResp.StatusCode.Should().Be(HttpStatusCode.Created, await diagResp.Content.ReadAsStringAsync());
        var diagBatch = (await diagResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        diagBatch.Summary.CanCommit.Should().BeFalse();
        diagBatch.Lines[0].Issues.Should().Contain(i => i.Field == "external_ref");
        diagBatch.Lines[0].Issues.Should().Contain(i => i.Field == "address");
        diagBatch.Lines[2].IsDuplicate.Should().BeTrue();
        await owner.PostAsync($"/api/opening-balances/batches/{diagBatch.Summary.Id}/discard", null);

        // Inventory qty * unit_cost overflow stages cleanly with row diagnostic instead of throwing
        var overflowResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/batches/manual", new
        {
            category = "Inventory",
            rows = new[]
            {
                new Dictionary<string, string>
                {
                    ["external_ref"] = "OVF-1",
                    ["branch_code"] = "S1",
                    ["product_name"] = "Huge Item",
                    ["category"] = "Accessories",
                    ["sell_price"] = "100",
                    ["qty"] = "2",
                    ["unit_cost"] = OpeningBalanceLimits.MaxAmount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                }
            }
        }));
        overflowResp.StatusCode.Should().Be(HttpStatusCode.Created, await overflowResp.Content.ReadAsStringAsync());
        var overflowBatch = (await overflowResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        overflowBatch.Summary.CanCommit.Should().BeFalse();
        overflowBatch.Lines[0].Issues.Should().Contain(i => i.Field == "opening_balance");
        await owner.PostAsync($"/api/opening-balances/batches/{overflowBatch.Summary.Id}/discard", null);
    }

    [Fact]
    public async Task NegativeOpeningEquity_And_CrossBatchDuplicates_AreHandledProperly()
    {
        using var owner = await LoginAsync("owner@ob15.test", "dev-owner-15");

        var cfg = await owner.SendAsync(WithIdem(HttpMethod.Put, "/api/opening-balances/session", new
        {
            asOfDate = new DateOnly(2026, 4, 1),
            controlTotals = new[]
            {
                new { category = "Suppliers", enteredTotal = 10000.00m },
                new { category = "ShopCash", enteredTotal = 3000.00m }
            }
        }));
        cfg.StatusCode.Should().Be(HttpStatusCode.OK);

        await StageAndCommitManualAsync(owner, "Suppliers", new[]
        {
            new Dictionary<string, string> { ["external_ref"] = "S-1", ["name"] = "Big Creditor", ["phone"] = "9800001111", ["opening_balance"] = "10000.00" }
        });

        // Cross-batch duplicate supplier must be flagged and block commit
        var dupResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/batches/manual", new
        {
            category = "Suppliers",
            rows = new[]
            {
                new Dictionary<string, string> { ["external_ref"] = "S-2", ["name"] = "Big Creditor", ["phone"] = "9800001111", ["opening_balance"] = "500.00" }
            }
        }));
        dupResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dupBatch = (await dupResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        dupBatch.Summary.CanCommit.Should().BeFalse();
        dupBatch.Summary.DuplicateRows.Should().Be(1);
        await owner.PostAsync($"/api/opening-balances/batches/{dupBatch.Summary.Id}/discard", null);

        await StageAndCommitManualAsync(owner, "ShopCash", new[]
        {
            new Dictionary<string, string> { ["external_ref"] = "C-1", ["branch_code"] = "S1", ["opening_balance"] = "3000.00" }
        });

        var recon = (await (await owner.GetAsync("/api/opening-balances/reconciliation"))
            .Content.ReadFromJsonAsync<OpeningBalanceReconciliationReportDto>(JsonOpts))!;

        recon.TrialBalance.TotalAssets.Should().Be(3000.00m);
        recon.TrialBalance.TotalLiabilities.Should().Be(10000.00m);
        recon.TrialBalance.NetOpeningEquity.Should().Be(-7000.00m);
        recon.TrialBalance.TotalDebits.Should().Be(10000.00m);
        recon.TrialBalance.TotalCredits.Should().Be(10000.00m);
        recon.TrialBalance.IsBalanced.Should().BeTrue();
        recon.CanSignOff.Should().BeTrue();
    }

    private static async Task<OpeningBalanceBatchDetailDto> StageAndCommitFileAsync(
        HttpClient owner, string category, string fileName, byte[] bytes, string contentType)
    {
        var req = WithIdem(HttpMethod.Post, "/api/opening-balances/batches/import");
        req.Content = MakeFileForm(category, fileName, bytes, contentType);
        var stageResp = await owner.SendAsync(req);
        stageResp.StatusCode.Should().Be(HttpStatusCode.Created, await stageResp.Content.ReadAsStringAsync());
        var staged = (await stageResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        staged.Summary.CanCommit.Should().BeTrue($"Staging {category} failed: {JsonSerializer.Serialize(staged.Lines)}");

        var commitResp = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/opening-balances/batches/{staged.Summary.Id}/commit"));
        commitResp.StatusCode.Should().Be(HttpStatusCode.OK, await commitResp.Content.ReadAsStringAsync());
        return (await commitResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
    }

    private static async Task<OpeningBalanceBatchDetailDto> StageAndCommitManualAsync(
        HttpClient owner, string category, Dictionary<string, string>[] rows)
    {
        var stageResp = await owner.SendAsync(WithIdem(HttpMethod.Post, "/api/opening-balances/batches/manual", new
        {
            category,
            rows
        }));
        stageResp.StatusCode.Should().Be(HttpStatusCode.Created, await stageResp.Content.ReadAsStringAsync());
        var staged = (await stageResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
        staged.Summary.CanCommit.Should().BeTrue($"Staging {category} failed: {JsonSerializer.Serialize(staged.Lines)}");

        var commitResp = await owner.SendAsync(WithIdem(HttpMethod.Post, $"/api/opening-balances/batches/{staged.Summary.Id}/commit"));
        commitResp.StatusCode.Should().Be(HttpStatusCode.OK, await commitResp.Content.ReadAsStringAsync());
        return (await commitResp.Content.ReadFromJsonAsync<OpeningBalanceBatchDetailDto>(JsonOpts))!;
    }

    private sealed class NoOpObjectStorage : IObjectStorageService
    {
        public Task<string> UploadAsync(string bucket, string key, byte[] content, string contentType, CancellationToken ct)
            => Task.FromResult(key);
        public Task<StoredObject?> GetAsync(string bucket, string key, CancellationToken ct)
            => Task.FromResult<StoredObject?>(null);
        public Task DeleteAsync(string bucket, string key, CancellationToken ct)
            => Task.CompletedTask;
        public Task EnsureBucketsAsync(CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
