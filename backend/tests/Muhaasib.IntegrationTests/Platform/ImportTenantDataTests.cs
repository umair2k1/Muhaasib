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
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Purchasing.ImportSupplierInvoice;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Platform;

[Collection("postgres")]
public class ImportTenantDataTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _unprivilegedUserId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private readonly Guid _nonOwnerSettingsUserId = Guid.NewGuid();
    private readonly Guid _nonOwnerSettingsRoleId = Guid.NewGuid();
    private readonly Guid _unprivilegedRoleId = Guid.NewGuid();

    private Guid _productId;
    private Guid _supplierId;
    private Guid _saleAId;
    private Guid _saleBId;

    public ImportTenantDataTests(PostgresTestFixture fixture)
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
        var passwordHash = _hasher.Hash("SecretPassword123!");

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        // 1. Tenant
        var tenant = Tenant.Create("Import Test Tenant");
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        // 2. Branches
        var branchA = Branch.Create(_tenantId, "B01", "Branch Alpha");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "B02", "Branch Beta");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        // 3. Settings
        var setting = Setting.Create(_tenantId, _branchAId, "invoice.prefix", "\"INV-A\"");
        db.Settings.Add(setting);

        // 4. Roles & Permissions
        var role = Role.Create(_tenantId, StandardRoles.Owner, isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);

        var nonOwnerSettingsRole = Role.Create(_tenantId, "Settings Manager", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(nonOwnerSettingsRole, _nonOwnerSettingsRoleId);
        db.Roles.Add(nonOwnerSettingsRole);

        var perm = RolePermission.Create(_nonOwnerSettingsRoleId, PermissionCatalog.SettingsManage);
        db.RolePermissions.Add(perm);

        var unprivilegedRole = Role.Create(_tenantId, "Viewer");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(unprivilegedRole, _unprivilegedRoleId);
        db.Roles.Add(unprivilegedRole);

        var unprivPerm = RolePermission.Create(_unprivilegedRoleId, PermissionCatalog.InventoryManage);
        db.RolePermissions.Add(unprivPerm);

        // 5. Users
        var user = User.Create(_tenantId, "owner@importtest.io", passwordHash, "Owner User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _userId);
        db.Users.Add(user);

        var nonOwnerSettingsUser = User.Create(_tenantId, "manager@importtest.io", passwordHash, "Settings Manager User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(nonOwnerSettingsUser, _nonOwnerSettingsUserId);
        db.Users.Add(nonOwnerSettingsUser);

        var unprivilegedUser = User.Create(_tenantId, "viewer@importtest.io", passwordHash, "Viewer User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(unprivilegedUser, _unprivilegedUserId);
        db.Users.Add(unprivilegedUser);

        // 6. User Branches & Role Assignments
        var ubA = UserBranch.Create(_userId, _branchAId, isDefault: true);
        db.UserBranches.Add(ubA);

        var mgrUb = UserBranch.Create(_nonOwnerSettingsUserId, _branchAId, isDefault: true);
        db.UserBranches.Add(mgrUb);

        var mgrUra = UserRoleAssignment.Create(_nonOwnerSettingsUserId, _nonOwnerSettingsRoleId, _branchAId);
        db.UserRoleAssignments.Add(mgrUra);

        var unprivUb = UserBranch.Create(_unprivilegedUserId, _branchAId, isDefault: true);
        db.UserBranches.Add(unprivUb);

        var unprivUra = UserRoleAssignment.Create(_unprivilegedUserId, _unprivilegedRoleId, _branchAId);
        db.UserRoleAssignments.Add(unprivUra);

        // 7. Product & Inventories
        var product = Product.Create(_tenantId, "Import Test Product", "Pressure Cooker", 5000m, 4000m, 18m, "76151011");
        db.Products.Add(product);
        _productId = product.Id;

        var invA = BranchInventory.Create(_tenantId, _branchAId, product.Id);
        invA.IncreaseStock(10, 40000m);
        db.BranchInventories.Add(invA);

        var invB = BranchInventory.Create(_tenantId, _branchBId, product.Id);
        invB.IncreaseStock(5, 40000m);
        db.BranchInventories.Add(invB);

        // 8. Customer & Supplier
        var customer = Customer.Create(
            _tenantId, "Customer Bob", "9876543211", null,
            address: "22 Commercial Street",
            labels: new[] { "VIP", "Wholesale" });
        db.Customers.Add(customer);

        var supplier = Supplier.Create(_tenantId, "Wholesaler Alpha", "9988776655", "Depot Road", "Cookware", null);
        db.Suppliers.Add(supplier);
        _supplierId = supplier.Id;

        // 9. Sales across branches
        var saleA = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-A-101", DateTimeOffset.UtcNow,
            customer.Id, customer.Name, null,
            50000m, 4500m, 4500m, 59000m, 0m, 59000m,
            "Cash", null, null, _userId);
        var itemA = SaleItem.Create(_tenantId, saleA.Id, product.Id, product.Name, product.Category ?? "Uncategorized", 1, 50000m, 40000m, "85171200", false, 50000m, 4500m, 4500m, "350000000000010");
        saleA.AddItem(itemA);
        db.Sales.Add(saleA);
        _saleAId = saleA.Id;

        var saleB = Sale.CreateTaxInvoice(
            _tenantId, _branchBId, "INV-B-101", DateTimeOffset.UtcNow,
            customer.Id, customer.Name, null,
            50000m, 4500m, 4500m, 59000m, 0m, 59000m,
            "UPI", null, null, _userId);
        var itemB = SaleItem.Create(_tenantId, saleB.Id, product.Id, product.Name, product.Category ?? "Uncategorized", 1, 50000m, 40000m, "85171200", false, 50000m, 4500m, 4500m, "350000000000020");
        saleB.AddItem(itemB);
        db.Sales.Add(saleB);
        _saleBId = saleB.Id;

        // 10. Customer Payment
        var paymentA = CustomerPayment.Create(_tenantId, saleA.Id, 59000m, "Cash", DateOnly.FromDateTime(DateTime.UtcNow), _userId);
        db.CustomerPayments.Add(paymentA);

        // 11. Expenses
        var expA = Expense.Create(_tenantId, _branchAId, "Rent Branch A", 1000m, "Rent", DateOnly.FromDateTime(DateTime.UtcNow), null, _userId);
        var expB = Expense.Create(_tenantId, _branchBId, "Rent Branch B", 1200m, "Rent", DateOnly.FromDateTime(DateTime.UtcNow), null, _userId);
        db.Expenses.AddRange(expA, expB);

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "test-device", "Test Device", DevicePlatform.Web, _userId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        // Owner role must be assigned tenant-wide (branch_id IS NULL).
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, NULL);", conn);
        cmd.Parameters.AddWithValue("uId", _userId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM idempotency_keys WHERE tenant_id = @tId; " +
            "DELETE FROM approval_requests WHERE tenant_id = @tId; " +
            "DELETE FROM invoice_sequences WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfer_discrepancies WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfer_receipts WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_transfers WHERE tenant_id = @tId; " +
            "DELETE FROM import_batches WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_movements WHERE tenant_id = @tId; " +
            "DELETE FROM customer_payments WHERE tenant_id = @tId; " +
            "DELETE FROM sale_items WHERE tenant_id = @tId; " +
            "DELETE FROM sales WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_transactions WHERE tenant_id = @tId; " +
            "DELETE FROM purchases WHERE tenant_id = @tId; " +
            "DELETE FROM purchase_invoices WHERE tenant_id = @tId; " +
            "DELETE FROM suppliers WHERE tenant_id = @tId; " +
            "DELETE FROM expenses WHERE tenant_id = @tId; " +
            "DELETE FROM expense_categories WHERE tenant_id = @tId; " +
            "DELETE FROM customers WHERE tenant_id = @tId; " +
            "DELETE FROM branch_inventory WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
            "DELETE FROM settings WHERE tenant_id = @tId; " +
            "DELETE FROM user_role_assignments WHERE user_id IN (@uId, @mgrUId, @unprivUId); " +
            "DELETE FROM user_branches WHERE user_id IN (@uId, @mgrUId, @unprivUId); " +
            "DELETE FROM role_permissions WHERE role_id IN (@rId, @mgrRId, @unprivRId); " +
            "DELETE FROM roles WHERE tenant_id = @tId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE tenant_id = @tId; " +
            "DELETE FROM location_types WHERE tenant_id = @tId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);

        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("uId", _userId);
        cmd.Parameters.AddWithValue("mgrUId", _nonOwnerSettingsUserId);
        cmd.Parameters.AddWithValue("unprivUId", _unprivilegedUserId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        cmd.Parameters.AddWithValue("mgrRId", _nonOwnerSettingsRoleId);
        cmd.Parameters.AddWithValue("unprivRId", _unprivilegedRoleId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken(Guid userId, Guid roleId, bool hasSettingsManage, Guid branchId, bool isOwner = false)
    {
        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();

        var permissions = isOwner
            ? PermissionCatalog.All
            : hasSettingsManage
                ? new[] { PermissionCatalog.SettingsManage }
                : new[] { PermissionCatalog.InventoryManage };

        var (token, _) = jwtService.IssueAccessToken(
            userId,
            _tenantId,
            allBranches: true,
            branchIds: new[] { branchId },
            permissions,
            tokenVersion: 1,
            isOwner: isOwner, deviceId: "test-device");

        return token;
    }

    private HttpClient CreateClientForUser(Guid userId, Guid roleId, bool hasSettingsManage, Guid branchId, bool isOwner = false)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(userId, roleId, hasSettingsManage, branchId, isOwner));
        client.DefaultRequestHeaders.Add(BranchContextMiddleware.HeaderName, branchId.ToString());
        return client;
    }

    private async Task<Dictionary<string, int>> GetTableRowCountsAsync()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var counts = new Dictionary<string, int>
        {
            ["branches"] = await db.Branches.CountAsync(b => b.TenantId == _tenantId),
            ["settings"] = await db.Settings.CountAsync(s => s.TenantId == _tenantId),
            ["users"] = await db.Users.CountAsync(u => u.TenantId == _tenantId),
            ["roles"] = await db.Roles.CountAsync(r => r.TenantId == _tenantId),
            ["products"] = await db.Products.CountAsync(p => p.TenantId == _tenantId),
            ["branch_inventory"] = await db.BranchInventories.CountAsync(bi => bi.TenantId == _tenantId),
            ["sales"] = await db.Sales.CountAsync(s => s.TenantId == _tenantId),
            ["sale_items"] = await db.SaleItems.CountAsync(si => si.TenantId == _tenantId),
            ["customers"] = await db.Customers.CountAsync(c => c.TenantId == _tenantId),
            ["customer_payments"] = await db.CustomerPayments.CountAsync(cp => cp.TenantId == _tenantId),
            ["expenses"] = await db.Expenses.CountAsync(e => e.TenantId == _tenantId)
        };

        return counts;
    }

    [Fact]
    public async Task Import_FullRoundTrip_MatchesPreExportCountsExactly()
    {
        // (a) full round-trip: export a tenant's seeded data, import that SAME backup back,
        // and confirm every table's row COUNT matches pre-export state exactly
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);

        var preExportCounts = await GetTableRowCountsAsync();

        // 1. Export
        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var backupJson = await exportResponse.Content.ReadAsStringAsync();
        using var jsonDoc = JsonDocument.Parse(backupJson);
        var backupDto = JsonSerializer.Deserialize<TenantBackupDto>(backupJson, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        })!;

        backupDto.Should().NotBeNull();

        // 2. Import
        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backupDto)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await importResponse.Content.ReadFromJsonAsync<ImportResultDto>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();

        // 3. Verify row counts match pre-export exactly
        var postImportCounts = await GetTableRowCountsAsync();
        postImportCounts.Should().BeEquivalentTo(preExportCounts);
    }

    [Fact]
    public async Task Import_UnrecognizedSchemaVersion_FailsCleanlyAndLeavesDatabaseUntouched()
    {
        // (b) importing a backup with unrecognized SchemaVersion fails cleanly with Success: false
        // and database is COMPLETELY UNTOUCHED
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);

        var preCounts = await GetTableRowCountsAsync();

        // Export valid backup
        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        var badBackup = backup! with { SchemaVersion = "99.0" };

        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(badBackup)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var result = await importResponse.Content.ReadFromJsonAsync<ImportResultDto>();
        result.Should().NotBeNull();
        result!.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("unsupported_schema_version");

        // Verify database is completely untouched
        var postCounts = await GetTableRowCountsAsync();
        postCounts.Should().BeEquivalentTo(preCounts);
    }

    [Fact]
    public async Task Import_MidImportFailure_RollsBackEntireTransactionLeavingPreImportDataIntact()
    {
        // (c) simulate failure mid-import (inject a malformed row that violates FK)
        // confirm ENTIRE transaction rolls back, leaving pre-import data fully intact (Invariant 12)
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);

        var preCounts = await GetTableRowCountsAsync();

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        // Inject a malformed SaleItem pointing to a nonexistent SaleId
        var malformedSaleItem = new BackupSaleItemDto(
            Guid.NewGuid(), _tenantId, Guid.NewGuid(), _productId, "Ghost Item", "Pressure Cooker",
            1, 50000m, 40000m, "85171200", false, 50000m, 4500m, 4500m, null
        );

        var corruptedSaleItems = backup!.SaleItems.Concat(new object[] { malformedSaleItem }).ToArray();
        var corruptedBackup = backup with { SaleItems = corruptedSaleItems };

        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(corruptedBackup)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        // The foreign key violation should fail the import
        importResponse.IsSuccessStatusCode.Should().BeFalse();

        // Invariant 12: Pre-import data remains COMPLETELY intact!
        var postCounts = await GetTableRowCountsAsync();
        postCounts.Should().BeEquivalentTo(preCounts);
    }

    [Fact]
    public async Task Import_WithoutSettingsManagePermission_Returns403()
    {
        // (d) caller without settings:manage -> 403
        using var client = CreateClientForUser(_unprivilegedUserId, _unprivilegedRoleId, hasSettingsManage: false, _branchAId);

        var dummyBackup = new TenantBackupDto(
            "1.0", DateTimeOffset.UtcNow, _tenantId,
            new { }, Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>()
        );

        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(dummyBackup)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.SendAsync(importRequest);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Import_NonOwnerWithSettingsManagePermission_Returns403()
    {
        using var client = CreateClientForUser(_nonOwnerSettingsUserId, _nonOwnerSettingsRoleId, hasSettingsManage: true, _branchAId, isOwner: false);

        var dummyBackup = new TenantBackupDto(
            "2.0", DateTimeOffset.UtcNow, _tenantId,
            new { }, Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>(), Array.Empty<object>(),
            Array.Empty<object>(), Array.Empty<object>()
        );

        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(dummyBackup)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.SendAsync(importRequest);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Import_AfterInvoicesTransfersLocationTypesAndApprovals_RestoresSnapshotCleanlyAndPreservesSequences()
    {
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        var customTypeId = Guid.Empty;
        var approvalId = Guid.Empty;
        var transferId = Guid.Empty;
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var customType = LocationTypeDefinition.Create(
                _tenantId, "Kiosk", "Pop-Up Kiosk", maintainsCashBalance: false, holdsInventory: true);
            customTypeId = customType.Id;
            await db.LocationTypes.AddAsync(customType);

            var seq = InvoiceSequence.Create(_tenantId, _branchAId, "FY26-27", 7);
            await db.InvoiceSequences.AddAsync(seq);

            var invA = await db.BranchInventories.IgnoreQueryFilters()
                .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchAId && bi.ProductId == _productId);
            invA.MoveToInTransit(1);

            var transfer = InventoryTransfer.CreatePending(
                _tenantId, _branchAId, _branchBId, _productId, 1, null, _userId, DateTimeOffset.UtcNow);
            transferId = transfer.Id;
            await db.InventoryTransfers.AddAsync(transfer);

            var approval = ApprovalRequest.Create(
                _tenantId, _branchAId, ApprovalOperationTypes.ExcessDiscount, "Sale", _saleAId.ToString(),
                _unprivilegedUserId, "android-1", DateTimeOffset.UtcNow.AddMinutes(-10), 750m, 500m, "Festival discount");
            approval.Approve(_userId, "web-1", DateTimeOffset.UtcNow.AddMinutes(-5), "Approved");
            approvalId = approval.Id;
            await db.ApprovalRequests.AddAsync(approval);

            await db.SaveChangesAsync();
        }

        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);

        // Execute a real supplier invoice import before backup so ImportBatch deduplication state is backed up
        var supplierImportCmd = new ImportSupplierInvoiceCommand(
            SupplierId: _supplierId,
            SupplierInvoiceNo: "SUP-BACKUP-01",
            InvoiceDate: new DateOnly(2026, 12, 10),
            SourceRef: "hash-backup-dedup-01",
            Lines: new[] { new SupplierInvoiceImportLine("Import Test Product", "76151011", 2, 4000m, null) });
        var preSupplierImportResp = await client.PostAsJsonAsync("/api/imports/supplier-invoice", supplierImportCmd);
        preSupplierImportResp.StatusCode.Should().Be(HttpStatusCode.OK, await preSupplierImportResp.Content.ReadAsStringAsync());
        var preImportBatch = await preSupplierImportResp.Content.ReadFromJsonAsync<ImportResult>();

        // Reconcile an aborted payment attempt on _saleAId before backup so __ABORTED__ fence must survive restore
        var abortedPaymentKey = Guid.NewGuid().ToString();
        var preAbortReq = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{_saleAId}/payments/reconcile")
        {
            Content = JsonContent.Create(new { operationId = abortedPaymentKey, idempotencyKey = abortedPaymentKey })
        };
        preAbortReq.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        var preAbortResp = await client.SendAsync(preAbortReq);
        preAbortResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 1. Export snapshot containing invoice sequence, transfer, import batch, custom location type, and approval history
        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backupDto = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();
        backupDto.Should().NotBeNull();
        backupDto!.SchemaVersion.Should().Be("2.0");

        // 2. Simulate post-export mutations: new branch + new invoice sequence on that branch
        Guid postExportBranchId;
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var extraBranch = Branch.Create(_tenantId, "X99", "Post Export Location");
            postExportBranchId = extraBranch.Id;
            await db.Branches.AddAsync(extraBranch);
            await db.InvoiceSequences.AddAsync(InvoiceSequence.Create(_tenantId, postExportBranchId, "FY26-27", 1));
            await db.SaveChangesAsync();
        }

        // 3. Import pre-mutation backup -> must succeed without FK violations on invoice_sequences/inventory_transfers/import_batches
        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backupDto)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.OK, await importResponse.Content.ReadAsStringAsync());
        var result = await importResponse.Content.ReadFromJsonAsync<ImportResultDto>();
        result!.Success.Should().BeTrue();

        // 4. Verify post-export branch is removed and pre-export custom type, approval & invoice sequence are preserved
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var branchCodes = await db.Branches.IgnoreQueryFilters()
                .Where(b => b.TenantId == _tenantId)
                .Select(b => b.Code)
                .ToListAsync();
            branchCodes.Should().NotContain("X99");

            var customType = await db.LocationTypes.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.TenantId == _tenantId && x.Id == customTypeId);
            customType.Should().NotBeNull();
            customType!.Code.Should().Be("Kiosk");

            var restoredApproval = await db.ApprovalRequests.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.TenantId == _tenantId && x.Id == approvalId);
            restoredApproval.Should().NotBeNull();
            restoredApproval!.Decision.Should().Be(ApprovalDecision.Approved);
            restoredApproval.ApproverUserId.Should().Be(_userId);

            var restoredSeq = await db.InvoiceSequences.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.TenantId == _tenantId && x.BranchId == _branchAId && x.SeriesKey == "FY26-27");
            restoredSeq.Should().NotBeNull();
            restoredSeq!.LastSeq.Should().Be(7);
        }

        // 5. Restored pending InventoryTransfer can be received on target Branch B
        var ownerToken = IssueToken(_userId, _roleId, hasSettingsManage: true, _branchBId, isOwner: true);
        var receiveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive");
        receiveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        receiveReq.Headers.Add(BranchContextMiddleware.HeaderName, _branchBId.ToString());
        var receiveResp = await _client.SendAsync(receiveReq);
        receiveResp.StatusCode.Should().Be(HttpStatusCode.OK, await receiveResp.Content.ReadAsStringAsync());

        // 6. Restored ImportBatch deduplicates repeated supplier invoice submission without creating duplicate purchases
        var replayImportResp = await client.PostAsJsonAsync("/api/imports/supplier-invoice", supplierImportCmd);
        replayImportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var replayResult = await replayImportResp.Content.ReadFromJsonAsync<ImportResult>();
        replayResult!.ImportBatchId.Should().Be(preImportBatch!.ImportBatchId);

        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var purchaseCount = await db.Purchases.IgnoreQueryFilters()
                .CountAsync(p => p.TenantId == _tenantId && p.SupplierInvoiceNo == "SUP-BACKUP-01");
            purchaseCount.Should().Be(1);
        }

        // 7. Restored __ABORTED__ payment fence blocks a late POST with the cancelled Idempotency-Key
        var lateAfterRestoreReq = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{_saleAId}/payments")
        {
            Content = JsonContent.Create(new { amount = 100m, paymentMode = "Cash" })
        };
        lateAfterRestoreReq.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        lateAfterRestoreReq.Headers.Add("Idempotency-Key", abortedPaymentKey);
        var lateAfterRestoreResp = await client.SendAsync(lateAfterRestoreReq);
        lateAfterRestoreResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Import_InvalidApprovalDecisionEvidence_FailsPreDeleteAndLeavesDatabaseUntouched()
    {
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);
        var preCounts = await GetTableRowCountsAsync();

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        var corruptApproval = new BackupApprovalRequestDto(
            Guid.NewGuid(), _tenantId, _branchAId, ApprovalOperationTypes.ExcessDiscount, "Sale", _saleAId.ToString(),
            _unprivilegedUserId, "android-1", DateTimeOffset.UtcNow.AddMinutes(-5), 500m, 200m,
            "Invalid missing approver", null, "approved", null, "web-1", DateTimeOffset.UtcNow, "Approved");

        var corruptBackup = backup! with { ApprovalRequests = new object[] { corruptApproval } };
        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(corruptBackup)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var result = await importResponse.Content.ReadFromJsonAsync<ImportResultDto>();
        result!.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("invalid_approval_record");

        var postCounts = await GetTableRowCountsAsync();
        postCounts.Should().BeEquivalentTo(preCounts);
    }

    [Fact]
    public async Task Import_LegacySchema10WithoutLocationTypes_InitializesBuiltInsAndLinksBranches()
    {
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        var legacyBranches = new object[]
        {
            new BackupBranchDto(_branchAId, _tenantId, "B01", "Branch Alpha", null, null, null, null, true, DateTimeOffset.UtcNow, LocationTypeCodes.Shop, true, true, null),
            new BackupBranchDto(_branchBId, _tenantId, "B02", "Branch Beta", null, null, null, null, true, DateTimeOffset.UtcNow, LocationTypeCodes.Godown, false, true, null)
        };

        var legacyBackup = backup! with
        {
            SchemaVersion = "1.0",
            LocationTypes = null,
            Branches = legacyBranches,
            InventoryTransfers = null,
            ImportBatches = null
        };

        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(legacyBackup)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.OK, await importResponse.Content.ReadAsStringAsync());
        var result = await importResponse.Content.ReadFromJsonAsync<ImportResultDto>();
        result!.Success.Should().BeTrue();

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var types = await db.LocationTypes.IgnoreQueryFilters().Where(x => x.TenantId == _tenantId).ToListAsync();
        types.Select(t => t.Code).Should().Contain(new[] { LocationTypeCodes.Shop, LocationTypeCodes.Godown, LocationTypeCodes.HomeStorage });

        var shopTypeId = types.First(t => t.Code == LocationTypeCodes.Shop).Id;
        var godownTypeId = types.First(t => t.Code == LocationTypeCodes.Godown).Id;
        var restoredBranches = await db.Branches.IgnoreQueryFilters().Where(b => b.TenantId == _tenantId).ToListAsync();
        restoredBranches.First(b => b.Id == _branchAId).LocationTypeId.Should().Be(shopTypeId);
        restoredBranches.First(b => b.Id == _branchBId).LocationTypeId.Should().Be(godownTypeId);
    }

    [Fact]
    public async Task Import_CrossTenantLocationTypeOrApprovalRow_FailsPreDeleteAndLeavesDatabaseUntouched()
    {
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);
        var preCounts = await GetTableRowCountsAsync();

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        var foreignTenantId = Guid.NewGuid();
        var smuggledLocationType = new BackupLocationTypeDto(
            Guid.NewGuid(), foreignTenantId, "ForeignLoc", "Foreign Location",
            false, true, false, true, DateTimeOffset.UtcNow);

        var corruptedBackup = backup! with { LocationTypes = new object[] { smuggledLocationType } };
        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(corruptedBackup)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var result = await importResponse.Content.ReadFromJsonAsync<ImportResultDto>();
        result!.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("cross_tenant_restore_not_allowed");

        var postCounts = await GetTableRowCountsAsync();
        postCounts.Should().BeEquivalentTo(preCounts);
    }

    [Fact]
    public async Task Import_CustomerAddressAndLabels_RoundTrips_LegacyDefaults_AndRejectsMalformedPreDelete()
    {
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);
        var preCounts = await GetTableRowCountsAsync();

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        // 1. Malformed customer label fails pre-delete and leaves DB untouched
        var badCustomer = new BackupCustomerDto(
            Guid.NewGuid(), _tenantId, "Bad Customer", "9000000000", null, 0m, null,
            DateTimeOffset.UtcNow, "Valid Addr", new[] { "bad\0label" });
        var malformedBackup = backup! with { Customers = new object[] { badCustomer } };
        var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(malformedBackup)
        };
        badReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var badResp = await client.SendAsync(badReq);
        badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var badResult = await badResp.Content.ReadFromJsonAsync<ImportResultDto>();
        badResult!.Success.Should().BeFalse();
        badResult.ErrorMessage.Should().Contain("invalid_customer_label");
        (await GetTableRowCountsAsync()).Should().BeEquivalentTo(preCounts);

        // 2. Valid round-trip preserves Address and Labels
        var roundtripReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backup)
        };
        roundtripReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var roundtripResp = await client.SendAsync(roundtripReq);
        roundtripResp.StatusCode.Should().Be(HttpStatusCode.OK, await roundtripResp.Content.ReadAsStringAsync());

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var bob = await db.Customers.IgnoreQueryFilters().SingleAsync(c => c.TenantId == _tenantId && c.Name == "Customer Bob");
            bob.Address.Should().Be("22 Commercial Street");
            bob.Labels.Should().Equal("VIP", "Wholesale");
        }

        // 3. Legacy customer JSON without address/labels restores cleanly with null / []
        var legacyCustomerJson = System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            id = backup.Customers.Select(c => ((System.Text.Json.JsonElement)c).GetProperty("id").GetGuid()).First(),
            tenantId = _tenantId,
            name = "Customer Bob",
            phone = "9876543211",
            gstin = (string?)null,
            totalPurchases = 0m,
            creditLimit = (decimal?)null,
            createdAt = DateTimeOffset.UtcNow
        });
        var legacyBackup = backup with { Customers = new object[] { legacyCustomerJson } };
        var legacyReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(legacyBackup)
        };
        legacyReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var legacyResp = await client.SendAsync(legacyReq);
        legacyResp.StatusCode.Should().Be(HttpStatusCode.OK, await legacyResp.Content.ReadAsStringAsync());

        await using (var db2 = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var bob = await db2.Customers.IgnoreQueryFilters().SingleAsync(c => c.TenantId == _tenantId && c.Name == "Customer Bob");
            bob.Address.Should().BeNull();
            bob.Labels.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData("""[{"id":"00000000-0000-0000-0000-000000000001","tenantId":"00000000-0000-0000-0000-000000000001","name":"X","totalPurchases":0,"createdAt":"2026-01-01T00:00:00Z","labels":"VIP"}]""")]
    [InlineData("""[{"id":"00000000-0000-0000-0000-000000000001","tenantId":"00000000-0000-0000-0000-000000000001","name":"X","totalPurchases":0,"createdAt":"2026-01-01T00:00:00Z","labels":[42]}]""")]
    [InlineData("""[{"id":"00000000-0000-0000-0000-000000000001","tenantId":"00000000-0000-0000-0000-000000000001","name":"X","totalPurchases":0,"createdAt":"2026-01-01T00:00:00Z","address":123}]""")]
    [InlineData("[null]")]
    public async Task Import_MalformedCustomerRowShapes_Returns400InvalidBackupDataPreDelete(string customersJson)
    {
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);
        var preCounts = await GetTableRowCountsAsync();

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        var backupNode = System.Text.Json.JsonSerializer.SerializeToNode(backup!)!.AsObject();
        backupNode["customers"] = System.Text.Json.Nodes.JsonNode.Parse(customersJson);

        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backupNode)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var result = await importResponse.Content.ReadFromJsonAsync<ImportResultDto>();
        result!.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("invalid_backup_data");

        (await GetTableRowCountsAsync()).Should().BeEquivalentTo(preCounts);
    }

    [Fact]
    public async Task Import_NonArrayCustomersPayload_Returns400AndLeavesDatabaseUntouched()
    {
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);
        var preCounts = await GetTableRowCountsAsync();

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        var backupNode = System.Text.Json.JsonSerializer.SerializeToNode(backup!)!.AsObject();
        backupNode["customers"] = "not-an-array";

        var importRequest = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backupNode)
        };
        importRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var importResponse = await client.SendAsync(importRequest);
        importResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await GetTableRowCountsAsync()).Should().BeEquivalentTo(preCounts);
    }

    [Fact]
    public async Task Import_LegacyExpenseCategories_NormalizesControlCharsAndTruncation_AndRejectsNullCategoryRow()
    {
        using var client = CreateClientForUser(_userId, _roleId, hasSettingsManage: true, _branchAId, isOwner: true);
        var preCounts = await GetTableRowCountsAsync();

        var exportResponse = await client.PostAsync("/api/tenant/export", null);
        exportResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResponse.Content.ReadFromJsonAsync<TenantBackupDto>();

        var webJson = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        // 1. [null] expenseCategories rejected cleanly pre-delete with 400 invalid_backup_data
        var nullCatNode = System.Text.Json.JsonSerializer.SerializeToNode(backup!, webJson)!.AsObject();
        nullCatNode["expenseCategories"] = System.Text.Json.Nodes.JsonNode.Parse("[null]");

        var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(nullCatNode)
        };
        badReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var badResp = await client.SendAsync(badReq);
        badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badResp.Content.ReadAsStringAsync()).Should().Contain("invalid_backup_data");
        (await GetTableRowCountsAsync()).Should().BeEquivalentTo(preCounts);

        // 2. Legacy backup omitting expenseCategories with control chars & equivalent 99-'a'+" x"/" y" truncated names restores cleanly
        var legacyNode = System.Text.Json.JsonSerializer.SerializeToNode(backup!, webJson)!.AsObject();
        legacyNode.Remove("expenseCategories");
        var expenses = legacyNode["expenses"]!.AsArray();
        var prefix99 = new string('a', 99);
        var expDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
        var tabCatExpId = Guid.NewGuid();
        var trunc1ExpId = Guid.NewGuid();
        var trunc2ExpId = Guid.NewGuid();

        foreach (var (id, cat) in new[]
        {
            (tabCatExpId, "Repairs\tTravel"),
            (trunc1ExpId, $"{prefix99} x"),
            (trunc2ExpId, $"{prefix99} y")
        })
        {
            var expObj = new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = id.ToString(),
                ["tenantId"] = _tenantId.ToString(),
                ["branchId"] = _branchAId.ToString(),
                ["description"] = "Legacy expense",
                ["amount"] = 100m,
                ["category"] = cat,
                ["expenseDate"] = expDate,
                ["notes"] = null,
                ["createdBy"] = _userId.ToString(),
                ["createdAt"] = DateTimeOffset.UtcNow.ToString("O")
            };
            expenses.Add(expObj);
        }

        var okReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(legacyNode)
        };
        okReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var okResp = await client.SendAsync(okReq);
        okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var okResult = await okResp.Content.ReadFromJsonAsync<ImportResultDto>();
        okResult!.Success.Should().BeTrue(okResult.ErrorMessage);

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());
        var restoredTab = await db.Expenses.IgnoreQueryFilters().FirstAsync(e => e.Id == tabCatExpId);
        var restored1 = await db.Expenses.IgnoreQueryFilters().FirstAsync(e => e.Id == trunc1ExpId);
        var restored2 = await db.Expenses.IgnoreQueryFilters().FirstAsync(e => e.Id == trunc2ExpId);
        restoredTab.Category.Should().Be("Repairs\tTravel");
        restoredTab.CategoryId.Should().NotBeNull();
        restored1.CategoryId.Should().NotBeNull();
        restored2.CategoryId.Should().Be(restored1.CategoryId);
    }
}
