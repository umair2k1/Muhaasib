using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.ExchangeSale;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Sales.WhatsAppShare;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Customers;
using Muhaasib.Infrastructure.Inventory;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Sales;
using Muhaasib.Infrastructure.Security;
using Muhaasib.Infrastructure.Time;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class SalesIssue38IntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();

    private Guid _product1000Id;
    private Guid _product1500Id;

    public SalesIssue38IntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Sales 38 Tenant", subdomain: "s38-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "S38", "Main Kitchen Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var customer = Customer.Create(_tenantId, "Priya Sharma", "9876543210", "Old Market");
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, _customerId);
        db.Customers.Add(customer);

        var staffRole = Muhaasib.Domain.Identity.Role.Create(_tenantId, "ExchangeMgr", isOwner: false);
        db.Roles.Add(staffRole);
        db.RolePermissions.Add(Muhaasib.Domain.Identity.RolePermission.Create(staffRole.Id, "sales:refund"));
        db.RolePermissions.Add(Muhaasib.Domain.Identity.RolePermission.Create(staffRole.Id, "pos:checkout"));
        db.RolePermissions.Add(Muhaasib.Domain.Identity.RolePermission.Create(staffRole.Id, "sales:discount:apply"));
        var ownerUser = Muhaasib.Domain.Identity.User.Create(_tenantId, $"owner-38-{_tenantId:N}@test.local", "hash", "Owner 38");
        typeof(Muhaasib.Domain.Identity.User).GetProperty(nameof(Muhaasib.Domain.Identity.User.Id))!.SetValue(ownerUser, _userId);
        db.Users.Add(ownerUser);
        db.UserRoleAssignments.Add(Muhaasib.Domain.Identity.UserRoleAssignment.Create(_userId, staffRole.Id, _branchId));

        var p1 = Product.Create(_tenantId, "Prestige Cooker 3L", "Cookware", 1000m, 600m, 18m, "73239390");
        db.Products.Add(p1);
        _product1000Id = p1.Id;
        var inv1 = BranchInventory.Create(_tenantId, _branchId, _product1000Id);
        inv1.IncreaseStock(20, 600m);
        db.BranchInventories.Add(inv1);

        var p2 = Product.Create(_tenantId, "Hawkins Cooker 5L", "Cookware", 1500m, 900m, 18m, "73239390");
        db.Products.Add(p2);
        _product1500Id = p2.Id;
        var inv2 = BranchInventory.Create(_tenantId, _branchId, _product1500Id);
        inv2.IncreaseStock(20, 900m);
        db.BranchInventories.Add(inv2);

        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            DELETE FROM credit_note_items WHERE tenant_id = @t;
            DELETE FROM credit_notes WHERE tenant_id = @t;
            DELETE FROM sale_exchange_items WHERE tenant_id = @t;
            DELETE FROM sale_exchanges WHERE tenant_id = @t;
            DELETE FROM pending_stock_discrepancies WHERE tenant_id = @t;
            DELETE FROM warranty_registrations WHERE tenant_id = @t;
            DELETE FROM customer_payments WHERE tenant_id = @t;
            DELETE FROM customer_ledger_entries WHERE tenant_id = @t;
            DELETE FROM sale_items WHERE tenant_id = @t;
            DELETE FROM sales WHERE tenant_id = @t;
            DELETE FROM inventory_cost_history WHERE tenant_id = @t;
            DELETE FROM inventory_movements WHERE tenant_id = @t;
            DELETE FROM branch_inventory WHERE tenant_id = @t;
            DELETE FROM products WHERE tenant_id = @t;
            DELETE FROM customers WHERE tenant_id = @t;
            DELETE FROM invoice_sequences WHERE tenant_id = @t;
            DELETE FROM user_role_assignments WHERE user_id IN (SELECT id FROM users WHERE tenant_id = @t);
            DELETE FROM role_permissions WHERE role_id IN (SELECT id FROM roles WHERE tenant_id = @t);
            DELETE FROM users WHERE tenant_id = @t;
            DELETE FROM roles WHERE tenant_id = @t;
            DELETE FROM branches WHERE tenant_id = @t;
            DELETE FROM tenants WHERE id = @t;";
        cmd.Parameters.AddWithValue("t", _tenantId);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class TestScope : IAccessScope
    {
        public Guid TenantId { get; init; }
        public bool HasTenantContext => TenantId != Guid.Empty;
        public Guid UserId { get; init; }
        public IReadOnlySet<Guid> BranchIds { get; init; } = new HashSet<Guid>();
        public bool AllBranches => true;
        public IReadOnlySet<string> Permissions { get; init; } = new HashSet<string> { "pos:checkout", "inventory:manage", "sales:discount:apply" };
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;
        public bool IsOwner => true;
        public string? DeviceId => "dev-38";

        public bool HasBranchAccess(Guid branchId) => true;
        public bool HasPermission(string code) => true;
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId, object? changes, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class TestReportingDbContext(MuhaasibDbContext inner) : IReportingDbContext
    {
        public DbSet<T> Set<T>() where T : class => inner.Set<T>();
    }

    private async Task<MuhaasibDbContext> OpenScopedDbAsync()
    {
        var scope = new TestScope { TenantId = _tenantId, UserId = _userId, BranchIds = new HashSet<Guid> { _branchId } };
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .AddInterceptors(new RlsSessionInterceptor(scope))
            .Options;
        var db = new MuhaasibDbContext(options, scope);
        await db.Database.BeginTransactionAsync();
        return db;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private readonly IBusinessClock _testClock = new BusinessClock(new FixedTimeProvider(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero)));

    private (CheckoutHandler Checkout, ExchangeSaleHandler Exchange) BuildHandlers(MuhaasibDbContext db)
    {
        var scope = new TestScope { TenantId = _tenantId, UserId = _userId, BranchIds = new HashSet<Guid> { _branchId } };
        var branchCtx = new MutableBranchContext { CurrentBranchId = _branchId };
        var stock = new InventoryStockService(db, scope);
        var pricing = new PricingResolver(db, scope, stock);
        var ledger = new CustomerLedgerService(db, scope);
        var audit = new NoOpAuditWriter();
        var credit = new CreditLimitChecker(db, ledger, scope, audit);
        var seq = new InvoiceSequenceAllocator(db);

        return (
            new CheckoutHandler(db, scope, branchCtx, pricing, stock, ledger, credit, seq, audit, _testClock),
            new ExchangeSaleHandler(db, scope, branchCtx, pricing, stock, ledger, credit, seq, audit, _testClock)
        );
    }

    [Fact]
    public async Task MixedPayments_WithDebitAndCreditCard_AreDistinguishedInDailyReport()
    {
        await using var db = await OpenScopedDbAsync();
        var (checkout, _) = BuildHandlers(db);

        var result = await checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 2, null, false, null)],
            CustomerId: _customerId,
            WalkInCustomerName: null,
            InvoiceDiscount: 0m,
            InvoiceType: InvoiceType.TaxInvoice,
            Payments:
            [
                new CheckoutPayment(PaymentMode.Cash, 400m),
                new CheckoutPayment(PaymentMode.UPI, 300m),
                new CheckoutPayment(PaymentMode.DebitCard, 600m),
                new CheckoutPayment(PaymentMode.CreditCard, 500m)
            ],
            Description: "Mixed tender"), CancellationToken.None);

        result.GrandTotal.Should().Be(2000m);
        result.AmountPaid.Should().Be(1800m);
        result.Balance.Should().Be(200m);

        var reportDate = _testClock.BusinessDate;
        var scope = new TestScope { TenantId = _tenantId, UserId = _userId, BranchIds = new HashSet<Guid> { _branchId } };
        var reportHandler = new GetDailySalesReportHandler(new TestReportingDbContext(db), scope);
        var report = await reportHandler.Handle(new GetDailySalesReportQuery(reportDate, [_branchId]), CancellationToken.None);

        report.Payments.Cash.Should().Be(400m);
        report.Payments.Upi.Should().Be(300m);
        report.Payments.DebitCard.Should().Be(600m);
        report.Payments.CreditCard.Should().Be(500m);
        report.Payments.Other.Should().Be(0m);
        report.Payments.Total.Should().Be(1800m);
    }

    [Fact]
    public async Task LineDiscounts_AndBillDiscount_RecalculateGstAndPreserveListPriceSnapshot()
    {
        await using var db = await OpenScopedDbAsync();
        var (checkout, _) = BuildHandlers(db);

        // Line 1: 2 x 1000 = 2000, 10% line discount => 200 off => net 1800 (unit 900)
        // Line 2: 1 x 1500 = 1500, ₹150 line discount => net 1350
        // Subtotal = 3150; bill-level InvoiceDiscount = 150 => GrandTotal = 3000
        var result = await checkout.Handle(new CheckoutCommand(
            Lines:
            [
                new CheckoutCartLine(_product1000Id, 2, null, false, null, DiscountPercent: 10m),
                new CheckoutCartLine(_product1500Id, 1, null, false, null, DiscountAmount: 150m)
            ],
            CustomerId: _customerId,
            WalkInCustomerName: null,
            InvoiceDiscount: 150m,
            InvoiceType: InvoiceType.TaxInvoice,
            Payments: [new CheckoutPayment(PaymentMode.DebitCard, 3000m)],
            Description: "Discounts test"), CancellationToken.None);

        result.GrandTotal.Should().Be(3000m);
        result.AmountPaid.Should().Be(3000m);

        var detail = await new GetSaleByIdHandler(db).Handle(new GetSaleByIdQuery(result.SaleId), CancellationToken.None);
        detail.Discount.Should().Be(150m);
        Math.Round(detail.TotalTaxable + detail.TotalCgst + detail.TotalSgst, 2).Should().Be(3000m);

        var line1 = detail.Items.Single(i => i.ItemName == "Prestige Cooker 3L");
        line1.ListPricePerUnit.Should().Be(1000m);
        line1.PricePerUnit.Should().Be(900m);
        line1.DiscountAmount.Should().Be(200m);
        line1.DiscountPercent.Should().Be(10m);
        Math.Round(line1.Taxable + line1.Cgst + line1.Sgst, 2).Should().Be(1800m);

        var line2 = detail.Items.Single(i => i.ItemName == "Hawkins Cooker 5L");
        line2.ListPricePerUnit.Should().Be(1500m);
        line2.PricePerUnit.Should().Be(1350m);
        line2.DiscountAmount.Should().Be(150m);
        line2.DiscountPercent.Should().Be(10m);
        Math.Round(line2.Taxable + line2.Cgst + line2.Sgst, 2).Should().Be(1350m);

        // Both DiscountAmount and DiscountPercent on the same line should be rejected
        Func<Task> invalid = () => checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 1, null, false, null, DiscountAmount: 50m, DiscountPercent: 5m)],
            CustomerId: null, WalkInCustomerName: "Walk-in",
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [], Description: null), CancellationToken.None);
        (await invalid.Should().ThrowAsync<DomainValidationException>())
            .Which.Code.Should().Be("invalid_line_discount");

        // DiscountPercent with > 2 decimal places should be rejected
        Func<Task> excessPrecision = () => checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 1, null, false, null, DiscountPercent: 10.125m)],
            CustomerId: null, WalkInCustomerName: "Walk-in",
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [], Description: null), CancellationToken.None);
        (await excessPrecision.Should().ThrowAsync<DomainValidationException>())
            .Which.Code.Should().Be("invalid_line_discount");
    }

    [Fact]
    public async Task Exchange_CustomerPayable_DamagedReturn_UpdatesStockLedgerAndLinksSales()
    {
        await using var db = await OpenScopedDbAsync();
        var (checkout, exchange) = BuildHandlers(db);

        var orig = await checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 1, null, false, null)],
            CustomerId: _customerId, WalkInCustomerName: null,
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [new CheckoutPayment(PaymentMode.Cash, 1000m)],
            Description: "Original"), CancellationToken.None);

        var origDetail = await new GetSaleByIdHandler(db).Handle(new GetSaleByIdQuery(orig.SaleId), CancellationToken.None);
        var origItemId = origDetail.Items[0].Id;

        var exResult = await exchange.Handle(new ExchangeSaleCommand(
            OriginalSaleId: orig.SaleId,
            ReturnSaleItemIds: [origItemId],
            ReplacementLines: [new CheckoutCartLine(_product1500Id, 1, null, false, null)],
            Reason: "Defective lid, upgrading to 5L",
            DamagedSaleItemIds: [origItemId],
            SettlementPayments: [new CheckoutPayment(PaymentMode.CreditCard, 500m)]), CancellationToken.None);

        exResult.ReturnAmount.Should().Be(1000m);
        exResult.ReplacementAmount.Should().Be(1500m);
        exResult.NetDifference.Should().Be(500m);
        exResult.Direction.Should().Be(ExchangeDirection.CustomerPayable);
        exResult.SettlementAmount.Should().Be(500m);
        exResult.SettlementPaymentMode.Should().Be(PaymentMode.CreditCard);
        exResult.IsWholeOriginalSaleReturned.Should().BeTrue();
        exResult.ReplacementInvoiceNumber.Should().NotBe(orig.InvoiceNumber);

        // Original sale marked Refunded; replacement sale Active with only the 500 actual payment recorded
        var refreshedOrig = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == orig.SaleId);
        refreshedOrig.Status.Should().Be(SaleStatus.Refunded);

        var replacement = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == exResult.ReplacementSaleId);
        replacement.Status.Should().Be(SaleStatus.Active);
        replacement.GrandTotal.Should().Be(1500m);
        replacement.AmountPaid.Should().Be(500m);
        replacement.ExchangeCreditApplied.Should().Be(1000m);
        replacement.OriginalInvoiceNumber.Should().Be(orig.InvoiceNumber);

        var replacementDetail = await new GetSaleByIdHandler(db).Handle(new GetSaleByIdQuery(exResult.ReplacementSaleId), CancellationToken.None);
        replacementDetail.ExchangeCreditApplied.Should().Be(1000m);
        replacementDetail.Balance.Should().Be(0m);

        // Stock: product1000 sold 1 (20->19), returned to damaged (damaged=1, sellable=19); product1500 sold 1 (20->19)
        var inv1 = await db.BranchInventories.AsNoTracking().FirstAsync(bi => bi.ProductId == _product1000Id);
        inv1.StockQty.Should().Be(19);
        inv1.DamagedQty.Should().Be(1);

        var inv2 = await db.BranchInventories.AsNoTracking().FirstAsync(bi => bi.ProductId == _product1500Id);
        inv2.StockQty.Should().Be(19);

        // Exchange query returns linked record
        var exchanges = await new GetSaleExchangesHandler(db).Handle(new GetSaleExchangesQuery(orig.SaleId), CancellationToken.None);
        exchanges.Should().HaveCount(1);
        exchanges[0].Items.Single().IsDamaged.Should().BeTrue();
    }

    [Fact]
    public async Task Exchange_CustomerRefundable_PostsPayoutDebitAndPreservesUnrelatedDebt()
    {
        await using var db = await OpenScopedDbAsync();
        var (checkout, exchange) = BuildHandlers(db);
        var scope = new TestScope { TenantId = _tenantId, UserId = _userId, BranchIds = new HashSet<Guid> { _branchId } };
        var ledger = new CustomerLedgerService(db, scope);

        // Unrelated credit sale of ₹1,000
        await checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 1, null, false, null)],
            CustomerId: _customerId, WalkInCustomerName: null,
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [], Description: "Unrelated udhaar"), CancellationToken.None);

        // Fully paid sale of ₹1,500
        var paidSale = await checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1500Id, 1, null, false, null)],
            CustomerId: _customerId, WalkInCustomerName: null,
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [new CheckoutPayment(PaymentMode.Cash, 1500m)],
            Description: "Paid 1500"), CancellationToken.None);
        var paidDetail = await new GetSaleByIdHandler(db).Handle(new GetSaleByIdQuery(paidSale.SaleId), CancellationToken.None);

        // Return ₹1,500, replace with ₹1,000, refund ₹500 cash
        var ex = await exchange.Handle(new ExchangeSaleCommand(
            OriginalSaleId: paidSale.SaleId,
            ReturnSaleItemIds: [paidDetail.Items[0].Id],
            ReplacementLines: [new CheckoutCartLine(_product1000Id, 1, null, false, null)],
            Reason: "Downgrade to 3L",
            RefundSettlementAmount: 500m,
            RefundSettlementPaymentMode: PaymentMode.Cash), CancellationToken.None);

        ex.Direction.Should().Be(ExchangeDirection.CustomerRefundable);
        ex.SettlementAmount.Should().Be(500m);

        var balance = await ledger.GetConsolidatedBalanceAsync(_customerId, CancellationToken.None);
        balance.Should().Be(1000m);
    }

    [Fact]
    public async Task Exchange_UnpaidOriginal_IsRejected()
    {
        await using var db = await OpenScopedDbAsync();
        var (checkout, exchange) = BuildHandlers(db);

        var unpaid = await checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 1, null, false, null)],
            CustomerId: _customerId, WalkInCustomerName: null,
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [], Description: "Unpaid sale"), CancellationToken.None);
        var detail = await new GetSaleByIdHandler(db).Handle(new GetSaleByIdQuery(unpaid.SaleId), CancellationToken.None);

        Func<Task> act = () => exchange.Handle(new ExchangeSaleCommand(
            OriginalSaleId: unpaid.SaleId,
            ReturnSaleItemIds: [detail.Items[0].Id],
            ReplacementLines: [new CheckoutCartLine(_product1500Id, 1, null, false, null)],
            Reason: "Try exchange unpaid"), CancellationToken.None);

        (await act.Should().ThrowAsync<DomainValidationException>())
            .Which.Code.Should().Be("exchange_original_has_unpaid_balance");
    }

    [Fact]
    public async Task FullLineDiscount_ZeroTotalInvoice_ForNamedCustomer_SucceedsWithoutZeroLedgerDebit()
    {
        await using var db = await OpenScopedDbAsync();
        var (checkout, _) = BuildHandlers(db);

        var result = await checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 1, null, false, null, DiscountPercent: 100m)],
            CustomerId: _customerId, WalkInCustomerName: null,
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [], Description: "100% promo"), CancellationToken.None);

        result.GrandTotal.Should().Be(0m);
        result.Balance.Should().Be(0m);

        var detail = await new GetSaleByIdHandler(db).Handle(new GetSaleByIdQuery(result.SaleId), CancellationToken.None);
        detail.Items[0].LineTotal.Should().Be(0m);
    }

    [Fact]
    public async Task WhatsAppBillShare_ReturnsNormalizedPhoneAndPrefilledWaMeUrl()
    {
        await using var db = await OpenScopedDbAsync();
        var (checkout, _) = BuildHandlers(db);

        var sale = await checkout.Handle(new CheckoutCommand(
            Lines: [new CheckoutCartLine(_product1000Id, 1, null, false, null)],
            CustomerId: _customerId, WalkInCustomerName: null,
            InvoiceDiscount: 0m, InvoiceType: InvoiceType.TaxInvoice,
            Payments: [new CheckoutPayment(PaymentMode.UPI, 600m)],
            Description: null), CancellationToken.None);

        var share = await new GetWhatsAppBillShareHandler(db, new BusinessClock(TimeProvider.System))
            .Handle(new GetWhatsAppBillShareQuery(sale.SaleId), CancellationToken.None);

        share.InvoiceNumber.Should().Be(sale.InvoiceNumber);
        share.CustomerName.Should().Be("Priya Sharma");
        share.CustomerPhone.Should().Be("9876543210");
        share.GrandTotal.Should().Be(1000m);
        share.AmountPaid.Should().Be(600m);
        share.Balance.Should().Be(400m);
        share.WhatsAppUrl.Should().StartWith("https://wa.me/919876543210?text=");
        share.Message.Should().Contain(sale.InvoiceNumber);
        share.Message.Should().Contain("Balance Due: Rs. 400.00");
        share.InvoicePdfPath.Should().Be($"/api/sales/{sale.SaleId}/invoice.pdf");

        GetWhatsAppBillShareHandler.NormalizeWhatsAppPhone("09876543210").Should().Be("919876543210");
        GetWhatsAppBillShareHandler.NormalizeWhatsAppPhone("+65 81234567").Should().Be("6581234567");
        GetWhatsAppBillShareHandler.NormalizeWhatsAppPhone("00000").Should().BeNull();
    }
}
