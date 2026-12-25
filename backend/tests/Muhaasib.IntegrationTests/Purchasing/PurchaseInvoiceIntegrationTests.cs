using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Api.Controllers;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Documents;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Purchasing;
using Muhaasib.Application.Purchasing.CreatePurchaseInvoice;
using Muhaasib.Application.Purchasing.GetPurchaseInvoices;
using Muhaasib.Application.Purchasing.ReclassifyDocument;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Jobs;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Purchasing;

[Collection("postgres")]
public class PurchaseInvoiceIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _otherTenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _workerUserId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _supplierId = Guid.NewGuid();
    private readonly Guid _paymentAccountId = Guid.NewGuid();
    private Guid _product1Id;
    private Guid _product2Id;
    private Guid _variant1Id;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public PurchaseInvoiceIntegrationTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Invoice Purchase Tenant", subdomain: "pinv-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var otherTenant = Tenant.Create("Other Tenant", subdomain: "poth-" + _otherTenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(otherTenant, _otherTenantId);
        otherTenant.Deactivate();
        db.Tenants.Add(otherTenant);

        var branch = Branch.Create(_tenantId, "PI1", "Invoice Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var p1 = Product.Create(_tenantId, "Smart Phone X", "Phones", 15000m, 10000m, 18m, "8517");
        var p2 = Product.Create(_tenantId, "Loose Almonds", "Grocery", 900m, 600m, 5m, "0802", unitOfMeasure: "kg", allowDecimalQty: true);
        db.Products.AddRange(p1, p2);
        _product1Id = p1.Id;
        _product2Id = p2.Id;

        var v1 = ProductVariant.Create(_tenantId, p1.Id, "SPX-128", "128GB Black", 15000m, 10000m);
        db.ProductVariants.Add(v1);
        _variant1Id = v1.Id;

        var supplier = Supplier.Create(_tenantId, "Metro Tech Supplies", "9876543210", "Delhi", "Electronics", null);
        typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(supplier, _supplierId);
        db.Suppliers.Add(supplier);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Buyer", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.AddRange(ownerRole, workerRole);

        db.RolePermissions.AddRange(
            RolePermission.Create(_ownerRoleId, PermissionCatalog.PurchasesManage),
            RolePermission.Create(_ownerRoleId, PermissionCatalog.InventoryManage),
            RolePermission.Create(_ownerRoleId, PermissionCatalog.ReportsProfitView),
            RolePermission.Create(_ownerRoleId, PermissionCatalog.SettingsManage),
            RolePermission.Create(_workerRoleId, PermissionCatalog.PurchasesManage),
            RolePermission.Create(_workerRoleId, PermissionCatalog.InventoryManage));

        var owner = User.Create(_tenantId, "owner@pinv.test", passwordHash, "Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerUserId);
        var worker = User.Create(_tenantId, "worker@pinv.test", passwordHash, "Worker");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerUserId);
        db.Users.AddRange(owner, worker);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerUserId, _branchId, isDefault: true),
            UserBranch.Create(_workerUserId, _branchId, isDefault: true));

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "dev-pinv", "Invoice Device", DevicePlatform.Web, _ownerUserId, DateTimeOffset.UtcNow));

        await db.FinancialAccounts.AddAsync(FinancialAccount.Rehydrate(
            _paymentAccountId, _tenantId, "BNK-PI1", "Invoice Bank", FinancialAccountType.Bank,
            null, null, "Test Bank", "9999", null, false, true, _ownerUserId, "dev-pinv",
            TimeProvider.System.GetUtcNow(), TimeProvider.System.GetUtcNow()));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@u1, @r1, NULL), (@u2, @r2, @bId);", conn);
        cmd.Parameters.AddWithValue("u1", _ownerUserId);
        cmd.Parameters.AddWithValue("r1", _ownerRoleId);
        cmd.Parameters.AddWithValue("u2", _workerUserId);
        cmd.Parameters.AddWithValue("r2", _workerRoleId);
        cmd.Parameters.AddWithValue("bId", _branchId);
        await cmd.ExecuteNonQueryAsync();

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT public.delete_tenant_data_for_restore(@t1); " +
            "SELECT public.delete_tenant_data_for_restore(@t2); " +
            "DELETE FROM idempotency_keys WHERE tenant_id IN (@t1, @t2); " +
            "DELETE FROM audit_log WHERE tenant_id IN (@t1, @t2); " +
            "DELETE FROM tenants WHERE id IN (@t1, @t2);", conn);
        cmd.Parameters.AddWithValue("t1", _tenantId);
        cmd.Parameters.AddWithValue("t2", _otherTenantId);
        await cmd.ExecuteNonQueryAsync();

        _factory.Dispose();
    }

    private HttpClient CreateAuthedClient(bool isOwner)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var perms = isOwner
            ? new[] { PermissionCatalog.PurchasesManage, PermissionCatalog.InventoryManage, PermissionCatalog.ReportsProfitView, PermissionCatalog.SettingsManage }
            : new[] { PermissionCatalog.PurchasesManage, PermissionCatalog.InventoryManage };
        var (token, _) = jwt.IssueAccessToken(
            isOwner ? _ownerUserId : _workerUserId,
            _tenantId,
            allBranches: isOwner,
            isOwner ? Array.Empty<Guid>() : new[] { _branchId },
            perms,
            tokenVersion: 1,
            deviceId: "dev-pinv");
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add(BranchContextMiddleware.HeaderName, _branchId.ToString());
        return client;
    }

    [Fact]
    public async Task MultiLineInvoice_CommitsAtomically_SingleBillAndPayment_IdempotentReplay_AndBackupRoundTrip()
    {
        using var client = CreateAuthedClient(isOwner: true);
        var idemKey = Guid.NewGuid().ToString();

        var cmd = new CreatePurchaseInvoiceCommand(
            PurchaseDate: new DateOnly(2026, 12, 20),
            Lines: new[]
            {
                new PurchaseInvoiceLineInput(_product1Id, 2m, 1000m, _variant1Id, LineDiscount: 100m, HsnCode: "8517", GstRate: 18m, IsTaxCreditable: true, Imeis: new[] { "111111111111111", "222222222222222" }),
                new PurchaseInvoiceLineInput(_product2Id, 2.5m, 400m, null, LineDiscount: 0m, HsnCode: "0802", GstRate: 5m, IsTaxCreditable: false, Unit: "kg"),
            },
            SupplierId: _supplierId,
            SupplierInvoiceNo: "  INV-ML-100  ",
            DocumentClassification: PurchaseDocumentClassification.Invoiced,
            Freight: 95m,
            PurchaseDiscount: 0m,
            NonCreditableTax: 0m,
            OtherAdjustments: 0m,
            PrintedBillTotal: 3440.00m,
            AmountPaid: 1000m,
            PaymentMode: SupplierPaymentMode.BankTransfer,
            PaymentAccountId: _paymentAccountId);

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/purchases/invoices")
        {
            Content = JsonContent.Create(cmd)
        };
        req1.Headers.Add("Idempotency-Key", idemKey);
        var res1 = await client.SendAsync(req1);
        res1.StatusCode.Should().Be(HttpStatusCode.OK, await res1.Content.ReadAsStringAsync());
        var created = (await res1.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(JsonOpts))!;

        created.Lines.Should().HaveCount(2);
        created.FinancialYear.Should().Be("26-27");
        created.Subtotal.Should().Be(2900m); // (2000 - 100) + 1000
        created.CreditableTaxTotal.Should().Be(342m); // 1900 * 18%
        created.NonCreditableTaxTotal.Should().Be(50m); // 1000 * 5%
        created.TotalLandedCost.Should().Be(3045m); // 2900 + 95 freight + 50 non-creditable tax
        created.TotalAmount.Should().Be(3387m); // 3045 + 342 ITC
        created.PrintedBillTotal.Should().Be(3440m);
        created.RoundOffVariance.Should().Be(53m);
        created.AmountPaid.Should().Be(1000m);
        created.OutstandingAmount.Should().Be(2387m);
        created.Lines.Sum(l => l.AllocatedFreight).Should().Be(95m);
        created.Lines.Sum(l => l.TotalLandedCost).Should().Be(3045m);
        created.Lines.Sum(l => l.TotalAmount).Should().Be(3387m);

        // Idempotent replay returns identical invoice without double-posting
        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/purchases/invoices")
        {
            Content = JsonContent.Create(cmd)
        };
        req2.Headers.Add("Idempotency-Key", idemKey);
        var res2 = await client.SendAsync(req2);
        res2.StatusCode.Should().Be(HttpStatusCode.OK);
        res2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
        var replayed = (await res2.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(JsonOpts))!;
        replayed.Id.Should().Be(created.Id);

        // Exactly ONE Bill + ONE Payment in supplier_transactions, ONE payment account debit
        var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using (var db = new MuhaasibDbContext(ownerOpts, new NullAccessScope()))
        {
            var txns = await db.SupplierTransactions.IgnoreQueryFilters()
                .Where(t => t.TenantId == _tenantId && t.ReferenceNo == "INV-ML-100")
                .ToListAsync();
            txns.Should().HaveCount(2);
            txns.Single(t => t.Type == SupplierTransactionType.Bill).Amount.Should().Be(3387m);
            txns.Single(t => t.Type == SupplierTransactionType.Payment).Amount.Should().Be(1000m);

            var cashEntries = await db.FinancialAccountLedgerEntries.IgnoreQueryFilters()
                .Where(e => e.TenantId == _tenantId && e.AccountId == _paymentAccountId)
                .ToListAsync();
            cashEntries.Should().HaveCount(1);
            cashEntries[0].Credit.Should().Be(1000m);

            var p2Inv = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.ProductId == _product2Id);
            p2Inv.StockQty.Should().Be(2.5m);
        }

        // Complete business ledger emits ONE entry for the invoice (no double counting across 2 lines)
        var ledgerResp = await client.GetAsync("/api/reports/business-ledger?from=2026-12-01&to=2026-12-31");
        ledgerResp.StatusCode.Should().Be(HttpStatusCode.OK, await ledgerResp.Content.ReadAsStringAsync());
        var ledger = (await ledgerResp.Content.ReadFromJsonAsync<CompleteBusinessLedgerDto>(JsonOpts))!;
        ledger.Entries.Count(e => e.ReferenceId == "INV-ML-100" && e.Classification == BusinessLedgerClassification.Purchase)
            .Should().Be(1);

        // Nightly reconciliation sweep reports ZERO drift for supplier payables
        await using (var recDb = new MuhaasibDbContext(ownerOpts, new NullAccessScope()))
        {
            using var recScope = _factory.Services.CreateScope();
            var reconJob = ActivatorUtilities.CreateInstance<ReconciliationJob>(recScope.ServiceProvider);
            var audit = new NoOpAuditWriter();
            await reconJob.ReconcileSupplierPayablesAsync(_tenantId, recDb, audit, CancellationToken.None);
            audit.Actions.Should().BeEmpty();
        }

        // Backup export & re-import round-trips header, lines, tax split, landed costs, and attachments
        TenantBackupDto backup;
        using (var scope = _factory.Services.CreateScope())
        {
            var scopedDb = scope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
            var accessScope = scope.ServiceProvider.GetRequiredService<IAccessScope>();
            var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();
            accessScope.UseAnonymousTenant(_tenantId);
            await using var tx = await scopedDb.Database.BeginTransactionAsync();
            var exporter = new ExportTenantDataHandler(scopedDb, accessScope, objectStorage: null!, clock);
            backup = await exporter.Handle(new ExportTenantDataCommand(UploadPlaintextToStorage: false), CancellationToken.None);
            backup.PurchaseInvoices.Should().NotBeNull();
            backup.PurchaseInvoices!.Length.Should().BeGreaterThanOrEqualTo(1);

            var importer = new ImportTenantDataHandler(scopedDb, accessScope);
            var importResult = await importer.Handle(new ImportTenantDataCommand(backup), CancellationToken.None);
            importResult.Success.Should().BeTrue(importResult.ErrorMessage);
            await tx.CommitAsync();
        }

        await using (var db = new MuhaasibDbContext(ownerOpts, new NullAccessScope()))
        {
            var restored = await db.PurchaseInvoices.IgnoreQueryFilters()
                .Include(pi => pi.Lines)
                .FirstOrDefaultAsync(pi => pi.TenantId == _tenantId && pi.Id == created.Id);
            restored.Should().NotBeNull();
            restored!.TotalAmount.Should().Be(3387m);
            restored.CreditableTaxTotal.Should().Be(342m);
            restored.PrintedBillTotal.Should().Be(3440m);
            restored.Lines.Should().HaveCount(2);
        }
    }

    [Fact]
    public async Task MidLineFailure_RollsBackEntireInvoiceAtomically()
    {
        using var client = CreateAuthedClient(isOwner: true);

        // Seed an active IMEI so line 2 fails on unique constraint AFTER line 1 stock would have been touched.
        var okCmd = new CreatePurchaseInvoiceCommand(
            new DateOnly(2026, 12, 20),
            new[]
            {
                new PurchaseInvoiceLineInput(_product1Id, 1m, 500m, _variant1Id, Imeis: new[] { "999999999999999" })
            },
            SupplierId: _supplierId,
            SupplierInvoiceNo: "INV-SEED-IMEI");
        (await client.PostAsJsonAsync("/api/purchases/invoices", okCmd)).StatusCode.Should().Be(HttpStatusCode.OK);

        var failingCmd = new CreatePurchaseInvoiceCommand(
            new DateOnly(2026, 12, 21),
            new[]
            {
                new PurchaseInvoiceLineInput(_product2Id, 5m, 300m, Unit: "kg"),
                new PurchaseInvoiceLineInput(_product1Id, 1m, 500m, _variant1Id, Imeis: new[] { "999999999999999" })
            },
            SupplierId: _supplierId,
            SupplierInvoiceNo: "INV-ROLLBACK-01",
            AmountPaid: 500m,
            PaymentMode: SupplierPaymentMode.BankTransfer,
            PaymentAccountId: _paymentAccountId);

        var resp = await client.PostAsJsonAsync("/api/purchases/invoices", failingCmd);
        resp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using var db = new MuhaasibDbContext(ownerOpts, new NullAccessScope());
        (await db.PurchaseInvoices.IgnoreQueryFilters().AnyAsync(pi => pi.TenantId == _tenantId && pi.SupplierInvoiceNo == "INV-ROLLBACK-01"))
            .Should().BeFalse();
        (await db.BranchInventories.IgnoreQueryFilters().AnyAsync(bi => bi.TenantId == _tenantId && bi.ProductId == _product2Id))
            .Should().BeFalse();
        (await db.SupplierTransactions.IgnoreQueryFilters().AnyAsync(t => t.TenantId == _tenantId && t.ReferenceNo == "INV-ROLLBACK-01"))
            .Should().BeFalse();
        (await db.FinancialAccountLedgerEntries.IgnoreQueryFilters().AnyAsync(e => e.TenantId == _tenantId && e.AccountId == _paymentAccountId))
            .Should().BeFalse();
    }

    [Fact]
    public async Task DuplicateInvoiceProtection_WorkerBlocked_OwnerOverridesWithAudit_AndConcurrentDuplicatesSerialize()
    {
        using var workerClient = CreateAuthedClient(isOwner: false);
        using var ownerClient = CreateAuthedClient(isOwner: true);

        var baseCmd = new CreatePurchaseInvoiceCommand(
            new DateOnly(2026, 12, 20),
            new[] { new PurchaseInvoiceLineInput(_product2Id, 1m, 200m, Unit: "kg") },
            SupplierId: _supplierId,
            SupplierInvoiceNo: "DUP-2026-01");

        // Concurrent submission by two requests -> exactly one 200 OK, one 409 Conflict
        var t1 = workerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd);
        var t2 = workerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd);
        var results = await Task.WhenAll(t1, t2);
        results.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        results.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        // Worker hard-blocked even with override reason supplied
        var workerOverride = await workerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd with
        {
            SupplierInvoiceNo = "  dup-2026-01  ",
            DuplicateOverrideReason = "Worker trying to override"
        });
        workerOverride.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await workerOverride.Content.ReadAsStringAsync()).Should().Contain("duplicate_supplier_invoice");

        // Owner without reason gets 409 prompting override
        var ownerNoReason = await ownerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd);
        ownerNoReason.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Owner with reason succeeds & writes immutable audit log
        var ownerOk = await ownerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd with
        {
            DuplicateOverrideReason = "Revised supplier copy confirmed"
        });
        ownerOk.StatusCode.Should().Be(HttpStatusCode.OK, await ownerOk.Content.ReadAsStringAsync());
        var overridden = (await ownerOk.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(JsonOpts))!;
        overridden.DuplicateOverrideByUserId.Should().Be(_ownerUserId);
        overridden.DuplicateOverrideReason.Should().Be("Revised supplier copy confirmed");

        // Next FY (April 2027) is NOT a duplicate
        var nextFy = await workerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd with
        {
            PurchaseDate = new DateOnly(2027, 4, 2)
        });
        nextFy.StatusCode.Should().Be(HttpStatusCode.OK);

        // Blank/UNBILLED invoices are exempt
        var u1 = await workerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd with { SupplierInvoiceNo = null, DocumentClassification = PurchaseDocumentClassification.Unbilled });
        var u2 = await workerClient.PostAsJsonAsync("/api/purchases/invoices", baseCmd with { SupplierInvoiceNo = null, DocumentClassification = PurchaseDocumentClassification.Unbilled });
        u1.StatusCode.Should().Be(HttpStatusCode.OK);
        u2.StatusCode.Should().Be(HttpStatusCode.OK);

        var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using var db = new MuhaasibDbContext(ownerOpts, new NullAccessScope());
        (await db.AuditLogEntries.IgnoreQueryFilters()
            .AnyAsync(a => a.TenantId == _tenantId && a.Action == "purchase_invoice.duplicate_override" && a.EntityId == overridden.Id.ToString()))
            .Should().BeTrue();
    }

    [Fact]
    public async Task ReclassifyHeader_LegacyWrapper_AndRlsNoDeleteEnforcement()
    {
        using var ownerClient = CreateAuthedClient(isOwner: true);

        // Multi-line UNBILLED invoice
        var createResp = await ownerClient.PostAsJsonAsync("/api/purchases/invoices", new CreatePurchaseInvoiceCommand(
            new DateOnly(2026, 12, 22),
            new[]
            {
                new PurchaseInvoiceLineInput(_product1Id, 1m, 1000m, _variant1Id),
                new PurchaseInvoiceLineInput(_product2Id, 2m, 250m, Unit: "kg"),
            },
            SupplierId: _supplierId,
            DocumentClassification: PurchaseDocumentClassification.Unbilled));
        createResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var inv = (await createResp.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(JsonOpts))!;

        // Legacy line-level reclassify rejects multi-line invoices
        var legacyMulti = await ownerClient.PostAsJsonAsync(
            $"/api/purchases/{inv.Lines[0].Id}/reclassify-document",
            new ReclassifyPurchaseDocumentBody("INV-HEADER-1", "Arrived"));
        legacyMulti.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await legacyMulti.Content.ReadAsStringAsync()).Should().Contain("multi_line_invoice_reclassify_required");

        // Stale rowVersion rejected
        var stale = await ownerClient.PostAsJsonAsync(
            $"/api/purchases/invoices/{inv.Id}/reclassify-document",
            new ReclassifyPurchaseInvoiceBody("INV-HEADER-1", "Arrived", ExpectedRowVersion: inv.RowVersion + 99));
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Header-level reclassify succeeds and preserves financials
        var reclass = await ownerClient.PostAsJsonAsync(
            $"/api/purchases/invoices/{inv.Id}/reclassify-document",
            new ReclassifyPurchaseInvoiceBody("INV-HEADER-1", "Original bill received", ExpectedRowVersion: inv.RowVersion));
        reclass.StatusCode.Should().Be(HttpStatusCode.OK, await reclass.Content.ReadAsStringAsync());
        var updated = (await reclass.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(JsonOpts))!;
        updated.DocumentClassification.Should().Be(PurchaseDocumentClassification.Invoiced);
        updated.TotalAmount.Should().Be(inv.TotalAmount);
        updated.Lines.Should().AllSatisfy(l => l.Id.Should().NotBeEmpty());

        // Legacy POST /api/purchases creates a 1-line PurchaseInvoice with line.Id == invoice.Id
        var legacyCreate = await ownerClient.PostAsJsonAsync("/api/purchases", new StockInCommand(
            _product2Id, 3m, 100m, null, "Walk-in Cash Seller", null, null,
            new DateOnly(2026, 12, 23), null, null,
            AmountPaid: 300m, PaymentMode: SupplierPaymentMode.Cash));
        legacyCreate.StatusCode.Should().Be(HttpStatusCode.OK);
        var legacyResult = (await legacyCreate.Content.ReadFromJsonAsync<StockInResult>(JsonOpts))!;

        var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using (var db = new MuhaasibDbContext(ownerOpts, new NullAccessScope()))
        {
            var matchedHeader = await db.PurchaseInvoices.IgnoreQueryFilters()
                .FirstOrDefaultAsync(pi => pi.TenantId == _tenantId && pi.Id == legacyResult.PurchaseId);
            matchedHeader.Should().NotBeNull();
        }

        // DayEndCashCalculator counts unregistered cash purchase ONCE
        await using (var db = new MuhaasibDbContext(ownerOpts, new NullAccessScope()))
        {
            var summary = await DayEndCashCalculator.ComputeCashSummaryAsync(
                db, _tenantId, _branchId, new DateOnly(2026, 12, 23), 0m, CancellationToken.None);
            summary.UnregisteredCashPurchasesOut.Should().Be(300m);
        }

        // RLS cross-tenant isolation & DELETE blocked for storeos_app
        await using var appConn = new NpgsqlConnection(_fixture.AppConnectionString);
        await appConn.OpenAsync();
        await using (var tx = await appConn.BeginTransactionAsync())
        {
            await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true), set_config('app.all_branches', 'true', true);", appConn, tx))
            {
                setCmd.Parameters.AddWithValue("t", _otherTenantId.ToString());
                await setCmd.ExecuteNonQueryAsync();
            }
            await using (var countCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.purchase_invoices;", appConn, tx))
            {
                ((long)(await countCmd.ExecuteScalarAsync())!).Should().Be(0);
            }
            await tx.CommitAsync();
        }

        await using (var tx = await appConn.BeginTransactionAsync())
        {
            await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true), set_config('app.all_branches', 'true', true);", appConn, tx))
            {
                setCmd.Parameters.AddWithValue("t", _tenantId.ToString());
                await setCmd.ExecuteNonQueryAsync();
            }
            var deleteAct = async () =>
            {
                await using var delCmd = new NpgsqlCommand("DELETE FROM public.purchase_invoices WHERE id = @id;", appConn, tx);
                delCmd.Parameters.AddWithValue("id", inv.Id);
                await delCmd.ExecuteNonQueryAsync();
            };
            await deleteAct.Should().ThrowAsync<PostgresException>().Where(ex => ex.SqlState == "42501");
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Migration066_BackfillsLegacyPurchases_PreservesIdsAttachmentsApprovals_AndHandlesLegacyDuplicates()
    {
        var baseCsb = new NpgsqlConnectionStringBuilder(_fixture.OwnerConnectionString);
        var tempDbName = "backfill_122_" + Guid.NewGuid().ToString("N")[..12];
        var tempCsb = new NpgsqlConnectionStringBuilder(_fixture.OwnerConnectionString)
        {
            Database = tempDbName
        };

        await using (var adminConn = new NpgsqlConnection(baseCsb.ConnectionString))
        {
            await adminConn.OpenAsync();
            await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{tempDbName}\";", adminConn);
            await createCmd.ExecuteNonQueryAsync();
        }

        try
        {
            var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(tempCsb.ConnectionString)
                .Options;

            var tId = Guid.NewGuid();
            var bId = Guid.NewGuid();
            var uId = Guid.NewGuid();
            var approverId = Guid.NewGuid();
            var sId = Guid.NewGuid();
            var prodId = Guid.NewGuid();
            var approvalId = Guid.NewGuid();
            var legacyInv1 = Guid.NewGuid();
            var legacyInv2 = Guid.NewGuid();
            var legacyUnbilled = Guid.NewGuid();
            var attId = Guid.NewGuid();

            await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
            {
                var migrator = db.Database.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
                await migrator.MigrateAsync("20261225184642_065_GstDocumentsIgstCreditDebitNotes");
            }

            await using (var conn = new NpgsqlConnection(tempCsb.ConnectionString))
            {
                await conn.OpenAsync();
                await using var seedCmd = new NpgsqlCommand(@"
                    INSERT INTO public.tenants (id, name, subdomain, is_active, timezone, features, created_at)
                    VALUES (@tId, 'Backfill Tenant', @sub, true, 'Asia/Kolkata', '{}'::jsonb, now());
                    INSERT INTO public.branches (id, tenant_id, code, name, is_active, created_at)
                    VALUES (@bId, @tId, 'BF1', 'Backfill Shop', true, now());
                    INSERT INTO public.users (id, tenant_id, email, password_hash, display_name, is_active, token_version, created_at)
                    VALUES
                    (@uId, @tId, 'bf@test.local', 'hash', 'BF User', true, 1, now()),
                    (@approverId, @tId, 'bf-owner@test.local', 'hash', 'BF Owner', true, 1, now());
                    INSERT INTO public.suppliers (id, tenant_id, name, created_at)
                    VALUES (@sId, @tId, 'BF Supplier', now());
                    INSERT INTO public.products (id, tenant_id, name, category, sell_price, purchase_price, gst_rate, is_taxable, is_active, created_at)
                    VALUES (@prodId, @tId, 'BF Product', 'General', 200, 100, 18, true, true, now());
                    INSERT INTO public.approval_requests (
                        id, tenant_id, branch_id, operation_type, entity_type, entity_id,
                        requester_user_id, request_reason, decision, approver_user_id, decided_at, decision_comment,
                        requested_at, requested_value
                    )
                    VALUES (
                        @appId, @tId, @bId, 'SupplierPaymentThreshold', 'Supplier', @sIdText,
                        @uId, 'Seed', 'Approved', @approverId, now(), 'OK',
                        now(), 500
                    );
                    INSERT INTO public.purchases (
                        id, tenant_id, branch_id, product_id, qty, purchase_rate, supplier_id, supplier_name, supplier_invoice_no,
                        purchase_date, created_by, created_at, freight, purchase_discount, non_creditable_tax, other_adjustments,
                        total_landed_cost, recognized_unit_cost, total_amount, amount_paid, outstanding_amount, payment_mode,
                        document_classification, supplier_payment_approval_request_id
                    ) VALUES
                    (@p1, @tId, @bId, @prodId, 2, 100, @sId, 'BF Supplier', '  inv-dup-1  ', '2026-10-10', @uId, '2026-10-10T10:00:00Z', 10, 0, 5, 0, 215, 107.50, 215, 100, 115, 'Cash', 'INVOICED', @appId),
                    (@p2, @tId, @bId, @prodId, 3, 100, @sId, 'BF Supplier', 'INV-DUP-1', '2026-10-10', @uId, '2026-10-10T10:05:00Z', 0, 0, 0, 0, 300, 100.00, 300, 0, 300, 'Credit', 'INVOICED', NULL),
                    (@p3, @tId, @bId, @prodId, 1, 50, @sId, 'BF Supplier', NULL, '2026-10-11', @uId, '2026-10-11T10:00:00Z', 0, 0, 0, 0, 50, 50.00, 50, 0, 50, 'Credit', 'UNBILLED', NULL);
                    INSERT INTO public.document_attachments (
                        id, tenant_id, branch_id, owner_type, owner_id, document_kind, original_file_name, content_type,
                        size_bytes, plaintext_sha256, storage_bucket, storage_key, storage_sha256, is_encrypted,
                        uploaded_by_user_id, uploaded_at, status
                    ) VALUES (
                        @attId, @tId, @bId, 'PURCHASE', @p1, 'PURCHASE_INVOICE', 'legacy.pdf', 'application/pdf',
                        12, 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', 'bucket', 'key',
                        'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', false, @uId, now(), 'ACTIVE'
                    );
                ", conn);
                seedCmd.Parameters.AddWithValue("tId", tId);
                seedCmd.Parameters.AddWithValue("sub", "bf-" + tId.ToString("N")[..8]);
                seedCmd.Parameters.AddWithValue("bId", bId);
                seedCmd.Parameters.AddWithValue("uId", uId);
                seedCmd.Parameters.AddWithValue("approverId", approverId);
                seedCmd.Parameters.AddWithValue("sId", sId);
                seedCmd.Parameters.AddWithValue("sIdText", sId.ToString());
                seedCmd.Parameters.AddWithValue("prodId", prodId);
                seedCmd.Parameters.AddWithValue("appId", approvalId);
                seedCmd.Parameters.AddWithValue("p1", legacyInv1);
                seedCmd.Parameters.AddWithValue("p2", legacyInv2);
                seedCmd.Parameters.AddWithValue("p3", legacyUnbilled);
                seedCmd.Parameters.AddWithValue("attId", attId);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // Apply migration 066 on top of 065 with real legacy data
            await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
            {
                await db.Database.MigrateAsync();

                var h1 = await db.PurchaseInvoices.IgnoreQueryFilters().SingleAsync(pi => pi.Id == legacyInv1);
                h1.NormalizedSupplierInvoiceNo.Should().Be("INV-DUP-1");
                h1.FinancialYear.Should().Be("26-27");
                h1.TotalAmount.Should().Be(215m);
                h1.AmountPaid.Should().Be(100m);
                h1.SupplierPaymentApprovalRequestId.Should().Be(approvalId);
                h1.DuplicateOverrideByUserId.Should().BeNull();

                var h2 = await db.PurchaseInvoices.IgnoreQueryFilters().SingleAsync(pi => pi.Id == legacyInv2);
                h2.DuplicateOverrideByUserId.Should().Be(uId);
                h2.DuplicateOverrideReason.Should().Contain("pre-#122");

                var h3 = await db.PurchaseInvoices.IgnoreQueryFilters().SingleAsync(pi => pi.Id == legacyUnbilled);
                h3.DocumentClassification.Should().Be(PurchaseDocumentClassification.Unbilled);
                h3.DuplicateOverrideByUserId.Should().BeNull();

                // Attachment owner_id still matches header ID seamlessly
                var att = await db.DocumentAttachments.IgnoreQueryFilters().SingleAsync(a => a.Id == attId);
                att.OwnerId.Should().Be(h1.Id);
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var adminConn = new NpgsqlConnection(baseCsb.ConnectionString);
            await adminConn.OpenAsync();
            await using (var termCmd = new NpgsqlCommand(
                $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{tempDbName}' AND pid <> pg_backend_pid();", adminConn))
            {
                await termCmd.ExecuteNonQueryAsync();
            }
            await using var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{tempDbName}\";", adminConn);
            await dropCmd.ExecuteNonQueryAsync();
        }
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public List<string> Actions { get; } = new();
        public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId, object? changes, CancellationToken ct)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }
}
