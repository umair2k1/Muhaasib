using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Domain.Tests.Purchasing;

public class PurchaseTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();
    private static readonly Guid CreatedBy = Guid.NewGuid();
    private static readonly DateOnly PurchaseDate = new(2026, 10, 5);

    [Fact]
    public void Create_ValidWithOptionalFieldsNull_Succeeds()
    {
        var purchase = Purchase.Create(
            tenantId: TenantId,
            branchId: BranchId,
            productId: ProductId,
            qty: 10,
            purchaseRate: 1500m,
            supplierId: null,
            supplierName: null,
            supplierPhone: null,
            supplierAddress: null,
            purchaseDate: PurchaseDate,
            createdBy: CreatedBy);

        Assert.Equal(TenantId, purchase.TenantId);
        Assert.Equal(BranchId, purchase.BranchId);
        Assert.Equal(ProductId, purchase.ProductId);
        Assert.Equal(10, purchase.Qty);
        Assert.Equal(1500m, purchase.PurchaseRate);
        Assert.Equal(15000m, purchase.TotalAmount);
        Assert.Equal(0m, purchase.AmountPaid);
        Assert.Equal(15000m, purchase.OutstandingAmount);
        Assert.Equal(SupplierPaymentMode.Credit, purchase.PaymentMode);
        Assert.Null(purchase.PaymentAccountId);
        Assert.Equal(PurchaseDate, purchase.PurchaseDate);
        Assert.Equal(CreatedBy, purchase.CreatedBy);
        Assert.Null(purchase.SupplierId);
        Assert.Null(purchase.SupplierName);
        Assert.Null(purchase.SupplierInvoiceNo);
        Assert.Null(purchase.SellerName);
    }

    [Fact]
    public void Create_PartiallyPaidWithLandedCosts_ComputesTotalsAndNormalizesMode()
    {
        var accountId = Guid.NewGuid();
        var purchase = Purchase.Create(
            TenantId, BranchId, ProductId, qty: 4, purchaseRate: 1000m,
            supplierId: Guid.NewGuid(), supplierName: "Apex", supplierPhone: null, supplierAddress: null,
            purchaseDate: PurchaseDate, createdBy: CreatedBy,
            freight: 500m, purchaseDiscount: 200m, nonCreditableTax: 100m, otherAdjustments: 0m,
            amountPaid: 1500m, paymentMode: "banktransfer", paymentAccountId: accountId);

        Assert.Equal(4400m, purchase.TotalLandedCost);
        Assert.Equal(4400m, purchase.TotalAmount);
        Assert.Equal(1500m, purchase.AmountPaid);
        Assert.Equal(2900m, purchase.OutstandingAmount);
        Assert.Equal(SupplierPaymentMode.BankTransfer, purchase.PaymentMode);
        Assert.Equal(accountId, purchase.PaymentAccountId);
    }

    [Fact]
    public void Create_AmountPaidExceedsTotal_ThrowsPaymentExceedsTotal()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, 2, 1000m, null, null, null, null, PurchaseDate, CreatedBy,
                amountPaid: 2000.01m, paymentMode: SupplierPaymentMode.Cash));

        Assert.Equal("payment_exceeds_total", ex.Code);
    }

    [Fact]
    public void Create_NegativeAmountPaid_ThrowsInvalidPaymentAmount()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, 2, 1000m, null, null, null, null, PurchaseDate, CreatedBy,
                amountPaid: -10m, paymentMode: SupplierPaymentMode.Cash));

        Assert.Equal("invalid_payment_amount", ex.Code);
    }

    [Theory]
    [InlineData(500, null)]
    [InlineData(500, "Credit")]
    [InlineData(0, "Cash")]
    [InlineData(500, "Crypto")]
    public void Create_InconsistentPaymentMode_ThrowsInvalidPaymentMode(decimal amountPaid, string? mode)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, 2, 1000m, null, null, null, null, PurchaseDate, CreatedBy,
                amountPaid: amountPaid, paymentMode: mode));

        Assert.Equal("invalid_payment_mode", ex.Code);
    }

    [Fact]
    public void Create_EmptyPaymentAccountId_ThrowsInvalidPaymentAccountId()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, 2, 1000m, null, null, null, null, PurchaseDate, CreatedBy,
                amountPaid: 500m, paymentMode: SupplierPaymentMode.UPI, paymentAccountId: Guid.Empty));

        Assert.Equal("invalid_payment_account_id", ex.Code);
    }

    [Fact]
    public void Rehydrate_MismatchedOutstandingAmount_ThrowsInvalidOutstandingAmount()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Rehydrate(
                Guid.NewGuid(), TenantId, BranchId, ProductId, 2, 1000m,
                null, null, null, null, null, null, null, null, null, PurchaseDate, CreatedBy, DateTimeOffset.UtcNow,
                totalAmount: 2000m, amountPaid: 500m, outstandingAmount: 1000m, paymentMode: SupplierPaymentMode.Cash));

        Assert.Equal("invalid_outstanding_amount", ex.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Create_ZeroOrNegativeQty_ThrowsInvalidQuantity(int qty)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, qty, 1000m, null, null, null, null, PurchaseDate, CreatedBy));

        Assert.Equal("invalid_quantity", ex.Code);
    }

    [Fact]
    public void Create_NegativePurchaseRate_ThrowsInvalidPurchaseRate()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, 5, -10m, null, null, null, null, PurchaseDate, CreatedBy));

        Assert.Equal("invalid_purchase_rate", ex.Code);
    }

    [Fact]
    public void Create_WithoutInvoiceNo_DefaultsToUnbilled_AndWithInvoiceNoDefaultsToInvoiced()
    {
        var unbilled = Purchase.Create(
            TenantId, BranchId, ProductId, 2, 100m, null, null, null, null, PurchaseDate, CreatedBy);
        Assert.Equal(PurchaseDocumentClassification.Unbilled, unbilled.DocumentClassification);

        var invoiced = Purchase.Create(
            TenantId, BranchId, ProductId, 2, 100m, null, null, null, null, PurchaseDate, CreatedBy,
            supplierInvoiceNo: "INV-001");
        Assert.Equal(PurchaseDocumentClassification.Invoiced, invoiced.DocumentClassification);
        Assert.Equal("INV-001", invoiced.SupplierInvoiceNo);
    }

    [Fact]
    public void Create_NoFormalInvoiceAlias_NormalizesToUnbilled()
    {
        var purchase = Purchase.Create(
            TenantId, BranchId, ProductId, 2, 100m, null, null, null, null, PurchaseDate, CreatedBy,
            documentClassification: "NO_FORMAL_INVOICE");

        Assert.Equal(PurchaseDocumentClassification.Unbilled, purchase.DocumentClassification);
    }

    [Fact]
    public void Create_ExplicitInvoicedWithoutInvoiceNo_Throws()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, 2, 100m, null, null, null, null, PurchaseDate, CreatedBy,
                supplierInvoiceNo: null, documentClassification: PurchaseDocumentClassification.Invoiced));

        Assert.Equal("supplier_invoice_no_required", ex.Code);
    }

    [Fact]
    public void ReclassifyToInvoiced_UpdatesAuditWithoutChangingFinancials()
    {
        var purchase = Purchase.Create(
            TenantId, BranchId, ProductId, 3, 250m, null, null, null, null, PurchaseDate, CreatedBy,
            freight: 50m, amountPaid: 200m, paymentMode: SupplierPaymentMode.Cash);
        var now = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        var actorId = Guid.NewGuid();

        purchase.ReclassifyToInvoiced("  GST-2026-42  ", actorId, now, "Supplier sent tax invoice later");

        Assert.Equal(PurchaseDocumentClassification.Invoiced, purchase.DocumentClassification);
        Assert.Equal("GST-2026-42", purchase.SupplierInvoiceNo);
        Assert.Equal(actorId, purchase.ReclassifiedByUserId);
        Assert.Equal(now, purchase.ReclassifiedAt);
        Assert.Equal("Supplier sent tax invoice later", purchase.ReclassificationReason);
        Assert.Equal(3, purchase.Qty);
        Assert.Equal(800m, purchase.TotalAmount);
        Assert.Equal(200m, purchase.AmountPaid);
        Assert.Equal(600m, purchase.OutstandingAmount);

        var again = Assert.Throws<DomainValidationException>(() =>
            purchase.ReclassifyToInvoiced("GST-2026-43", actorId, now, "Retry"));
        Assert.Equal("purchase_already_invoiced", again.Code);
    }

    [Fact]
    public void Rehydrate_ExplicitInvoicedWithoutInvoiceNo_Throws()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Purchase.Rehydrate(
                Guid.NewGuid(), TenantId, BranchId, ProductId, 2, 100m,
                null, null, null, null, null, null, null, null, null, PurchaseDate, CreatedBy, DateTimeOffset.UtcNow,
                documentClassification: PurchaseDocumentClassification.Invoiced));

        Assert.Equal("supplier_invoice_no_required", ex.Code);
    }

    [Fact]
    public void Create_AndReclassify_WithNulCharacters_Throw()
    {
        var createEx = Assert.Throws<DomainValidationException>(() =>
            Purchase.Create(
                TenantId, BranchId, ProductId, 1, 100m, null, null, null, null, PurchaseDate, CreatedBy,
                supplierInvoiceNo: "INV\0X"));
        Assert.Equal("invalid_supplier_invoice_no", createEx.Code);

        var purchase = Purchase.Create(
            TenantId, BranchId, ProductId, 1, 100m, null, null, null, null, PurchaseDate, CreatedBy);
        var invEx = Assert.Throws<DomainValidationException>(() =>
            purchase.ReclassifyToInvoiced("INV\0X", Guid.NewGuid(), DateTimeOffset.UtcNow, "Valid reason"));
        Assert.Equal("invalid_supplier_invoice_no", invEx.Code);

        var reasonEx = Assert.Throws<DomainValidationException>(() =>
            purchase.ReclassifyToInvoiced("INV-1", Guid.NewGuid(), DateTimeOffset.UtcNow, "Bad\0reason"));
        Assert.Equal("invalid_reclassification_reason", reasonEx.Code);
    }
}
