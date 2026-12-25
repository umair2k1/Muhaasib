using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Domain.Tests.Purchasing;

public class PurchaseInvoiceTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid SupplierId = Guid.NewGuid();
    private static readonly Guid CreatedBy = Guid.NewGuid();
    private static readonly DateOnly PurchaseDate = new(2026, 10, 5);

    [Fact]
    public void Allocate_ProportionalLandedCosts_ConservesPenniesAndPlacesRemainderOnLargestLine()
    {
        var lines = new[]
        {
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, Qty: 1, PurchaseRate: 100m),
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, Qty: 1, PurchaseRate: 500m),
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, Qty: 1, PurchaseRate: 200m),
        };

        // Total subtotal = 800. Freight = 1.00 (100 paise):
        // shares = [12.5 -> 12, 62.5 -> 62, 25 -> 25] sum=99, remainder=+1 goes to largest line (#2, 500m) -> [12, 63, 25].
        var result = PurchaseInvoiceAllocator.Allocate(
            lines,
            freight: 1.00m,
            purchaseDiscount: 1.00m,
            headerNonCreditableTax: 0.50m,
            otherAdjustments: -1.00m);

        Assert.Equal(0.12m, result.Lines[0].AllocatedFreight);
        Assert.Equal(0.63m, result.Lines[1].AllocatedFreight);
        Assert.Equal(0.25m, result.Lines[2].AllocatedFreight);
        Assert.Equal(1.00m, result.Lines.Sum(l => l.AllocatedFreight));
        Assert.Equal(1.00m, result.Lines.Sum(l => l.AllocatedPurchaseDiscount));
        Assert.Equal(0.50m, result.Lines.Sum(l => l.AllocatedNonCreditableTax));
        Assert.Equal(-1.00m, result.Lines.Sum(l => l.AllocatedOtherAdjustments));
        Assert.Equal(result.TotalLandedCost, result.Lines.Sum(l => l.TotalLandedCost));
        Assert.Equal(result.TotalAmount, result.Lines.Sum(l => l.LineTotalAmount));
    }

    [Fact]
    public void Allocate_EqualLines_TieBreakRemainderToLowestLineIndex()
    {
        var lines = new[]
        {
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1, 100m),
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1, 100m),
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1, 100m),
        };

        var result = PurchaseInvoiceAllocator.Allocate(lines, freight: 1.00m, otherAdjustments: -1.00m);

        Assert.Equal(0.34m, result.Lines[0].AllocatedFreight);
        Assert.Equal(0.33m, result.Lines[1].AllocatedFreight);
        Assert.Equal(0.33m, result.Lines[2].AllocatedFreight);

        Assert.Equal(-0.34m, result.Lines[0].AllocatedOtherAdjustments);
        Assert.Equal(-0.33m, result.Lines[1].AllocatedOtherAdjustments);
        Assert.Equal(-0.33m, result.Lines[2].AllocatedOtherAdjustments);
    }

    [Fact]
    public void Allocate_ZeroSubtotal_FallsBackDeterministicallyToQuantityWeights()
    {
        var lines = new[]
        {
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, Qty: 1m, PurchaseRate: 0m),
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, Qty: 3m, PurchaseRate: 100m, LineDiscount: 300m),
        };

        var result = PurchaseInvoiceAllocator.Allocate(lines, freight: 100m);

        Assert.Equal(0m, result.Subtotal);
        Assert.Equal(25m, result.Lines[0].AllocatedFreight);
        Assert.Equal(75m, result.Lines[1].AllocatedFreight);
        Assert.Equal(25m, result.Lines[0].RecognizedUnitCost);
        Assert.Equal(25m, result.Lines[1].RecognizedUnitCost);
        Assert.Equal(100m, result.TotalLandedCost);
        Assert.Equal(100m, result.TotalAmount);
    }

    [Fact]
    public void Allocate_MixedGstCreditableVsNonCreditable_SeparatesItcFromWac()
    {
        var lines = new[]
        {
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, Qty: 2, PurchaseRate: 500m, LineDiscount: 100m, HsnCode: "8517", GstRate: 18m, IsTaxCreditable: true),
            new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, Qty: 1, PurchaseRate: 1000m, LineDiscount: 0m, HsnCode: "8504", GstRate: 12m, IsTaxCreditable: false),
        };

        // Line 1: gross=1000, disc=100, sub=900, tax=162 (ITC -> excluded from landed cost & WAC)
        // Line 2: gross=1000, disc=0, sub=1000, tax=120 (Non-creditable -> included in landed cost & WAC)
        var intra = PurchaseInvoiceAllocator.Allocate(lines, isInterState: false);
        Assert.Equal(1900m, intra.Subtotal);
        Assert.Equal(100m, intra.LineDiscountTotal);
        Assert.Equal(162m, intra.CreditableTaxTotal);
        Assert.Equal(120m, intra.NonCreditableTaxTotal);
        Assert.Equal(282m, intra.TotalTax);
        Assert.Equal(141m, intra.TotalCgst);
        Assert.Equal(141m, intra.TotalSgst);
        Assert.Equal(0m, intra.TotalIgst);
        Assert.Equal(900m, intra.Lines[0].TotalLandedCost);
        Assert.Equal(450m, intra.Lines[0].RecognizedUnitCost);
        Assert.Equal(1120m, intra.Lines[1].TotalLandedCost);
        Assert.Equal(1120m, intra.Lines[1].RecognizedUnitCost);
        Assert.Equal(2020m, intra.TotalLandedCost);
        Assert.Equal(2182m, intra.TotalAmount);

        var inter = PurchaseInvoiceAllocator.Allocate(lines, isInterState: true);
        Assert.Equal(0m, inter.TotalCgst);
        Assert.Equal(0m, inter.TotalSgst);
        Assert.Equal(282m, inter.TotalIgst);
        Assert.Equal(2182m, inter.TotalAmount);
    }

    [Fact]
    public void Create_PrintedBillTotal_SurfacesRoundOffVarianceWithoutMutatingTotals()
    {
        var invoice = PurchaseInvoice.Create(
            TenantId, BranchId, PurchaseDate, CreatedBy,
            lineSpecs: new[]
            {
                new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 3, 333.33m, GstRate: 0m)
            },
            supplierId: SupplierId,
            supplierInvoiceNo: "  inv   001 ",
            printedBillTotal: 1000.00m,
            amountPaid: 500m,
            paymentMode: SupplierPaymentMode.UPI);

        Assert.Equal(999.99m, invoice.TotalAmount);
        Assert.Equal(1000.00m, invoice.PrintedBillTotal);
        Assert.Equal(0.01m, invoice.RoundOffVariance);
        Assert.Equal(499.99m, invoice.OutstandingAmount);
        Assert.Equal("inv   001", invoice.SupplierInvoiceNo);
        Assert.Equal("INV 001", invoice.NormalizedSupplierInvoiceNo);
        Assert.Equal("26-27", invoice.FinancialYear);
    }

    [Fact]
    public void Create_InvalidLineDiscountOrPrintedTotal_Throws()
    {
        var discEx = Assert.Throws<DomainValidationException>(() =>
            PurchaseInvoiceAllocator.Allocate(new[]
            {
                new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1, 100m, LineDiscount: 101m)
            }));
        Assert.Equal("discount_exceeds_line_total", discEx.Code);

        var pbEx = Assert.Throws<DomainValidationException>(() =>
            PurchaseInvoice.Create(
                TenantId, BranchId, PurchaseDate, CreatedBy,
                new[] { new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1, 100m) },
                printedBillTotal: -5m));
        Assert.Equal("invalid_printed_bill_total", pbEx.Code);
    }

    [Fact]
    public void Create_EmptyLinesOrBadQtyPrecision_Throws()
    {
        var emptyEx = Assert.Throws<DomainValidationException>(() =>
            PurchaseInvoice.Create(TenantId, BranchId, PurchaseDate, CreatedBy, Array.Empty<PurchaseInvoiceLineSpec>()));
        Assert.Equal("purchase_lines_required", emptyEx.Code);

        var scaleEx = Assert.Throws<DomainValidationException>(() =>
            PurchaseInvoice.Create(
                TenantId, BranchId, PurchaseDate, CreatedBy,
                new[] { new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1.2345m, 100m) }));
        Assert.Equal("invalid_quantity_precision", scaleEx.Code);
    }

    [Fact]
    public void ReclassifyToInvoiced_UpdatesHeaderAndAllLinesWithoutChangingFinancials()
    {
        var invoice = PurchaseInvoice.Create(
            TenantId, BranchId, new DateOnly(2027, 2, 15), CreatedBy,
            new[]
            {
                new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 2, 500m, GstRate: 18m, IsTaxCreditable: true),
                new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1, 300m, GstRate: 0m)
            },
            supplierId: SupplierId,
            freight: 100m,
            amountPaid: 400m,
            paymentMode: SupplierPaymentMode.Cash);

        Assert.Equal("26-27", invoice.FinancialYear);
        Assert.Equal(PurchaseDocumentClassification.Unbilled, invoice.DocumentClassification);
        var originalTotal = invoice.TotalAmount;
        var actor = Guid.NewGuid();
        var at = new DateTimeOffset(2027, 2, 20, 10, 0, 0, TimeSpan.Zero);

        invoice.ReclassifyToInvoiced("  GST-77 ", actor, at, "Tax invoice received");

        Assert.Equal(PurchaseDocumentClassification.Invoiced, invoice.DocumentClassification);
        Assert.Equal("GST-77", invoice.SupplierInvoiceNo);
        Assert.Equal("GST-77", invoice.NormalizedSupplierInvoiceNo);
        Assert.Equal(originalTotal, invoice.TotalAmount);
        Assert.Equal(400m, invoice.AmountPaid);
        Assert.All(invoice.Lines, line =>
        {
            Assert.Equal(PurchaseDocumentClassification.Invoiced, line.DocumentClassification);
            Assert.Equal("GST-77", line.SupplierInvoiceNo);
            Assert.Equal(actor, line.ReclassifiedByUserId);
            Assert.Equal("Tax invoice received", line.ReclassificationReason);
        });

        var again = Assert.Throws<DomainValidationException>(() =>
            invoice.ReclassifyToInvoiced("GST-78", actor, at, "Retry"));
        Assert.Equal("purchase_already_invoiced", again.Code);
    }

    [Fact]
    public void NormalizeSupplierInvoiceNo_AndFinancialYear_HandleBoundaries()
    {
        Assert.Equal("AB-12/34", PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo("  ab-12/34  "));
        Assert.Equal("INV 09", PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo("inv   \t 09"));
        Assert.Null(PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo("   "));
        Assert.Throws<DomainValidationException>(() =>
            PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo("INV\0BAD"));
    }
}
