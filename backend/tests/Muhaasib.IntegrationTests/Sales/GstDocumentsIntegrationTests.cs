using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Reporting.GstSummary;
using Muhaasib.Application.Reporting.Gstr1Export;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.CreditNotes;
using Muhaasib.Application.Sales.DeliveryChallans;
using Muhaasib.Application.Sales.PaymentReceipts;
using Muhaasib.Application.Suppliers.CreateReturn;
using Muhaasib.Application.Suppliers.DebitNotes;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class GstDocumentsIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchKaId = Guid.NewGuid();
    private readonly Guid _branchMhId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _workerId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _taxableProductId = Guid.NewGuid();
    private readonly Guid _exemptProductId = Guid.NewGuid();
    private readonly Guid _interStateCustomerId = Guid.NewGuid();
    private readonly Guid _supplierId = Guid.NewGuid();

    private const string BranchKaGstin = "29ABCDE1234F1Z5";
    private const string BranchMhGstin = "27VWXYZ9876G2Z4";
    private const string CustomerMhGstin = "27AAACU9603R1ZM";
    private const string SupplierMhGstin = "27BBBCU9603R1ZN";
    private const string DeviceId = "gst-doc-device";

    public GstDocumentsIntegrationTests(PostgresTestFixture fixture)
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
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());

        var tenant = Tenant.Create("GST Docs Tenant", timezone: "Asia/Kolkata", subdomain: "gstdoc-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchKa = Branch.Create(_tenantId, "K01", "Bengaluru Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchKa, _branchKaId);
        branchKa.UpdateProfile("Bengaluru Shop", "MG Road", "9999999991", "ka@test.local", BranchKaGstin);
        db.Branches.Add(branchKa);

        var branchMh = Branch.Create(_tenantId, "M01", "Mumbai Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchMh, _branchMhId);
        branchMh.UpdateProfile("Mumbai Shop", "Link Road", "9999999992", "mh@test.local", BranchMhGstin);
        db.Branches.Add(branchMh);

        var pw = _hasher.Hash("Password123!");
        var owner = User.Create(_tenantId, $"owner-{_ownerId:N}@test.local", pw, "Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        var worker = User.Create(_tenantId, $"worker-{_workerId:N}@test.local", pw, "Worker");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerId);
        db.Users.AddRange(owner, worker);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Cashier", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.AddRange(ownerRole, workerRole);
        foreach (var perm in PermissionCatalog.All)
        {
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));
        }
        db.RolePermissions.Add(RolePermission.Create(_workerRoleId, PermissionCatalog.PosCheckout));
        db.RolePermissions.Add(RolePermission.Create(_workerRoleId, PermissionCatalog.SalesRefund));

        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO public.user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            _ownerId, _ownerRoleId);
        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_workerId, _workerRoleId, _branchKaId));
        db.UserBranches.Add(UserBranch.Create(_ownerId, _branchKaId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_ownerId, _branchMhId, isDefault: false));
        db.UserBranches.Add(UserBranch.Create(_workerId, _branchKaId, isDefault: true));

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, DeviceId, "GST Test Device", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow));

        var taxableProd = Product.Create(_tenantId, "Steel Cooker 5L", "Cookers", 1180m, 800m, 18m, "7615");
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(taxableProd, _taxableProductId);
        var exemptProd = Product.Create(_tenantId, "Exempt Utensil", "Exempt", 500m, 350m, 0m, "7323");
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(exemptProd, _exemptProductId);
        exemptProd.SetTaxable(false);
        db.Products.AddRange(taxableProd, exemptProd);

        db.BranchInventories.Add(BranchInventory.Rehydrate(Guid.NewGuid(), _tenantId, _branchKaId, _taxableProductId, 50, 800m, null, 0));
        db.BranchInventories.Add(BranchInventory.Rehydrate(Guid.NewGuid(), _tenantId, _branchKaId, _exemptProductId, 50, 350m, null, 0));
        db.BranchInventories.Add(BranchInventory.Rehydrate(Guid.NewGuid(), _tenantId, _branchMhId, _taxableProductId, 50, 800m, null, 0));

        var mhCustomer = Customer.Create(_tenantId, "Mumbai Retail Corp", "9876543210", CustomerMhGstin);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(mhCustomer, _interStateCustomerId);
        db.Customers.Add(mhCustomer);

        var supplier = Supplier.Create(_tenantId, "MH Wholesale Ltd", "9876500000", "Pune", "Cookers", null, gstin: SupplierMhGstin);
        typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(supplier, _supplierId);
        db.Suppliers.Add(supplier);

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT public.delete_tenant_data_for_restore(@tId); DELETE FROM public.tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        await cmd.ExecuteNonQueryAsync();
        _client.Dispose();
        _factory.Dispose();
    }

    private string Token(bool isOwner = true)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var userId = isOwner ? _ownerId : _workerId;
        var perms = isOwner ? PermissionCatalog.All : new[] { PermissionCatalog.PosCheckout, PermissionCatalog.SalesRefund };
        var (token, _) = jwt.IssueAccessToken(
            userId, _tenantId, allBranches: isOwner,
            branchIds: isOwner ? new[] { _branchKaId, _branchMhId } : new[] { _branchKaId },
            perms, tokenVersion: 1, isOwner: isOwner, deviceId: DeviceId);
        return token;
    }

    private HttpRequestMessage CreateReq(HttpMethod method, string url, object? body = null, Guid? branchId = null, bool isOwner = true, string? idemKey = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(isOwner));
        req.Headers.Add(BranchContextMiddleware.HeaderName, (branchId ?? _branchKaId).ToString());
        if (idemKey is not null) req.Headers.Add("Idempotency-Key", idemKey);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task FullGstDocumentLifecycle_Igst_BillOfSupply_CashMemo_Quotation_CreditNote_DebitNote_Challan_Receipt_And_Reports()
    {
        // 1. Inter-state GST Tax Invoice (KA branch -> MH customer = IGST 180, CGST 0, SGST 0)
        var igstResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_taxableProductId, 2, null, false, null) },
                _interStateCustomerId, null, 0m, InvoiceType.TaxInvoice,
                new[] { new CheckoutPayment(PaymentMode.UPI, 2360m) },
                "Inter-state order"),
            idemKey: Guid.NewGuid().ToString("N")));
        igstResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var igstSale = (await igstResp.Content.ReadFromJsonAsync<CheckoutResult>())!;
        igstSale.InvoiceNumber.Should().StartWith("K01/").And.HaveLength(16);

        var igstDetail = (await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/sales/{igstSale.SaleId}"))).Content.ReadFromJsonAsync<Muhaasib.Application.Sales.GetSaleById.SaleDetailDto>())!;
        igstDetail.TotalTaxable.Should().Be(2000m);
        igstDetail.TotalCgst.Should().Be(0m);
        igstDetail.TotalSgst.Should().Be(0m);
        igstDetail.TotalIgst.Should().Be(360m);
        igstDetail.PlaceOfSupplyStateCode.Should().Be("27");

        // Tax Invoice PDF renders with IGST
        var invPdf = await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/sales/{igstSale.SaleId}/invoice.pdf"))).Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(invPdf[..4]).Should().Be("%PDF");

        // 2. Payment Receipt issued for checkout payment (idempotent reuse)
        var paymentId = igstDetail.Payments[0].Id;
        var receiptResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/sales/payment-receipts",
            new IssuePaymentReceiptCommand(CustomerPaymentId: paymentId, Notes: "Received via UPI")));
        receiptResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var receipt = (await receiptResp.Content.ReadFromJsonAsync<PaymentReceiptDto>())!;
        receipt.ReceiptNumber.Should().StartWith("K01/PR").And.MatchRegex(@"^K01/PR\d{4}/\d{5}$");
        receipt.Amount.Should().Be(2360m);

        var receiptReuse = (await (await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/sales/payment-receipts",
            new IssuePaymentReceiptCommand(CustomerPaymentId: paymentId)))).Content.ReadFromJsonAsync<PaymentReceiptDto>())!;
        receiptReuse.Id.Should().Be(receipt.Id);

        var receiptPdf = await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/sales/payment-receipts/{receipt.Id}/pdf"))).Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(receiptPdf[..4]).Should().Be("%PDF");

        // 3. Bill of Supply rejects taxable item, succeeds on exempt item
        var badBosResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_taxableProductId, 1, null, false, null) },
                null, "Walk-in", 0m, InvoiceType.BillOfSupply,
                new[] { new CheckoutPayment(PaymentMode.Cash, 1180m) },
                null),
            idemKey: Guid.NewGuid().ToString("N")));
        badBosResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var bosResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_exemptProductId, 1, null, false, null) },
                null, "Walk-in Exempt", 0m, InvoiceType.BillOfSupply,
                new[] { new CheckoutPayment(PaymentMode.Cash, 500m) },
                null),
            idemKey: Guid.NewGuid().ToString("N")));
        bosResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var bos = (await bosResp.Content.ReadFromJsonAsync<CheckoutResult>())!;
        bos.InvoiceNumber.Should().StartWith("K01/BS");
        var bosPdf = await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/sales/{bos.SaleId}/invoice.pdf"))).Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(bosPdf[..4]).Should().Be("%PDF");

        // 4. Cash Memo rejects unpaid balance, succeeds when paid in full
        var badMemoResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_taxableProductId, 1, null, false, null) },
                null, "Walk-in", 0m, InvoiceType.CashMemo,
                Array.Empty<CheckoutPayment>(),
                null),
            idemKey: Guid.NewGuid().ToString("N")));
        badMemoResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var memoResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/pos/checkout",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_taxableProductId, 1, null, false, null) },
                null, "Counter Customer", 0m, InvoiceType.CashMemo,
                new[] { new CheckoutPayment(PaymentMode.Cash, 1180m) },
                null),
            idemKey: Guid.NewGuid().ToString("N")));
        memoResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var memo = (await memoResp.Content.ReadFromJsonAsync<CheckoutResult>())!;
        memo.InvoiceNumber.Should().StartWith("K01/CM");

        // 5. Quotation does not deduct stock and uses QT series
        var qtResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/pos/quotation",
            new PosController_CreateEstimateShape(
                new[] { new CheckoutCartLine(_taxableProductId, 5, null, false, null) },
                null, "Prospect", 0m, Array.Empty<CheckoutPayment>(), "Valid 7 days")));
        qtResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var qt = (await qtResp.Content.ReadFromJsonAsync<CheckoutResult>())!;
        qt.InvoiceNumber.Should().StartWith("K01/QT");

        // 6. Delivery Challan (non-revenue, Rule 55 PDF)
        var dcResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/sales/delivery-challans",
            new CreateDeliveryChallanCommand(
                DeliveryChallanType.OnApproval, _interStateCustomerId, null, null, "Andheri West", "27",
                "KA01AB1234", "Self", "Trial dispatch",
                new[] { new DeliveryChallanLineInput(_taxableProductId, null, "Steel Cooker 5L", "7615", 1, 1180m) })));
        dcResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var dc = (await dcResp.Content.ReadFromJsonAsync<DeliveryChallanDetailDto>())!;
        dc.ChallanNumber.Should().StartWith("K01/DC");
        var dcPdf = await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/sales/delivery-challans/{dc.Id}/pdf"))).Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(dcPdf[..4]).Should().Be("%PDF");

        // 7. Linked Sales Return -> Credit Note (via RefundSale, damaged item routed to damaged stock)
        var refundResp = await _client.SendAsync(CreateReq(HttpMethod.Post, $"/api/sales/{igstSale.SaleId}/refund",
            new { saleItemIds = new[] { igstDetail.Items[0].Id }, reason = "Defective lid", refundAmount = 1180m, damagedSaleItemIds = new[] { igstDetail.Items[0].Id } }));
        refundResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var cnList = (await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/sales/credit-notes?originalSaleId={igstSale.SaleId}"))).Content.ReadFromJsonAsync<PagedResult<CreditNoteSummaryDto>>())!;
        cnList.Items.Should().HaveCount(1);
        var linkedCn = cnList.Items[0];
        linkedCn.CreditNoteNumber.Should().StartWith("K01/CN");
        linkedCn.TotalIgst.Should().Be(180m);
        linkedCn.TotalCgst.Should().Be(0m);
        linkedCn.TotalSgst.Should().Be(0m);

        var cnPdf = await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/sales/credit-notes/{linkedCn.Id}/pdf"))).Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(cnPdf[..4]).Should().Be("%PDF");

        // 8. No-bill Return Credit Note requires owner-approved ApprovalRequest + evidence
        var unapprovedResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/sales/credit-notes",
            new CreateCreditNoteCommand(
                null, null, null, null, null, "No-bill defective return",
                IsNoBillReturn: true, NoBillApprovalRequestId: Guid.NewGuid(), EvidenceNotes: "Warranty sticker photo",
                NoBillLines: new[] { new NoBillReturnLineInput(_taxableProductId, null, "Steel Cooker 5L", "Cookers", "7615", 18m, 1, 1180m, IsDamaged: false) }),
            isOwner: false));
        unapprovedResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        Guid approvalId;
        await using (var ownerDb = new MuhaasibDbContext(
            new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options,
            new NullAccessScope()))
        {
            var req = ApprovalRequest.Create(
                _tenantId, _branchKaId, ApprovalOperationTypes.NoBillReturn,
                "CreditNote", "pending", _workerId, DeviceId,
                DateTimeOffset.UtcNow, requestedValue: 1180m, requestReason: "Customer lost receipt");
            req.Approve(_ownerId, DeviceId, DateTimeOffset.UtcNow, "Verified serial sticker");
            ownerDb.ApprovalRequests.Add(req);
            await ownerDb.SaveChangesAsync();
            approvalId = req.Id;
        }

        var noBillResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/sales/credit-notes",
            new CreateCreditNoteCommand(
                null, null, null, null, null, "No-bill defective return",
                IsNoBillReturn: true, NoBillApprovalRequestId: approvalId, EvidenceNotes: "Serial #SC-1002 matched warranty card",
                NoBillLines: new[] { new NoBillReturnLineInput(_taxableProductId, null, "Steel Cooker 5L", "Cookers", "7615", 18m, 1, 1180m, IsDamaged: false) }),
            isOwner: false));
        noBillResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var noBillCn = (await noBillResp.Content.ReadFromJsonAsync<CreditNoteDetailDto>())!;
        noBillCn.IsNoBillReturn.Should().BeTrue();
        noBillCn.NoBillApprovalRequestId.Should().Be(approvalId);
        noBillCn.TotalCgst.Should().Be(90m);
        noBillCn.TotalSgst.Should().Be(90m);

        // Single-use approval cannot be reused
        var reuseApprovalResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/sales/credit-notes",
            new CreateCreditNoteCommand(
                null, null, null, null, null, "Duplicate attempt",
                IsNoBillReturn: true, NoBillApprovalRequestId: approvalId, EvidenceNotes: "Same sticker",
                NoBillLines: new[] { new NoBillReturnLineInput(_taxableProductId, null, "Steel Cooker 5L", "Cookers", "7615", 18m, 1, 1180m, IsDamaged: false) }),
            isOwner: false));
        reuseApprovalResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 9. Supplier Return auto-issues inter-state Debit Note (KA branch -> MH supplier = IGST)
        var today = TimeOnly.MinValue == default
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTimeOffset.UtcNow.UtcDateTime,
                TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata")))
            : default;
        var srResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/supplier-returns",
            new CreateSupplierReturnCommand(
                _supplierId, today,
                new[] { new ReturnLineInput(_taxableProductId, "Steel Cooker 5L", 2, 800m, 1180m, HsnCode: "7615", GstRate: 18m) },
                SettlementType.PayableDeduction, "Damaged batch")));
        srResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sr = (await srResp.Content.ReadFromJsonAsync<CreateSupplierReturnResult>())!;
        sr.DebitNoteId.Should().NotBeNull();
        sr.DebitNoteNumber.Should().StartWith("K01/DN");

        var dnDetail = (await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/supplier-returns/debit-notes/{sr.DebitNoteId}"))).Content.ReadFromJsonAsync<DebitNoteDetailDto>())!;
        dnDetail.IsInterState.Should().BeTrue();
        dnDetail.TotalIgst.Should().Be(360m);
        var dnPdf = await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/supplier-returns/debit-notes/{sr.DebitNoteId}/pdf"))).Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(dnPdf[..4]).Should().Be("%PDF");

        // Verify damaged stock (2 units from the qty=2 damaged refund line) and sellable stock (50 - 2 sold - 1 cash memo + 1 no-bill sellable - 2 supplier return = 46)
        await using (var verifyDb = new MuhaasibDbContext(
            new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options,
            new NullAccessScope()))
        {
            var inv = await verifyDb.BranchInventories.IgnoreQueryFilters()
                .SingleAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchKaId && bi.ProductId == _taxableProductId);
            inv.DamagedQty.Should().Be(2);
            inv.StockQty.Should().Be(46);

            var ledgerDebit = await verifyDb.SupplierLedgerEntries.IgnoreQueryFilters()
                .Where(e => e.TenantId == _tenantId && e.SupplierId == _supplierId && e.EntryType == SupplierLedgerEntryType.ReturnCredit)
                .SumAsync(e => e.Debit);
            ledgerDebit.Should().Be(2360m);
        }

        // 10. GST Summary report splits CGST / SGST / IGST, exempt BillOfSupply, CreditNotes, DebitNotes; excludes Quotation & DeliveryChallan
        var gstSummary = (await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/reports/gst-summary?from={today.AddDays(-1):yyyy-MM-dd}&to={today.AddDays(1):yyyy-MM-dd}"))).Content.ReadFromJsonAsync<GstSummaryReportDto>())!;
        gstSummary.IsDraftPendingCaReview.Should().BeTrue();
        // Outward taxable: IGST TaxInvoice (2000 + 360 IGST) + Intra-state CashMemo (1000 + 90 CGST + 90 SGST)
        gstSummary.OutwardTaxableSupplies.TaxableValue.Should().Be(3000m);
        gstSummary.OutwardTaxableSupplies.Cgst.Should().Be(90m);
        gstSummary.OutwardTaxableSupplies.Sgst.Should().Be(90m);
        gstSummary.OutwardTaxableSupplies.Igst.Should().Be(360m);
        // Exempt Bill of Supply = 500 (Quotation & DeliveryChallan excluded!)
        gstSummary.ExemptBillOfSupplyTotal.Should().Be(500m);
        // Credit Notes: linked IGST (1000 + 180 IGST) + no-bill intra-state (1000 + 90 CGST + 90 SGST)
        gstSummary.CreditNotes.TaxableValue.Should().Be(2000m);
        gstSummary.CreditNotes.Cgst.Should().Be(90m);
        gstSummary.CreditNotes.Sgst.Should().Be(90m);
        gstSummary.CreditNotes.Igst.Should().Be(180m);
        // Net outward: 1000 taxable, 0 CGST, 0 SGST, 180 IGST
        gstSummary.NetOutwardTax.TaxableValue.Should().Be(1000m);
        gstSummary.NetOutwardTax.Cgst.Should().Be(0m);
        gstSummary.NetOutwardTax.Sgst.Should().Be(0m);
        gstSummary.NetOutwardTax.Igst.Should().Be(180m);
        // Debit Notes: 2000 taxable, 360 IGST
        gstSummary.DebitNotes.Igst.Should().Be(360m);

        var gstPdf = await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/reports/gst-summary.pdf?from={today.AddDays(-1):yyyy-MM-dd}&to={today.AddDays(1):yyyy-MM-dd}"))).Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(gstPdf[..4]).Should().Be("%PDF");

        // Worker without purchases:manage cannot read debit notes (403)
        var workerDnResp = await _client.SendAsync(CreateReq(HttpMethod.Get, "/api/supplier-returns/debit-notes", isOwner: false));
        workerDnResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // No-bill return exceeding owner-approved RequestedValue is rejected (422)
        Guid cappedApprovalId;
        await using (var ownerDb = new MuhaasibDbContext(
            new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options,
            new NullAccessScope()))
        {
            var req = ApprovalRequest.Create(
                _tenantId, _branchKaId, ApprovalOperationTypes.NoBillReturn,
                "CreditNote", "pending", _workerId, DeviceId,
                DateTimeOffset.UtcNow, requestedValue: 500m, requestReason: "Small return");
            req.Approve(_ownerId, DeviceId, DateTimeOffset.UtcNow, "Approved up to 500");
            ownerDb.ApprovalRequests.Add(req);
            await ownerDb.SaveChangesAsync();
            cappedApprovalId = req.Id;
        }
        var overCapResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/sales/credit-notes",
            new CreateCreditNoteCommand(
                null, null, null, null, null, "Over approved cap",
                IsNoBillReturn: true, NoBillApprovalRequestId: cappedApprovalId, EvidenceNotes: "Sticker photo",
                NoBillLines: new[] { new NoBillReturnLineInput(_taxableProductId, null, "Steel Cooker 5L", "Cookers", "7615", 18m, 1, 1180m, IsDamaged: false) }),
            isOwner: false));
        overCapResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 11. Draft GSTR-1 export includes IGST & CreditNote negative rows and excludes Quotation/Challan
        var gstr1 = (await (await _client.SendAsync(CreateReq(HttpMethod.Get, $"/api/exports/gstr1?from={today.AddDays(-1):yyyy-MM-dd}&to={today.AddDays(1):yyyy-MM-dd}&format=json"))).Content.ReadFromJsonAsync<Gstr1ExportDto>())!;
        gstr1.IsDraftPendingCaReview.Should().BeTrue();
        var kaGroup = gstr1.ByGstin.Single(g => g.Gstin == BranchKaGstin);
        kaGroup.TotalIgst.Should().Be(180m);
        kaGroup.Rows.Should().NotContain(r => r.InvoiceNumber == qt.InvoiceNumber);
        kaGroup.Rows.Should().NotContain(r => r.InvoiceNumber == dc.ChallanNumber);
        kaGroup.Rows.Should().Contain(r => r.DocumentType == "CreditNote");
        kaGroup.Rows.Should().Contain(r => r.DocumentType == InvoiceType.BillOfSupply && r.SupplyType == "EXEMPT");

        // 12. Tenant backup export/import round-trip preserves credit_notes, debit_notes, delivery_challans, payment_receipts
        var exportResp = await _client.SendAsync(CreateReq(HttpMethod.Post, "/api/tenant/export"));
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var backupJson = await exportResp.Content.ReadAsStringAsync();

        var importReq = CreateReq(HttpMethod.Post, "/api/tenant/import");
        importReq.Content = new StringContent(backupJson, Encoding.UTF8, "application/json");
        importReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var importResp = await _client.SendAsync(importReq);
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, await importResp.Content.ReadAsStringAsync());

        await using (var postRestoreDb = new MuhaasibDbContext(
            new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options,
            new NullAccessScope()))
        {
            (await postRestoreDb.CreditNotes.IgnoreQueryFilters().CountAsync(x => x.TenantId == _tenantId)).Should().Be(2);
            (await postRestoreDb.DebitNotes.IgnoreQueryFilters().CountAsync(x => x.TenantId == _tenantId)).Should().Be(1);
            (await postRestoreDb.DeliveryChallans.IgnoreQueryFilters().CountAsync(x => x.TenantId == _tenantId)).Should().Be(1);
            (await postRestoreDb.PaymentReceipts.IgnoreQueryFilters().CountAsync(x => x.TenantId == _tenantId)).Should().Be(1);
        }
    }

    private sealed record PosController_CreateEstimateShape(
        IReadOnlyList<CheckoutCartLine> Lines,
        Guid? CustomerId,
        string? WalkInCustomerName,
        decimal InvoiceDiscount,
        IReadOnlyList<CheckoutPayment> Payments,
        string? Description);
}
