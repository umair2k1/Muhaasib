using System.Collections.Concurrent;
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
using Muhaasib.Application.Documents;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Purchasing;
using Muhaasib.Application.Purchasing.Extraction;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Purchasing;

[Collection("postgres")]
public class PurchaseExtractionDraftIntegrationTests : IAsyncLifetime
{
    private static readonly byte[] ValidPdf = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<<>>\n%%EOF\n"u8.ToArray();
    private static readonly byte[] ValidPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };

    private readonly PostgresTestFixture _fixture;
    private readonly InMemoryStorage _storage = new();
    private readonly WebApplicationFactory<Program> _enabledFactory;
    private readonly WebApplicationFactory<Program> _disabledFactory;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _branchBUserId = Guid.NewGuid();
    private readonly Guid _supplierId = Guid.NewGuid();
    private Guid _product1Id;
    private Guid _product2Id;

    private string _ownerToken = default!;
    private string _branchBToken = default!;
    private DateOnly _today;

    public PurchaseExtractionDraftIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _enabledFactory = BuildFactory(ocrEnabled: true);
        _disabledFactory = BuildFactory(ocrEnabled: false);
    }

    private WebApplicationFactory<Program> BuildFactory(bool ocrEnabled) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("OcrExtraction:Enabled", ocrEnabled ? "true" : "false");
            builder.UseSetting("ObjectStorage:DocumentsBucket", "test-ocr-docs");
            builder.UseSetting("ObjectStorage:BackupsBucket", "test-ocr-backups");
            builder.UseSetting("ObjectStorage:MediaBucket", "test-ocr-media");
            builder.UseSetting("Encryption:MasterKeyId", "mk-ocr-test-1");
            builder.UseSetting("Encryption:MasterKey", Convert.ToBase64String(Enumerable.Range(10, 32).Select(i => (byte)i).ToArray()));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IObjectStorageService>();
                services.AddSingleton<IObjectStorageService>(_storage);
            });
        });

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("Password123!");
        using (var scope = _enabledFactory.Services.CreateScope())
        {
            _today = scope.ServiceProvider.GetRequiredService<IBusinessClock>().BusinessDate;
        }

        await using var db = CreateOwnerDb();
        var tenant = Tenant.Create("OCR Test Tenant", subdomain: "ocr-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "OA1", "OCR Shop A");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        var branchB = Branch.Create(_tenantId, "OB1", "OCR Shop B");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.AddRange(branchA, branchB);

        var p1 = Product.Create(_tenantId, "Galaxy A15", "Phones", 15000m, 12000m, 18m, "8517");
        var p2 = Product.Create(_tenantId, "USB-C Cable", "Accessories", 500m, 300m, 18m, "8544");
        db.Products.AddRange(p1, p2);
        _product1Id = p1.Id;
        _product2Id = p2.Id;

        var supplier = Supplier.Create(_tenantId, "Shree Ganesh Distributors", "9876543210", "Pune", "Electronics", null);
        typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(supplier, _supplierId);
        db.Suppliers.Add(supplier);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        var buyerRole = Role.Create(_tenantId, "BuyerB", isOwner: false);
        db.Roles.AddRange(ownerRole, buyerRole);
        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(ownerRole.Id, perm));
        db.RolePermissions.Add(RolePermission.Create(buyerRole.Id, PermissionCatalog.PurchasesManage));

        var owner = User.Create(_tenantId, $"owner@{_tenantId:N}.test", passwordHash, "Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerUserId);
        var buyerB = User.Create(_tenantId, $"buyerb@{_tenantId:N}.test", passwordHash, "Buyer B");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(buyerB, _branchBUserId);
        db.Users.AddRange(owner, buyerB);

        db.UserBranches.AddRange(
            UserBranch.Create(_ownerUserId, _branchAId, isDefault: true),
            UserBranch.Create(_ownerUserId, _branchBId, isDefault: false),
            UserBranch.Create(_branchBUserId, _branchBId, isDefault: true));

        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantId, "dev-ocr-owner", "Owner Phone", "Android", _ownerUserId, DateTimeOffset.UtcNow),
            Device.CreateApprovedBootstrap(_tenantId, "dev-ocr-b", "Branch B Phone", "Android", _branchBUserId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@u1, @r1, NULL), (@u2, @r2, @bB);", conn);
        cmd.Parameters.AddWithValue("u1", _ownerUserId);
        cmd.Parameters.AddWithValue("r1", ownerRole.Id);
        cmd.Parameters.AddWithValue("u2", _branchBUserId);
        cmd.Parameters.AddWithValue("r2", buyerRole.Id);
        cmd.Parameters.AddWithValue("bB", _branchBId);
        await cmd.ExecuteNonQueryAsync();

        await _fixture.ApplyPostMigrateAsync();

        _ownerToken = await LoginAsync(_enabledFactory.CreateClient(), $"owner@{_tenantId:N}.test", "Password123!", "dev-ocr-owner");
        _branchBToken = await LoginAsync(_enabledFactory.CreateClient(), $"buyerb@{_tenantId:N}.test", "Password123!", "dev-ocr-b");
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT public.delete_tenant_data_for_restore(@tid); DELETE FROM public.tenants WHERE id = @tid;", conn);
        cmd.Parameters.AddWithValue("tid", _tenantId);
        await cmd.ExecuteNonQueryAsync();

        _enabledFactory.Dispose();
        _disabledFactory.Dispose();
    }

    [Fact]
    public async Task EndToEnd_Draft_Retains_Source_Enforces_Review_And_Human_Confirmation_And_Posts_Atomically()
    {
        var client = _enabledFactory.CreateClient();

        // 0. Status endpoint reports enabled + on-device mode
        using var statusReq = AuthedGet("/api/purchases/extraction-drafts/status", _ownerToken, _branchAId);
        var statusRes = await client.SendAsync(statusReq);
        statusRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var status = await statusRes.Content.ReadFromJsonAsync<InvoiceOcrStatusDto>(JsonOpts);
        status!.Enabled.Should().BeTrue();
        status.OnDeviceOnly.Should().BeTrue();

        // 1. Reject non-on-device cloud extraction payload
        var cloudPayload = new CreatePurchaseExtractionDraftPayload(
            ExtractionSource: PurchaseExtractionSource.OnDeviceOcr,
            ExtractionEngine: "cloud-vision",
            OnDeviceProcessed: false,
            Extracted: new ExtractedInvoicePayload(SupplierInvoiceNo: "OCR-CLOUD-1"));
        var cloudRes = await client.SendAsync(BuildCreateDraftRequest(_ownerToken, _branchAId, ValidPng, "bill.png", "image/png", cloudPayload));
        cloudRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await cloudRes.Content.ReadAsStringAsync()).Should().Contain("extraction_must_be_on_device");
        _storage.Count.Should().Be(0, "rejected cloud extraction must not persist orphaned blobs");

        // 2. Create draft with original PDF + 1 fuzzy/uncertain extracted line
        var validPayload = new CreatePurchaseExtractionDraftPayload(
            ExtractionSource: PurchaseExtractionSource.OnDeviceOcr,
            ExtractionEngine: "mlkit-text-recognition-latin",
            ExtractionEngineVersion: "16.0.1",
            OnDeviceProcessed: true,
            RawOcrText: "Shree Ganesh\nGalaxy A15 2 pcs 12000 18% 24000",
            Extracted: new ExtractedInvoicePayload(
                SupplierName: "Shree Ganesh Distributors",
                SupplierInvoiceNo: "SGE-OCR-01",
                PurchaseDate: _today,
                Lines:
                [
                    new ExtractedInvoiceLinePayload(
                        LineNumber: 1,
                        RawDescription: "Galaxy A15",
                        MatchedProductId: _product1Id,
                        MatchStatus: ExtractionMatchStatus.FuzzyMatch,
                        MatchConfidencePercent: 78,
                        IsUncertain: true,
                        Qty: 2m,
                        PurchaseRate: 12000m,
                        GstRate: 18m)
                ]));

        var createRes = await client.SendAsync(BuildCreateDraftRequest(_ownerToken, _branchAId, ValidPdf, "invoice-01.pdf", "application/pdf", validPayload));
        createRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var draft = (await createRes.Content.ReadFromJsonAsync<PurchaseExtractionDraftDto>(JsonOpts))!;
        draft.Status.Should().Be(PurchaseExtractionDraftStatus.DraftPendingReview);
        draft.OnDeviceProcessed.Should().BeTrue();
        draft.HasUncertainMatches.Should().BeTrue();
        draft.UncertainLineCount.Should().Be(1);
        draft.SourceAttachment.OwnerType.Should().Be(DocumentOwnerType.PurchaseExtractionDraft);
        draft.SourceAttachment.DocumentKind.Should().Be(DocumentKind.PurchaseExtractionSource);
        _storage.Count.Should().Be(1);

        // Verify zero ledger/stock impact before confirmation
        await using (var checkDb = CreateOwnerDb())
        {
            (await checkDb.PurchaseInvoices.IgnoreQueryFilters().CountAsync(pi => pi.TenantId == _tenantId)).Should().Be(0);
            (await checkDb.BranchInventories.IgnoreQueryFilters().CountAsync(bi => bi.TenantId == _tenantId)).Should().Be(0);
        }

        // 3. Direct PostgreSQL RLS enforces both tenant and branch isolation on purchase_extraction_drafts
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            // Wrong tenant -> 0 rows
            await using (var tx = await appConn.BeginTransactionAsync())
            {
                await using (var setCmd = new NpgsqlCommand(
                    "SELECT set_config('app.tenant_id', @t, true), set_config('app.branch_ids', @b, true), set_config('app.all_branches', 'true', true);", appConn, tx))
                {
                    setCmd.Parameters.AddWithValue("t", Guid.NewGuid().ToString());
                    setCmd.Parameters.AddWithValue("b", _branchAId.ToString());
                    await setCmd.ExecuteNonQueryAsync();
                }
                await using var cntCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.purchase_extraction_drafts WHERE id = @id;", appConn, tx);
                cntCmd.Parameters.AddWithValue("id", draft.Id);
                ((long)(await cntCmd.ExecuteScalarAsync())!).Should().Be(0);
                await tx.CommitAsync();
            }
            // Same tenant, Branch B only (all_branches=false) -> 0 rows
            await using (var tx = await appConn.BeginTransactionAsync())
            {
                await using (var setCmd = new NpgsqlCommand(
                    "SELECT set_config('app.tenant_id', @t, true), set_config('app.branch_ids', @b, true), set_config('app.all_branches', 'false', true);", appConn, tx))
                {
                    setCmd.Parameters.AddWithValue("t", _tenantId.ToString());
                    setCmd.Parameters.AddWithValue("b", _branchBId.ToString());
                    await setCmd.ExecuteNonQueryAsync();
                }
                await using var cntCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.purchase_extraction_drafts WHERE id = @id;", appConn, tx);
                cntCmd.Parameters.AddWithValue("id", draft.Id);
                ((long)(await cntCmd.ExecuteScalarAsync())!).Should().Be(0);
                await tx.CommitAsync();
            }
        }

        // Branch B worker with PurchasesManage has cross-shop visibility per §4.3
        using var bGetReq = AuthedGet($"/api/purchases/extraction-drafts/{draft.Id}", _branchBToken, _branchBId);
        var bGetRes = await client.SendAsync(bGetReq);
        bGetRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Backend refuses to confirm straight from DRAFT_PENDING_REVIEW
        var skipReviewRes = await client.SendAsync(AuthedJson(HttpMethod.Post, $"/api/purchases/extraction-drafts/{draft.Id}/confirm", _ownerToken, _branchAId, new
        {
            humanConfirmed = true,
            expectedRowVersion = draft.RowVersion,
            confirmedLineCount = 1,
            confirmedTotalAmount = 28320m
        }));
        skipReviewRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await skipReviewRes.Content.ReadAsStringAsync()).Should().Contain("extraction_review_required");

        // 5. Backend refuses direct post bypass on CreatePurchaseInvoice & legacy StockIn
        var bypassInvoiceRes = await client.SendAsync(AuthedJson(HttpMethod.Post, "/api/purchases/invoices", _ownerToken, _branchAId, new
        {
            purchaseDate = _today.ToString("yyyy-MM-dd"),
            supplierId = _supplierId,
            supplierInvoiceNo = "SGE-OCR-01",
            documentClassification = "INVOICED",
            sourceExtractionDraftId = draft.Id,
            lines = new[] { new { productId = _product1Id, qty = 2m, purchaseRate = 12000m, gstRate = 18m } }
        }));
        bypassInvoiceRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await bypassInvoiceRes.Content.ReadAsStringAsync()).Should().Contain("extraction_draft_direct_post_forbidden");

        var bypassLegacyRes = await client.SendAsync(AuthedJson(HttpMethod.Post, "/api/purchases", _ownerToken, _branchAId, new
        {
            productId = _product1Id,
            qty = 2m,
            purchaseRate = 12000m,
            purchaseDate = _today.ToString("yyyy-MM-dd"),
            sourceExtractionDraftId = draft.Id
        }));
        bypassLegacyRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await bypassLegacyRes.Content.ReadAsStringAsync()).Should().Contain("extraction_draft_direct_post_forbidden");

        // 6. Retained source document cannot be removed or replaced
        var removeAttRes = await client.SendAsync(AuthedJson(HttpMethod.Post, $"/api/documents/{draft.SourceAttachmentId}/remove", _ownerToken, _branchAId, new { reason = "cleanup" }));
        removeAttRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await removeAttRes.Content.ReadAsStringAsync()).Should().Contain("attachment_locked_by_extraction_draft");

        // 7. Review refuses unacknowledged fuzzy match (both with and without sourceLineNumber)
        var unackWithLineNo = await client.SendAsync(AuthedJson(HttpMethod.Put, $"/api/purchases/extraction-drafts/{draft.Id}/review", _ownerToken, _branchAId, new
        {
            expectedRowVersion = draft.RowVersion,
            reviewed = new
            {
                purchaseDate = _today.ToString("yyyy-MM-dd"),
                supplierId = _supplierId,
                supplierInvoiceNo = "SGE-OCR-01",
                documentClassification = "INVOICED",
                lines = new[] { new { productId = _product1Id, qty = 2m, purchaseRate = 12000m, gstRate = 18m, sourceLineNumber = 1, uncertainMatchAcknowledged = false } }
            }
        }));
        unackWithLineNo.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await unackWithLineNo.Content.ReadAsStringAsync()).Should().Contain("extraction_uncertain_match_unacknowledged");

        var unackOmittedLineNo = await client.SendAsync(AuthedJson(HttpMethod.Put, $"/api/purchases/extraction-drafts/{draft.Id}/review", _ownerToken, _branchAId, new
        {
            expectedRowVersion = draft.RowVersion,
            reviewed = new
            {
                purchaseDate = _today.ToString("yyyy-MM-dd"),
                supplierId = _supplierId,
                supplierInvoiceNo = "SGE-OCR-01",
                documentClassification = "INVOICED",
                lines = new[] { new { productId = _product1Id, qty = 2m, purchaseRate = 12000m, gstRate = 18m } }
            }
        }));
        unackOmittedLineNo.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await unackOmittedLineNo.Content.ReadAsStringAsync()).Should().Contain("extraction_uncertain_match_unacknowledged");

        // 8. Valid review acknowledging line 1 transitions to REVIEWED_AWAITING_CONFIRMATION
        var reviewRes = await client.SendAsync(AuthedJson(HttpMethod.Put, $"/api/purchases/extraction-drafts/{draft.Id}/review", _ownerToken, _branchAId, new
        {
            expectedRowVersion = draft.RowVersion,
            reviewed = new
            {
                purchaseDate = _today.ToString("yyyy-MM-dd"),
                supplierId = _supplierId,
                supplierName = "Shree Ganesh Distributors",
                supplierInvoiceNo = "SGE-OCR-01",
                documentClassification = "INVOICED",
                lines = new[]
                {
                    new { productId = _product1Id, qty = 2m, purchaseRate = 12000m, gstRate = 18m, isTaxCreditable = true, sourceLineNumber = 1, uncertainMatchAcknowledged = true }
                }
            }
        }));
        reviewRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var reviewed = (await reviewRes.Content.ReadFromJsonAsync<PurchaseExtractionDraftDto>(JsonOpts))!;
        reviewed.Status.Should().Be(PurchaseExtractionDraftStatus.ReviewedAwaitingConfirmation);
        reviewed.ComputedTotalAmount.Should().Be(28320.00m);

        // Still zero ledger impact!
        await using (var checkDb = CreateOwnerDb())
        {
            (await checkDb.PurchaseInvoices.IgnoreQueryFilters().CountAsync(pi => pi.TenantId == _tenantId)).Should().Be(0);
        }

        // 9. Confirm refuses humanConfirmed=false and mismatched totals
        var noConfirmRes = await client.SendAsync(AuthedJson(HttpMethod.Post, $"/api/purchases/extraction-drafts/{draft.Id}/confirm", _ownerToken, _branchAId, new
        {
            humanConfirmed = false,
            expectedRowVersion = reviewed.RowVersion,
            confirmedLineCount = 1,
            confirmedTotalAmount = 28320.00m
        }));
        noConfirmRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await noConfirmRes.Content.ReadAsStringAsync()).Should().Contain("extraction_human_confirmation_required");

        var mismatchRes = await client.SendAsync(AuthedJson(HttpMethod.Post, $"/api/purchases/extraction-drafts/{draft.Id}/confirm", _ownerToken, _branchAId, new
        {
            humanConfirmed = true,
            expectedRowVersion = reviewed.RowVersion,
            confirmedLineCount = 1,
            confirmedTotalAmount = 28000.00m
        }));
        mismatchRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await mismatchRes.Content.ReadAsStringAsync()).Should().Contain("extraction_confirmation_mismatch");

        // 10. Valid explicit confirmation atomically posts invoice + stock + ledger + source link
        var confirmRes = await client.SendAsync(AuthedJson(HttpMethod.Post, $"/api/purchases/extraction-drafts/{draft.Id}/confirm", _ownerToken, _branchAId, new
        {
            humanConfirmed = true,
            expectedRowVersion = reviewed.RowVersion,
            confirmedLineCount = 1,
            confirmedTotalAmount = 28320.00m
        }));
        confirmRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var confirmed = (await confirmRes.Content.ReadFromJsonAsync<ConfirmPurchaseExtractionDraftResult>(JsonOpts))!;
        confirmed.Draft.Status.Should().Be(PurchaseExtractionDraftStatus.ConfirmedPosted);
        confirmed.Draft.PostedPurchaseInvoiceId.Should().Be(confirmed.PurchaseInvoice.Id);
        confirmed.PurchaseInvoice.SourceExtractionDraftId.Should().Be(draft.Id);
        confirmed.PurchaseInvoice.SourceAttachmentId.Should().Be(draft.SourceAttachmentId);
        confirmed.PurchaseInvoice.TotalAmount.Should().Be(28320.00m);

        // Invoice attachments endpoint surfaces the immutable extraction source document
        using var invAttReq = AuthedGet($"/api/purchases/invoices/{confirmed.PurchaseInvoice.Id}/attachments", _ownerToken, _branchAId);
        var invAttRes = await client.SendAsync(invAttReq);
        invAttRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var attachments = (await invAttRes.Content.ReadFromJsonAsync<List<DocumentAttachmentDto>>(JsonOpts))!;
        attachments.Should().ContainSingle(a => a.Id == draft.SourceAttachmentId && a.DocumentKind == DocumentKind.PurchaseExtractionSource);

        // Re-confirm fails with conflict
        var reConfirmRes = await client.SendAsync(AuthedJson(HttpMethod.Post, $"/api/purchases/extraction-drafts/{draft.Id}/confirm", _ownerToken, _branchAId, new
        {
            humanConfirmed = true,
            expectedRowVersion = confirmed.Draft.RowVersion,
            confirmedLineCount = 1,
            confirmedTotalAmount = 28320.00m
        }));
        reConfirmRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Reject_Draft_Is_Terminal_And_Disabled_Module_Preserves_Core_Flows()
    {
        // Reject flow on enabled host
        var enabledClient = _enabledFactory.CreateClient();
        var payload = new CreatePurchaseExtractionDraftPayload(
            ExtractionSource: PurchaseExtractionSource.OnDeviceOcr,
            ExtractionEngine: "mlkit-text-recognition-latin",
            OnDeviceProcessed: true,
            Extracted: new ExtractedInvoicePayload(SupplierInvoiceNo: "REJ-1"));
        var createRes = await enabledClient.SendAsync(BuildCreateDraftRequest(_ownerToken, _branchAId, ValidPng, "rej.png", "image/png", payload));
        createRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var draft = (await createRes.Content.ReadFromJsonAsync<PurchaseExtractionDraftDto>(JsonOpts))!;

        var rejectRes = await enabledClient.SendAsync(AuthedJson(HttpMethod.Post, $"/api/purchases/extraction-drafts/{draft.Id}/reject", _ownerToken, _branchAId, new
        {
            reason = "Blurry duplicate photo",
            expectedRowVersion = draft.RowVersion
        }));
        rejectRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var rejected = (await rejectRes.Content.ReadFromJsonAsync<PurchaseExtractionDraftDto>(JsonOpts))!;
        rejected.Status.Should().Be(PurchaseExtractionDraftStatus.Rejected);

        // Host kill-switch disabled: OCR endpoints return 404 module_disabled, status returns enabled=false, core purchase succeeds!
        var disabledClient = _disabledFactory.CreateClient();
        using var statusReq = AuthedGet("/api/purchases/extraction-drafts/status", _ownerToken, _branchAId);
        var statusRes = await disabledClient.SendAsync(statusReq);
        statusRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await statusRes.Content.ReadFromJsonAsync<InvoiceOcrStatusDto>(JsonOpts))!.Enabled.Should().BeFalse();

        using var listReq = AuthedGet("/api/purchases/extraction-drafts", _ownerToken, _branchAId);
        var listRes = await disabledClient.SendAsync(listReq);
        listRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await listRes.Content.ReadAsStringAsync()).Should().Contain("module_disabled");

        // Core manual purchase invoice works identically when OCR module is disabled
        var manualPurchaseRes = await disabledClient.SendAsync(AuthedJson(HttpMethod.Post, "/api/purchases/invoices", _ownerToken, _branchAId, new
        {
            purchaseDate = _today.ToString("yyyy-MM-dd"),
            supplierId = _supplierId,
            supplierInvoiceNo = "CORE-NO-OCR-1",
            documentClassification = "INVOICED",
            lines = new[] { new { productId = _product2Id, qty = 3m, purchaseRate = 300m, gstRate = 18m } }
        }));
        manualPurchaseRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Direct bypass attempt is STILL blocked even with OCR module disabled
        var bypassRes = await disabledClient.SendAsync(AuthedJson(HttpMethod.Post, "/api/purchases/invoices", _ownerToken, _branchAId, new
        {
            purchaseDate = _today.ToString("yyyy-MM-dd"),
            supplierId = _supplierId,
            supplierInvoiceNo = "CORE-BYPASS-1",
            documentClassification = "INVOICED",
            sourceExtractionDraftId = draft.Id,
            lines = new[] { new { productId = _product2Id, qty = 1m, purchaseRate = 300m } }
        }));
        bypassRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await bypassRes.Content.ReadAsStringAsync()).Should().Contain("extraction_draft_direct_post_forbidden");
    }

    [Fact]
    public async Task Backup_Export_And_Restore_Preserves_Extraction_Draft_Lineage()
    {
        var client = _enabledFactory.CreateClient();
        var payload = new CreatePurchaseExtractionDraftPayload(
            ExtractionSource: PurchaseExtractionSource.OnDeviceOcr,
            ExtractionEngine: "mlkit-text-recognition-latin",
            OnDeviceProcessed: true,
            Extracted: new ExtractedInvoicePayload(SupplierInvoiceNo: "BKP-OCR-1"));
        var createRes = await client.SendAsync(BuildCreateDraftRequest(_ownerToken, _branchAId, ValidPdf, "bkp.pdf", "application/pdf", payload));
        createRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var draft = (await createRes.Content.ReadFromJsonAsync<PurchaseExtractionDraftDto>(JsonOpts))!;

        using var scope = _enabledFactory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        var accessScope = scope.ServiceProvider.GetRequiredService<IAccessScope>();
        var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();
        accessScope.UseAnonymousTenant(_tenantId);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var exporter = new ExportTenantDataHandler(
                db,
                accessScope,
                _storage,
                clock,
                Microsoft.Extensions.Options.Options.Create(new ObjectStorageOptions { BackupsBucket = "test-ocr-backups" }));
            var backup = await exporter.Handle(new ExportTenantDataCommand(UploadPlaintextToStorage: false), CancellationToken.None);
            backup.PurchaseExtractionDrafts.Should().NotBeNull();
            backup.PurchaseExtractionDrafts!.Should().HaveCount(1);

            var importer = new ImportTenantDataHandler(db, accessScope, clock: clock, objectStorage: _storage);
            var restoreResult = await importer.Handle(new ImportTenantDataCommand(backup), CancellationToken.None);
            restoreResult.Success.Should().BeTrue(restoreResult.ErrorMessage);
            restoreResult.RecordCounts.Should().ContainKey("purchase_extraction_drafts").WhoseValue.Should().Be(1);
            await tx.CommitAsync();
        }

        await using var verifyDb = CreateOwnerDb();
        (await verifyDb.PurchaseExtractionDrafts.IgnoreQueryFilters().AnyAsync(d => d.Id == draft.Id && d.SourceAttachmentId == draft.SourceAttachmentId))
            .Should().BeTrue();
    }

    [Fact]
    public async Task Tenant_Feature_Flag_False_Disables_Ocr_Module_Even_When_Host_Enabled()
    {
        await using (var db = CreateOwnerDb())
        {
            var tenant = await db.Tenants.FirstAsync(t => t.Id == _tenantId);
            tenant.SetFeatures("""{"ocr_invoice_extraction":false}""");
            await db.SaveChangesAsync();
        }

        try
        {
            var client = _enabledFactory.CreateClient();
            using var statusReq = AuthedGet("/api/purchases/extraction-drafts/status", _ownerToken, _branchAId);
            var statusRes = await client.SendAsync(statusReq);
            statusRes.StatusCode.Should().Be(HttpStatusCode.OK);
            (await statusRes.Content.ReadFromJsonAsync<InvoiceOcrStatusDto>(JsonOpts))!.Enabled.Should().BeFalse();

            using var listReq = AuthedGet("/api/purchases/extraction-drafts", _ownerToken, _branchAId);
            var listRes = await client.SendAsync(listReq);
            listRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await listRes.Content.ReadAsStringAsync()).Should().Contain("module_disabled");
        }
        finally
        {
            await using var db = CreateOwnerDb();
            var tenant = await db.Tenants.FirstAsync(t => t.Id == _tenantId);
            tenant.SetFeatures("{}");
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task ReviewAndConfirm_WithInlineNewProduct_AtomicallyCreatesProductVariantAndBarcode()
    {
        var client = _enabledFactory.CreateClient();
        var barcode = $"890{Random.Shared.NextInt64(1000000000, 9999999999)}";
        var payload = new CreatePurchaseExtractionDraftPayload(
            ExtractionSource: PurchaseExtractionSource.OnDeviceOcr,
            ExtractionEngine: "mlkit-text-recognition-latin",
            OnDeviceProcessed: true,
            Extracted: new ExtractedInvoicePayload(
                SupplierName: "Jain Corporation",
                SupplierGstin: "27AALPJ3962F1ZK",
                SupplierInvoiceNo: "JC-INLINE-01",
                PurchaseDate: _today,
                DocumentClassification: PurchaseDocumentClassification.Invoiced,
                PrintedBillTotal: 607.51m,
                TemplateId: "tally_a",
                MathVerified: true,
                MathDiscrepancy: 0m,
                Lines:
                [
                    new ExtractedInvoiceLinePayload(
                        LineNumber: 1,
                        RawDescription: "LAOPALA NOVO CUP REGULAR",
                        MatchStatus: ExtractionMatchStatus.Unmatched,
                        MatchConfidencePercent: 0,
                        IsUncertain: true,
                        Qty: 3m,
                        PurchaseRate: 317.80m,
                        LineDiscount: 438.56m,
                        HsnCode: "70134900",
                        GstRate: 18m,
                        Unit: "pcs",
                        Mrp: 375.00m,
                        IsTaxCreditable: true)
                ]));

        using var createReq = BuildCreateDraftRequest(_ownerToken, _branchAId, ValidPng, "tally.png", "image/png", payload);
        var createRes = await client.SendAsync(createReq);
        createRes.StatusCode.Should().Be(HttpStatusCode.OK, await createRes.Content.ReadAsStringAsync());
        var draft = (await createRes.Content.ReadFromJsonAsync<PurchaseExtractionDraftDto>(JsonOpts))!;

        var reviewBody = new
        {
            expectedRowVersion = draft.RowVersion,
            reviewed = new
            {
                purchaseDate = _today,
                supplierId = _supplierId,
                supplierInvoiceNo = "JC-INLINE-01",
                documentClassification = PurchaseDocumentClassification.Invoiced,
                printedBillTotal = 607.51m,
                lines = new[]
                {
                    new
                    {
                        productId = (Guid?)null,
                        qty = 3m,
                        purchaseRate = 317.80m,
                        lineDiscount = 438.56m,
                        hsnCode = "70134900",
                        gstRate = 18m,
                        isTaxCreditable = true,
                        unit = "pcs",
                        sourceLineNumber = 1,
                        uncertainMatchAcknowledged = false,
                        newProduct = new
                        {
                            name = "LAOPALA NOVO CUP REGULAR",
                            category = (string?)null,
                            sellPrice = 350.00m,
                            mrp = 375.00m,
                            exchangePrice = 300.00m,
                            gstRate = 18m,
                            isTaxable = true,
                            hsnCode = "70134900",
                            barcode,
                            unitOfMeasure = "pcs",
                            allowDecimalQty = false,
                            isSerialized = false
                        }
                    }
                }
            }
        };

        using var reviewReq = AuthedJson(HttpMethod.Put, $"/api/purchases/extraction-drafts/{draft.Id}/review", _ownerToken, _branchAId, reviewBody);
        var reviewRes = await client.SendAsync(reviewReq);
        reviewRes.StatusCode.Should().Be(HttpStatusCode.OK, await reviewRes.Content.ReadAsStringAsync());
        var reviewed = (await reviewRes.Content.ReadFromJsonAsync<PurchaseExtractionDraftDto>(JsonOpts))!;
        reviewed.Status.Should().Be(PurchaseExtractionDraftStatus.ReviewedAwaitingConfirmation);
        reviewed.ComputedTotalAmount.Should().Be(607.51m);

        var confirmBody = new
        {
            humanConfirmed = true,
            expectedRowVersion = reviewed.RowVersion,
            confirmedLineCount = reviewed.LineCount,
            confirmedTotalAmount = reviewed.ComputedTotalAmount!.Value
        };
        using var confirmReq = AuthedJson(HttpMethod.Post, $"/api/purchases/extraction-drafts/{draft.Id}/confirm", _ownerToken, _branchAId, confirmBody);
        var confirmRes = await client.SendAsync(confirmReq);
        confirmRes.StatusCode.Should().Be(HttpStatusCode.OK, await confirmRes.Content.ReadAsStringAsync());
        var confirmed = (await confirmRes.Content.ReadFromJsonAsync<ConfirmPurchaseExtractionDraftResult>(JsonOpts))!;
        confirmed.Draft.Status.Should().Be(PurchaseExtractionDraftStatus.ConfirmedPosted);
        confirmed.PurchaseInvoice.Lines.Should().HaveCount(1);

        var createdProductId = confirmed.PurchaseInvoice.Lines[0].ProductId;
        await using var verifyDb = CreateOwnerDb();
        var product = await verifyDb.Products.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == createdProductId);
        product.Should().NotBeNull();
        product!.Name.Should().Be("LAOPALA NOVO CUP REGULAR");
        product.Category.Should().BeNull();
        product.Mrp.Should().Be(375.00m);
        product.ExchangePrice.Should().Be(300.00m);
        product.SellPrice.Should().Be(350.00m);
        (await verifyDb.Set<ProductBarcode>().IgnoreQueryFilters().AnyAsync(b => b.TenantId == _tenantId && b.ProductId == createdProductId && b.NormalizedBarcode == barcode))
            .Should().BeTrue();
    }

    private MuhaasibDbContext CreateOwnerDb()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        return new MuhaasibDbContext(options, new NullAccessScope());
    }

    private static async Task<string> LoginAsync(HttpClient client, string email, string password, string deviceId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email, password, deviceId, deviceName = deviceId, platform = "Android" })
        };
        req.Headers.Add("X-Device-Id", deviceId);
        var res = await client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private static HttpRequestMessage AuthedGet(string url, string token, Guid branchId)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", branchId.ToString("D"));
        return req;
    }

    private static HttpRequestMessage AuthedJson(HttpMethod method, string url, string token, Guid branchId, object body)
    {
        var req = new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", branchId.ToString("D"));
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        return req;
    }

    private static HttpRequestMessage BuildCreateDraftRequest(
        string token,
        Guid branchId,
        byte[] bytes,
        string fileName,
        string contentType,
        CreatePurchaseExtractionDraftPayload payload)
    {
        var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(fileContent, "file", fileName);
        content.Add(new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "text/plain"), "payloadJson");

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/purchases/extraction-drafts") { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", branchId.ToString("D"));
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        return req;
    }

    private sealed class InMemoryStorage : IObjectStorageService
    {
        private readonly ConcurrentDictionary<string, StoredObject> _items = new();
        public int Count => _items.Count;

        public Task<string> UploadAsync(string bucket, string key, byte[] content, string contentType, CancellationToken ct)
        {
            _items[$"{bucket}/{key}"] = new StoredObject(content.ToArray(), contentType);
            return Task.FromResult(key);
        }

        public Task<StoredObject?> GetAsync(string bucket, string key, CancellationToken ct) =>
            Task.FromResult(_items.TryGetValue($"{bucket}/{key}", out var obj) ? obj : null);

        public Task DeleteAsync(string bucket, string key, CancellationToken ct)
        {
            _items.TryRemove($"{bucket}/{key}", out _);
            return Task.CompletedTask;
        }

        public Task EnsureBucketsAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
