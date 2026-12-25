using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Documents;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Documents;

[Collection("postgres")]
public class DocumentAttachmentsIntegrationTests : IAsyncLifetime
{
    private static readonly byte[] ValidPdf = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<<>>\n%%EOF\n"u8.ToArray();
    private static readonly byte[] ValidJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
    private static readonly byte[] ValidPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    private readonly PostgresTestFixture _fixture;
    private readonly InMemoryObjectStorage _storage = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _otherTenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _otherBranchId = Guid.NewGuid();

    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _buyerUserId = Guid.NewGuid();
    private readonly Guid _expenseUserId = Guid.NewGuid();
    private readonly Guid _branchBUserId = Guid.NewGuid();
    private readonly Guid _plainUserId = Guid.NewGuid();

    private readonly Guid _productId = Guid.NewGuid();
    private readonly Guid _purchaseAId = Guid.NewGuid();
    private readonly Guid _expenseAId = Guid.NewGuid();
    private readonly Guid _saleAId = Guid.NewGuid();
    private readonly Guid _supplierReturnAId = Guid.NewGuid();

    private string _ownerToken = default!;
    private string _buyerToken = default!;
    private string _expenseToken = default!;
    private string _branchBToken = default!;
    private string _plainToken = default!;

    public DocumentAttachmentsIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("ObjectStorage:DocumentsBucket", "test-documents");
            builder.UseSetting("ObjectStorage:BackupsBucket", "test-backups");
            builder.UseSetting("ObjectStorage:MediaBucket", "test-media");
            builder.UseSetting("Encryption:MasterKeyId", "mk-test-1");
            builder.UseSetting("Encryption:MasterKey", Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IObjectStorageService>();
                services.AddSingleton<IObjectStorageService>(_storage);
            });
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("Password123!");
        DateOnly today;
        DateTimeOffset now;
        using (var clockScope = _factory.Services.CreateScope())
        {
            var clock = clockScope.ServiceProvider.GetRequiredService<IBusinessClock>();
            today = clock.BusinessDate;
            now = clock.UtcNow;
        }

        await using var db = CreateOwnerDb();

        // Tenant A
        var tenant = Tenant.Create("Docs Test Tenant", subdomain: "docs-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "DA", "Docs Branch A");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "DB", "Docs Branch B");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        var ownerRole = Role.Create(_tenantId, "Owner");
        db.Roles.Add(ownerRole);
        foreach (var perm in PermissionCatalog.All)
        {
            db.RolePermissions.Add(RolePermission.Create(ownerRole.Id, perm));
        }

        var buyerRole = Role.Create(_tenantId, "Buyer");
        db.Roles.Add(buyerRole);
        db.RolePermissions.Add(RolePermission.Create(buyerRole.Id, PermissionCatalog.PurchasesManage));

        var expenseRole = Role.Create(_tenantId, "Accountant");
        db.Roles.Add(expenseRole);
        db.RolePermissions.Add(RolePermission.Create(expenseRole.Id, PermissionCatalog.ExpensesManage));

        var plainRole = Role.Create(_tenantId, "Viewer");
        db.Roles.Add(plainRole);

        AddUser(db, _tenantId, _ownerUserId, $"owner@{_tenantId:N}.test", "Owner", passwordHash, _branchAId, ownerRole.Id, isOwner: true, extraBranchId: _branchBId);
        AddUser(db, _tenantId, _buyerUserId, $"buyer@{_tenantId:N}.test", "Buyer", passwordHash, _branchAId, buyerRole.Id);
        AddUser(db, _tenantId, _expenseUserId, $"exp@{_tenantId:N}.test", "Accountant", passwordHash, _branchAId, expenseRole.Id);
        AddUser(db, _tenantId, _branchBUserId, $"branchb@{_tenantId:N}.test", "BranchB Buyer", passwordHash, _branchBId, buyerRole.Id);
        AddUser(db, _tenantId, _plainUserId, $"plain@{_tenantId:N}.test", "Viewer", passwordHash, _branchAId, plainRole.Id);

        // Pre-approve test devices so each user can authenticate with their own DeviceId attribution (#13, #41)
        foreach (var (devId, userId) in new[]
                 {
                     ("dev-owner", _ownerUserId),
                     ("dev-buyer", _buyerUserId),
                     ("dev-exp", _expenseUserId),
                     ("dev-branchb", _branchBUserId),
                     ("dev-plain", _plainUserId)
                 })
        {
            var dev = Device.CreateApprovedBootstrap(_tenantId, devId, $"Test {devId}", "Android", userId, now);
            db.Devices.Add(dev);
        }

        // Domain records for Tenant A
        var product = Product.Create(_tenantId, "Sample Item", "General", 100m, 80m, 18m, "8517", now);
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(product, _productId);
        db.Products.Add(product);

        var purchaseInvoice = PurchaseInvoice.Create(
            _tenantId, _branchAId, today, _ownerUserId,
            new[] { new PurchaseInvoiceLineSpec(_productId, null, Qty: 5, PurchaseRate: 80m) },
            supplierName: "Acme Wholesale", supplierPhone: "9999999999", supplierAddress: "Main Rd",
            supplierInvoiceNo: "SUP-INV-100", createdAt: now, mirrorSingleLinePaymentTerms: true,
            fixedHeaderId: _purchaseAId);
        db.PurchaseInvoices.Add(purchaseInvoice);

        var expense = Expense.Create(
            _tenantId, _branchAId, "Shop electricity bill", 2500m, "Utilities", today, "June bill", _ownerUserId, now);
        typeof(Expense).GetProperty(nameof(Expense.Id))!.SetValue(expense, _expenseAId);
        db.Expenses.Add(expense);

        var sale = Sale.Rehydrate(
            _saleAId, _tenantId, _branchAId, "INV-DOC-001", "TaxInvoice", now,
            null, "Walk-in", null, 100m, 9m, 9m, 118m, 0m, 118m, SaleStatus.Active,
            "Cash", null, null, null, null, null, _ownerUserId, now, null, null);
        var saleItem = SaleItem.Create(_tenantId, _saleAId, _productId, "Sample Item", "General", 1, 100m, 80m, "8517", false, 100m, 9m, 9m, imei: null);
        sale.AddItem(saleItem);
        db.Sales.Add(sale);

        var supplier = Supplier.Create(_tenantId, "Acme Wholesale", "9999999999", "Main Rd", null, null);
        db.Suppliers.Add(supplier);

        var supplierReturn = SupplierReturn.Create(
            _tenantId, _branchAId, "RET-DOC-001", today, supplier.Id, "9999999999", "Main Rd",
            "PayableDeduction", "Damaged", null, _ownerUserId, now);
        typeof(SupplierReturn).GetProperty(nameof(SupplierReturn.Id))!.SetValue(supplierReturn, _supplierReturnAId);
        supplierReturn.AddItem(SupplierReturnItem.Create(
            _tenantId, _supplierReturnAId, _productId, "Sample Item", 1, 80m, 80m, null));
        db.SupplierReturns.Add(supplierReturn);

        // Inactive Tenant B (respects ux_tenants_single_business while allowing cross-tenant RLS verification)
        var otherTenant = Tenant.Create("Other Docs Tenant", subdomain: "other-" + _otherTenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(otherTenant, _otherTenantId);
        otherTenant.Deactivate();
        db.Tenants.Add(otherTenant);

        var otherBranch = Branch.Create(_otherTenantId, "OB", "Other Branch");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(otherBranch, _otherBranchId);
        db.Branches.Add(otherBranch);

        await db.SaveChangesAsync();

        // Insert owner role assignment with null branch_id via raw SQL (composite-key null constraint pattern)
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            _ownerUserId, ownerRole.Id);

        _ownerToken = await LoginAsync($"owner@{_tenantId:N}.test", "Password123!", "dev-owner");
        _buyerToken = await LoginAsync($"buyer@{_tenantId:N}.test", "Password123!", "dev-buyer");
        _expenseToken = await LoginAsync($"exp@{_tenantId:N}.test", "Password123!", "dev-exp");
        _branchBToken = await LoginAsync($"branchb@{_tenantId:N}.test", "Password123!", "dev-branchb");
        _plainToken = await LoginAsync($"plain@{_tenantId:N}.test", "Password123!", "dev-plain");
    }

    private async Task<string> LoginAsync(string email, string password, string deviceId)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = password })
        };
        req.Headers.Add("X-Device-Id", deviceId);
        var resp = await _client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("accessToken").GetString()!;
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT public.delete_tenant_data_for_restore(@t1);
            SELECT public.delete_tenant_data_for_restore(@t2);
            DELETE FROM public.audit_log WHERE tenant_id IN (@t1, @t2);
            DELETE FROM public.tenants WHERE id IN (@t1, @t2);";
        cmd.Parameters.AddWithValue("t1", _tenantId);
        cmd.Parameters.AddWithValue("t2", _otherTenantId);
        await cmd.ExecuteNonQueryAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Purchase_And_Expense_Attachment_Lifecycle_Encrypts_Audits_And_Enforces_Permissions()
    {
        // 1. Configure recovery passphrase so uploaded envelopes carry offline recovery metadata too
        using (var req = CreateJsonRequest(HttpMethod.Post, "/api/security/keys/recovery", _ownerToken, _branchAId,
                   new { recoveryPassphrase = "strong-owner-recovery-passphrase-123" }))
        {
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 2. Upload purchase invoice PDF as buyer (purchases:manage)
        var uploadKey = Guid.NewGuid().ToString("D");
        DocumentAttachmentDto uploadedPurchase;
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   ValidPdf, "../../evil/supplier-inv.pdf", "application/pdf", uploadKey, deviceId: "dev-buyer"))
        {
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            uploadedPurchase = (await res.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
        }

        uploadedPurchase.OwnerType.Should().Be(DocumentOwnerType.Purchase);
        uploadedPurchase.OwnerId.Should().Be(_purchaseAId);
        uploadedPurchase.DocumentKind.Should().Be(DocumentKind.PurchaseInvoice);
        uploadedPurchase.OriginalFileName.Should().Be("supplier-inv.pdf");
        uploadedPurchase.ContentType.Should().Be("application/pdf");
        uploadedPurchase.SizeBytes.Should().Be(ValidPdf.Length);
        uploadedPurchase.PlaintextSha256.Should().Be(DocumentFileValidator.ComputeSha256Hex(ValidPdf));
        uploadedPurchase.StorageBucket.Should().Be("test-documents");
        uploadedPurchase.StorageSha256.Should().NotBe(uploadedPurchase.PlaintextSha256);
        uploadedPurchase.IsEncrypted.Should().BeTrue();
        uploadedPurchase.EncryptionKeyVersion.Should().Be(1);
        uploadedPurchase.UploadedByUserId.Should().Be(_buyerUserId);
        uploadedPurchase.UploadedByDeviceId.Should().Be("dev-buyer");
        uploadedPurchase.OperationId.Should().Be(uploadKey);
        uploadedPurchase.Status.Should().Be(DocumentAttachmentStatus.Active);

        // Raw S3 object is an encrypted JSON envelope containing no plaintext PDF magic bytes
        var rawStored = _storage.GetRaw(uploadedPurchase.StorageBucket, uploadedPurchase.StorageKey);
        rawStored.Should().NotBeNull();
        Encoding.UTF8.GetString(rawStored!.Content).Should().NotContain("%PDF-1.7");
        Encoding.UTF8.GetString(rawStored.Content).Should().Contain("recoveryWrappedTenantKey");

        // 3. Idempotent replay returns same attachment without uploading duplicate object
        var blobCountBeforeReplay = _storage.Count;
        using (var replayReq = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   ValidPdf, "../../evil/supplier-inv.pdf", "application/pdf", uploadKey, deviceId: "dev-buyer"))
        {
            var replayRes = await _client.SendAsync(replayReq);
            replayRes.StatusCode.Should().Be(HttpStatusCode.OK);
            replayRes.Headers.TryGetValues("Idempotent-Replayed", out var vals).Should().BeTrue();
            vals!.Should().Contain("true");
            var replayed = (await replayRes.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
            replayed.Id.Should().Be(uploadedPurchase.Id);
        }
        _storage.Count.Should().Be(blobCountBeforeReplay);

        // Reusing same Idempotency-Key with different bytes fails with 409
        using (var mismatchReq = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   ValidJpeg, "other.jpg", "image/jpeg", uploadKey, deviceId: "dev-buyer"))
        {
            var mismatchRes = await _client.SendAsync(mismatchReq);
            mismatchRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // 4. Download & decrypt returns original bytes + security headers
        using (var dlReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{uploadedPurchase.Id}/content", _buyerToken))
        {
            var dlRes = await _client.SendAsync(dlReq);
            dlRes.StatusCode.Should().Be(HttpStatusCode.OK);
            dlRes.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
            dlRes.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
            dlRes.Headers.GetValues("X-Content-SHA256").Should().Contain(uploadedPurchase.PlaintextSha256);
            var bytes = await dlRes.Content.ReadAsByteArrayAsync();
            bytes.Should().Equal(ValidPdf);
        }

        // 5. List purchase attachments
        using (var listReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/purchases/{_purchaseAId}/attachments", _buyerToken))
        {
            var listRes = await _client.SendAsync(listReq);
            listRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var list = await listRes.Content.ReadFromJsonAsync<List<DocumentAttachmentDto>>();
            list.Should().ContainSingle(d => d.Id == uploadedPurchase.Id);
        }

        // 6. Expense receipt upload/list/download works via shared service
        DocumentAttachmentDto uploadedExpense;
        using (var expReq = CreateMultipartRequest($"/api/expenses/{_expenseAId}/attachments", _expenseToken, _branchAId,
                   ValidPng, "electricity.png", "image/png", Guid.NewGuid().ToString("D")))
        {
            var res = await _client.SendAsync(expReq);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            uploadedExpense = (await res.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
        }
        uploadedExpense.OwnerType.Should().Be(DocumentOwnerType.Expense);
        uploadedExpense.DocumentKind.Should().Be(DocumentKind.ExpenseReceipt);

        using (var dlReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{uploadedExpense.Id}/content", _expenseToken))
        {
            var dlRes = await _client.SendAsync(dlReq);
            dlRes.StatusCode.Should().Be(HttpStatusCode.OK);
            (await dlRes.Content.ReadAsByteArrayAsync()).Should().Equal(ValidPng);
        }

        // 7. Permission & isolation enforcement
        // Plain user without purchases:manage or expenses:manage -> 403
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _plainToken, _branchAId, ValidPdf, "a.pdf", "application/pdf"))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/purchases/{_purchaseAId}/attachments", _plainToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{uploadedPurchase.Id}/content", _plainToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{uploadedExpense.Id}/content", _buyerToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{uploadedPurchase.Id}/content", _expenseToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Requirements §4.3: Workers with purchases:manage have cross-shop access across branches
        using (var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{uploadedPurchase.Id}/content", _branchBToken))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.OK);

        // PostgreSQL RLS branch isolation: when app.all_branches is false and app.branch_ids = Branch B, Branch A doc is hidden
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await ExecAsync(appConn, tx,
                "SELECT set_config('app.tenant_id', @t, true); SELECT set_config('app.all_branches', 'false', true); SELECT set_config('app.branch_ids', @b, true);",
                ("t", _tenantId.ToString()), ("b", _branchBId.ToString()));
            await using var countCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.document_attachments WHERE id = @id;", appConn, tx);
            countCmd.Parameters.AddWithValue("id", uploadedPurchase.Id);
            var visible = (long)(await countCmd.ExecuteScalarAsync())!;
            visible.Should().Be(0, "RLS must isolate document_attachments by branch_id when all_branches is false");
        }

        // Cross-tenant RLS isolation: app role scoped to Tenant B sees 0 document_attachments rows from Tenant A
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await ExecAsync(appConn, tx, "SELECT set_config('app.tenant_id', @t, true); SELECT set_config('app.all_branches', 'true', true);", ("t", _otherTenantId.ToString()));
            await using var countCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.document_attachments WHERE id = @id;", appConn, tx);
            countCmd.Parameters.AddWithValue("id", uploadedPurchase.Id);
            var visible = (long)(await countCmd.ExecuteScalarAsync())!;
            visible.Should().Be(0, "RLS must isolate document_attachments strictly by tenant_id");
        }
    }

    [Fact]
    public async Task Upload_Validation_Rejects_Empty_Oversize_WrongMime_And_MagicMismatch_Without_Storing()
    {
        var countBefore = _storage.Count;

        // Empty
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId, [], "empty.pdf", "application/pdf"))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Wrong MIME
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   "<html>bad</html>"u8.ToArray(), "bad.html", "text/html"))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Magic-byte mismatch (HTML disguised as PDF)
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   "<html>not-a-pdf</html>"u8.ToArray(), "fake.pdf", "application/pdf"))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Magic-byte mismatch (JPEG disguised as PNG)
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   ValidJpeg, "fake.png", "image/png"))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Oversize (> 10 MiB)
        var tooBig = new byte[(10 * 1024 * 1024) + 1];
        ValidPdf.CopyTo(tooBig, 0);
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   tooBig, "huge.pdf", "application/pdf"))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        _storage.Count.Should().Be(countBefore, "rejected uploads must never write objects to S3");
    }

    [Fact]
    public async Task Immutability_Owner_Remove_Replace_And_Database_Guards()
    {
        // Upload initial purchase attachment
        DocumentAttachmentDto original;
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   ValidPdf, "inv-v1.pdf", "application/pdf"))
        {
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            original = (await res.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
        }

        // Non-owner cannot remove or replace
        using (var req = CreateJsonRequest(HttpMethod.Post, $"/api/documents/{original.Id}/remove", _buyerToken, _branchAId, new { reason = "Unauthorized attempt" }))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using (var req = CreateMultipartRequest($"/api/documents/{original.Id}/replace", _buyerToken, _branchAId,
                   ValidJpeg, "inv-v2.jpg", "image/jpeg", reason: "Unauthorized replace"))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner replace requires reason
        using (var req = CreateMultipartRequest($"/api/documents/{original.Id}/replace", _ownerToken, _branchAId,
                   ValidJpeg, "inv-v2.jpg", "image/jpeg", reason: "   "))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Owner replaces original -> original becomes REMOVED linked to replacement, new row is ACTIVE
        DocumentAttachmentDto replacement;
        using (var req = CreateMultipartRequest($"/api/documents/{original.Id}/replace", _ownerToken, _branchAId,
                   ValidJpeg, "inv-v2.jpg", "image/jpeg", reason: "Clearer scan uploaded"))
        {
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            replacement = (await res.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
        }
        replacement.Id.Should().NotBe(original.Id);
        replacement.Status.Should().Be(DocumentAttachmentStatus.Active);

        using (var req = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{original.Id}", _ownerToken))
        {
            var oldMeta = (await (await _client.SendAsync(req)).Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
            oldMeta.Status.Should().Be(DocumentAttachmentStatus.Removed);
            oldMeta.RemovedByUserId.Should().Be(_ownerUserId);
            oldMeta.RemovalReason.Should().Be("Clearer scan uploaded");
            oldMeta.ReplacedByAttachmentId.Should().Be(replacement.Id);
        }

        // Database-level immutability: app role cannot DELETE or alter immutable columns or revert REMOVED -> ACTIVE
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await ExecAsync(appConn, tx, "SELECT set_config('app.tenant_id', @t, true); SELECT set_config('app.all_branches', 'true', true);", ("t", _tenantId.ToString()));

            var actDelete = async () => await ExecAsync(appConn, tx,
                "DELETE FROM public.document_attachments WHERE id = @id;", ("id", replacement.Id));
            await actDelete.Should().ThrowAsync<PostgresException>().Where(ex => ex.SqlState == "42501");
        }

        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await ExecAsync(appConn, tx, "SELECT set_config('app.tenant_id', @t, true); SELECT set_config('app.all_branches', 'true', true);", ("t", _tenantId.ToString()));

            var actTamperHash = async () => await ExecAsync(appConn, tx,
                "UPDATE public.document_attachments SET plaintext_sha256 = @h WHERE id = @id;",
                ("h", new string('a', 64)), ("id", replacement.Id));
            await actTamperHash.Should().ThrowAsync<PostgresException>().Where(ex => ex.SqlState == "22023");
        }

        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await ExecAsync(appConn, tx, "SELECT set_config('app.tenant_id', @t, true); SELECT set_config('app.all_branches', 'true', true);", ("t", _tenantId.ToString()));

            var actRevertRemoved = async () => await ExecAsync(appConn, tx,
                "UPDATE public.document_attachments SET status = 'ACTIVE' WHERE id = @id;",
                ("id", original.Id));
            await actRevertRemoved.Should().ThrowAsync<PostgresException>().Where(ex => ex.SqlState == "22023");
        }

        // Verify original S3 object was retained for audit
        _storage.GetRaw(original.StorageBucket, original.StorageKey).Should().NotBeNull();
    }

    [Fact]
    public async Task Archive_Generated_Pdfs_Integrity_Checks_Tampering_And_Backup_RoundTrip()
    {
        // 1. Archive generated Sale Invoice PDF & Supplier Return PDF
        DocumentAttachmentDto invoiceArchive;
        using (var req = CreateAuthorizedRequest(HttpMethod.Post, $"/api/sales/{_saleAId}/invoice/archive", _ownerToken, _branchAId))
        {
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            invoiceArchive = (await res.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
        }
        invoiceArchive.OwnerType.Should().Be(DocumentOwnerType.SaleInvoice);
        invoiceArchive.DocumentKind.Should().Be(DocumentKind.GeneratedInvoicePdf);

        DocumentAttachmentDto returnArchive;
        using (var req = CreateAuthorizedRequest(HttpMethod.Post, $"/api/supplier-returns/{_supplierReturnAId}/note/archive", _ownerToken, _branchAId))
        {
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            returnArchive = (await res.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
        }
        returnArchive.OwnerType.Should().Be(DocumentOwnerType.SupplierReturn);
        returnArchive.DocumentKind.Should().Be(DocumentKind.GeneratedSupplierReturnPdf);

        // Download returns valid PDF bytes
        using (var dlReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{invoiceArchive.Id}/content", _ownerToken))
        {
            var dlRes = await _client.SendAsync(dlReq);
            dlRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var pdfBytes = await dlRes.Content.ReadAsByteArrayAsync();
            Encoding.ASCII.GetString(pdfBytes.AsSpan(0, 5)).Should().Be("%PDF-");
        }

        // 2. Integrity verification passes when all objects match
        using (var verReq = CreateAuthorizedRequest(HttpMethod.Post, "/api/documents/verify-integrity", _ownerToken))
        {
            var verRes = await _client.SendAsync(verReq);
            verRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var report = (await verRes.Content.ReadFromJsonAsync<DocumentArchiveVerificationResult>())!;
            report.TotalChecked.Should().BeGreaterOrEqualTo(2);
            report.IssueCount.Should().Be(0);
        }

        // 3. Backup export includes DocumentAttachments metadata and import restores it cleanly
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        var accessScope = scope.ServiceProvider.GetRequiredService<IAccessScope>();
        var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();
        accessScope.UseAnonymousTenant(_tenantId);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var exporter = new ExportTenantDataHandler(db, accessScope, _storage, clock);
            var backup = await exporter.Handle(new ExportTenantDataCommand(), CancellationToken.None);
            backup.DocumentAttachments.Should().NotBeNull();
            backup.DocumentAttachments!.Length.Should().BeGreaterOrEqualTo(2);

            var importer = new ImportTenantDataHandler(db, accessScope, objectStorage: _storage);
            var importRes = await importer.Handle(new ImportTenantDataCommand(backup), CancellationToken.None);
            importRes.Success.Should().BeTrue(importRes.ErrorMessage);
            importRes.RecordCounts.Should().ContainKey("document_attachments");
            await tx.CommitAsync();
        }

        // 3b. Import rejects backups with missing encryption key version, foreign owner ID, or missing S3 blob
        using (var negScope = _factory.Services.CreateScope())
        {
            var negDb = negScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
            var negAccess = negScope.ServiceProvider.GetRequiredService<IAccessScope>();
            var negClock = negScope.ServiceProvider.GetRequiredService<IBusinessClock>();
            negAccess.UseAnonymousTenant(_tenantId);
            await using var negTx = await negDb.Database.BeginTransactionAsync();
            var exporter = new ExportTenantDataHandler(negDb, negAccess, _storage, negClock);
            var validBackup = await exporter.Handle(new ExportTenantDataCommand(), CancellationToken.None);

            // Missing encryption key version (backup retains active key v1, but attachment references absent key v99)
            var docJson = JsonSerializer.SerializeToElement(validBackup.DocumentAttachments![0]);
            var missingKeyDoc = JsonSerializer.Deserialize<Dictionary<string, object?>>(docJson.GetRawText())!;
            missingKeyDoc["encryptionKeyVersion"] = 99;
            var missingKeyBackup = validBackup with { DocumentAttachments = [missingKeyDoc] };
            var importer = new ImportTenantDataHandler(negDb, negAccess, objectStorage: _storage);
            var missingKeyRes = await importer.Handle(new ImportTenantDataCommand(missingKeyBackup), CancellationToken.None);
            missingKeyRes.Success.Should().BeFalse();
            missingKeyRes.ErrorMessage.Should().Contain("encryption_key_not_found");

            // Missing owner entity
            var badDoc = JsonSerializer.Deserialize<Dictionary<string, object?>>(docJson.GetRawText())!;
            badDoc["ownerId"] = Guid.NewGuid();
            var badOwnerBackup = validBackup with { DocumentAttachments = [badDoc] };
            var badOwnerRes = await importer.Handle(new ImportTenantDataCommand(badOwnerBackup), CancellationToken.None);
            badOwnerRes.Success.Should().BeFalse();
            badOwnerRes.ErrorMessage.Should().Contain("invalid_backup_reference");

            // Foreign branch ID
            var badBranchDoc = JsonSerializer.Deserialize<Dictionary<string, object?>>(docJson.GetRawText())!;
            badBranchDoc["branchId"] = _otherBranchId;
            var badBranchBackup = validBackup with { DocumentAttachments = [badBranchDoc] };
            var badBranchRes = await importer.Handle(new ImportTenantDataCommand(badBranchBackup), CancellationToken.None);
            badBranchRes.Success.Should().BeFalse();
            badBranchRes.ErrorMessage.Should().Contain("cross_tenant_restore_not_allowed");

            // Foreign uploadedByUserId
            var badUserDoc = JsonSerializer.Deserialize<Dictionary<string, object?>>(docJson.GetRawText())!;
            badUserDoc["uploadedByUserId"] = Guid.NewGuid();
            var badUserBackup = validBackup with { DocumentAttachments = [badUserDoc] };
            var badUserRes = await importer.Handle(new ImportTenantDataCommand(badUserBackup), CancellationToken.None);
            badUserRes.Success.Should().BeFalse();
            badUserRes.ErrorMessage.Should().Contain("cross_tenant_restore_not_allowed");

            // Missing archived blob in S3
            var missingBlobDoc = JsonSerializer.Deserialize<Dictionary<string, object?>>(docJson.GetRawText())!;
            missingBlobDoc["storageKey"] = $"tenants/{_tenantId:D}/missing/does-not-exist.enc.json";
            var missingBlobBackup = validBackup with { DocumentAttachments = [missingBlobDoc] };
            var missingBlobRes = await importer.Handle(new ImportTenantDataCommand(missingBlobBackup), CancellationToken.None);
            missingBlobRes.Success.Should().BeFalse();
            missingBlobRes.ErrorMessage.Should().Contain("attachment_storage_missing");

            await negTx.RollbackAsync();
        }

        // 4. Tamper ciphertext in S3 -> download & verify-integrity fail loudly
        _storage.Tamper(invoiceArchive.StorageBucket, invoiceArchive.StorageKey);
        using (var dlReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{invoiceArchive.Id}/content", _ownerToken))
        {
            var dlRes = await _client.SendAsync(dlReq);
            dlRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await dlRes.Content.ReadAsStringAsync()).Should().Contain("attachment_integrity_failed");
        }

        // 5. Missing blob in S3 -> verify-integrity flags attachment_storage_missing
        await _storage.DeleteAsync(returnArchive.StorageBucket, returnArchive.StorageKey, CancellationToken.None);
        using (var verReq = CreateAuthorizedRequest(HttpMethod.Post, "/api/documents/verify-integrity", _ownerToken))
        {
            var verRes = await _client.SendAsync(verReq);
            var report = (await verRes.Content.ReadFromJsonAsync<DocumentArchiveVerificationResult>())!;
            report.Issues.Should().Contain(i => i.AttachmentId == invoiceArchive.Id && i.IssueCode == "attachment_integrity_failed");
            report.Issues.Should().Contain(i => i.AttachmentId == returnArchive.Id && i.IssueCode == "attachment_storage_missing");
        }

        // 6. Revoking encryption key blocks server-side download of encrypted document
        DocumentAttachmentDto freshDoc;
        using (var req = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
                   ValidPng, "before-revoke.png", "image/png"))
        {
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            freshDoc = (await res.Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
        }

        using (var revReq = CreateJsonRequest(HttpMethod.Post, $"/api/security/keys/{freshDoc.EncryptionKeyVersion}/revoke",
                   _ownerToken, _branchAId, new { reason = "Suspected key compromise" }))
        {
            var revRes = await _client.SendAsync(revReq);
            revRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var dlReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/documents/{freshDoc.Id}/content", _ownerToken))
        {
            var dlRes = await _client.SendAsync(dlReq);
            dlRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await dlRes.Content.ReadAsStringAsync()).Should().Contain("encryption_key_revoked");
        }
    }

    [Fact]
    public async Task Concurrent_First_Uploads_Serialize_Initial_Key_Without_500()
    {
        var req1 = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
            ValidPdf, "concurrent-1.pdf", "application/pdf", Guid.NewGuid().ToString("D"));
        var req2 = CreateMultipartRequest($"/api/purchases/{_purchaseAId}/attachments", _buyerToken, _branchAId,
            ValidPng, "concurrent-2.png", "image/png", Guid.NewGuid().ToString("D"));

        var responses = await Task.WhenAll(_client.SendAsync(req1), _client.SendAsync(req2));
        try
        {
            foreach (var r in responses)
            {
                r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            }

            var doc1 = (await responses[0].Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
            var doc2 = (await responses[1].Content.ReadFromJsonAsync<DocumentAttachmentDto>())!;
            doc1.EncryptionKeyVersion.Should().Be(1);
            doc2.EncryptionKeyVersion.Should().Be(1);
        }
        finally
        {
            foreach (var r in responses) r.Dispose();
            req1.Dispose();
            req2.Dispose();
        }
    }

    private MuhaasibDbContext CreateOwnerDb()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        return new MuhaasibDbContext(options, new NullAccessScope());
    }

    private static void AddUser(
        MuhaasibDbContext db,
        Guid tenantId,
        Guid userId,
        string email,
        string displayName,
        string passwordHash,
        Guid defaultBranchId,
        Guid roleId,
        bool isOwner = false,
        Guid? extraBranchId = null)
    {
        var user = User.Create(tenantId, email, passwordHash, displayName);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, userId);
        db.Users.Add(user);
        db.UserBranches.Add(UserBranch.Create(userId, defaultBranchId, isDefault: true));
        if (extraBranchId.HasValue)
        {
            db.UserBranches.Add(UserBranch.Create(userId, extraBranchId.Value, isDefault: false));
        }
        if (!isOwner)
        {
            db.UserRoleAssignments.Add(UserRoleAssignment.Create(userId, roleId, defaultBranchId));
        }
    }

    private static HttpRequestMessage CreateAuthorizedRequest(
        HttpMethod method,
        string url,
        string token,
        Guid? branchId = null,
        string? deviceId = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (branchId.HasValue)
            req.Headers.Add("X-Branch-Id", branchId.Value.ToString());
        if (!string.IsNullOrWhiteSpace(deviceId))
            req.Headers.Add("X-Device-Id", deviceId);
        return req;
    }

    private static HttpRequestMessage CreateJsonRequest(
        HttpMethod method,
        string url,
        string token,
        Guid branchId,
        object body)
    {
        var req = CreateAuthorizedRequest(method, url, token, branchId);
        req.Content = JsonContent.Create(body);
        return req;
    }

    private static HttpRequestMessage CreateMultipartRequest(
        string url,
        string token,
        Guid branchId,
        byte[] fileBytes,
        string fileName,
        string contentType,
        string? idempotencyKey = null,
        string? reason = null,
        string? deviceId = null)
    {
        var req = CreateAuthorizedRequest(HttpMethod.Post, url, token, branchId, deviceId);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
            req.Headers.Add("Idempotency-Key", idempotencyKey);

        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        if (reason is not null)
        {
            form.Add(new StringContent(reason), "reason");
        }
        req.Content = form;
        return req;
    }

    private static async Task ExecAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class InMemoryObjectStorage : IObjectStorageService
    {
        private readonly ConcurrentDictionary<(string Bucket, string Key), StoredObject> _store = new();

        public int Count => _store.Count;

        public Task<string> UploadAsync(string bucket, string key, byte[] content, string contentType, CancellationToken ct)
        {
            _store[(bucket, key)] = new StoredObject(content.ToArray(), contentType);
            return Task.FromResult($"{bucket}/{key}");
        }

        public Task<StoredObject?> GetAsync(string bucket, string key, CancellationToken ct)
            => Task.FromResult(_store.TryGetValue((bucket, key), out var obj) ? new StoredObject(obj.Content.ToArray(), obj.ContentType) : null);

        public Task DeleteAsync(string bucket, string key, CancellationToken ct)
        {
            _store.TryRemove((bucket, key), out _);
            return Task.CompletedTask;
        }

        public Task EnsureBucketsAsync(CancellationToken ct = default) => Task.CompletedTask;

        public StoredObject? GetRaw(string bucket, string key)
            => _store.TryGetValue((bucket, key), out var obj) ? obj : null;

        public void Tamper(string bucket, string key)
        {
            if (_store.TryGetValue((bucket, key), out var obj) && obj.Content.Length > 0)
            {
                var copy = obj.Content.ToArray();
                copy[0] ^= 0xFF;
                _store[(bucket, key)] = new StoredObject(copy, obj.ContentType);
            }
        }
    }
}
