using System.Text.RegularExpressions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Purchasing;

public readonly record struct PurchaseInvoiceLineSpec(
    Guid ProductId,
    Guid? ProductVariantId,
    decimal Qty,
    decimal PurchaseRate,
    decimal LineDiscount = 0m,
    string? HsnCode = null,
    decimal GstRate = 0m,
    bool IsTaxCreditable = true);

public readonly record struct AllocatedPurchaseLine(
    int LineNumber,
    Guid ProductId,
    Guid? ProductVariantId,
    decimal Qty,
    decimal PurchaseRate,
    decimal LineGross,
    decimal LineDiscount,
    decimal LineSubtotal,
    string? HsnCode,
    decimal GstRate,
    bool IsTaxCreditable,
    decimal TaxAmount,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal CreditableTax,
    decimal LineNonCreditableTax,
    decimal AllocatedFreight,
    decimal AllocatedPurchaseDiscount,
    decimal AllocatedNonCreditableTax,
    decimal AllocatedOtherAdjustments,
    decimal TotalNonCreditableTax,
    decimal TotalLandedCost,
    decimal RecognizedUnitCost,
    decimal LineTotalAmount);

public readonly record struct PurchaseInvoiceAllocationResult(
    IReadOnlyList<AllocatedPurchaseLine> Lines,
    decimal Subtotal,
    decimal LineDiscountTotal,
    decimal Freight,
    decimal PurchaseDiscount,
    decimal HeaderNonCreditableTax,
    decimal OtherAdjustments,
    decimal CreditableTaxTotal,
    decimal LineNonCreditableTaxTotal,
    decimal NonCreditableTaxTotal,
    decimal TotalTax,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal TotalLandedCost,
    decimal TotalAmount);

public static partial class PurchaseInvoiceAllocator
{
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    public static string? NormalizeSupplierInvoiceNo(string? supplierInvoiceNo)
    {
        if (string.IsNullOrWhiteSpace(supplierInvoiceNo))
            return null;

        var trimmed = supplierInvoiceNo.Trim();
        if (trimmed.Contains('\0'))
        {
            throw new DomainValidationException(
                "invalid_supplier_invoice_no",
                "Supplier invoice number cannot contain NUL characters.");
        }

        return WhitespaceRegex().Replace(trimmed, " ").ToUpperInvariant();
    }

    public static string? TrimSupplierInvoiceNo(string? supplierInvoiceNo)
    {
        if (string.IsNullOrWhiteSpace(supplierInvoiceNo))
            return null;

        var trimmed = supplierInvoiceNo.Trim();
        if (trimmed.Contains('\0'))
        {
            throw new DomainValidationException(
                "invalid_supplier_invoice_no",
                "Supplier invoice number cannot contain NUL characters.");
        }

        if (trimmed.Length > 100)
        {
            throw new DomainValidationException(
                "invalid_supplier_invoice_no",
                "Supplier invoice number cannot exceed 100 characters.");
        }

        return trimmed;
    }

    public static PurchaseInvoiceAllocationResult Allocate(
        IReadOnlyList<PurchaseInvoiceLineSpec> lineSpecs,
        decimal freight = 0m,
        decimal purchaseDiscount = 0m,
        decimal headerNonCreditableTax = 0m,
        decimal otherAdjustments = 0m,
        bool isInterState = false)
    {
        if (lineSpecs is null || lineSpecs.Count == 0)
        {
            throw new DomainValidationException(
                "purchase_lines_required",
                "A purchase invoice must contain at least one line item.");
        }

        if (freight < 0m)
            throw new DomainValidationException("invalid_freight", "Freight cannot be negative.");
        if (purchaseDiscount < 0m)
            throw new DomainValidationException("invalid_purchase_discount", "Purchase discount cannot be negative.");
        if (headerNonCreditableTax < 0m)
            throw new DomainValidationException("invalid_non_creditable_tax", "Non-creditable tax cannot be negative.");

        var roundedFreight = Money.Round2(freight);
        var roundedDiscount = Money.Round2(purchaseDiscount);
        var roundedHeaderNonCreditableTax = Money.Round2(headerNonCreditableTax);
        var roundedOther = Money.Round2(otherAdjustments);

        var lineBases = new List<(
            PurchaseInvoiceLineSpec Spec,
            decimal Gross,
            decimal Discount,
            decimal Subtotal,
            string? HsnCode,
            decimal GstRate,
            decimal TaxAmount,
            decimal Cgst,
            decimal Sgst,
            decimal Igst,
            decimal CreditableTax,
            decimal LineNonCreditableTax)>(lineSpecs.Count);

        for (var i = 0; i < lineSpecs.Count; i++)
        {
            var spec = lineSpecs[i];
            if (spec.ProductId == Guid.Empty)
                throw new DomainValidationException("invalid_product_id", $"Line {i + 1}: Product ID is required.");
            if (spec.ProductVariantId == Guid.Empty)
                throw new DomainValidationException("invalid_variant_id", $"Line {i + 1}: Product variant ID cannot be empty.");

            QuantityRules.EnsurePositive(spec.Qty, $"Line {i + 1} quantity");
            if (spec.PurchaseRate < 0m)
                throw new DomainValidationException("invalid_purchase_rate", $"Line {i + 1}: Purchase rate cannot be negative.");
            if (spec.LineDiscount < 0m)
                throw new DomainValidationException("invalid_line_discount", $"Line {i + 1}: Line discount cannot be negative.");
            if (spec.GstRate < 0m || spec.GstRate > 100m)
                throw new DomainValidationException("invalid_gst_rate", $"Line {i + 1}: GST rate must be between 0 and 100.");

            string? normalizedHsn = null;
            if (!string.IsNullOrWhiteSpace(spec.HsnCode))
            {
                normalizedHsn = spec.HsnCode.Trim();
                if (normalizedHsn.Contains('\0') || normalizedHsn.Length > 32)
                {
                    throw new DomainValidationException(
                        "invalid_hsn_code",
                        $"Line {i + 1}: HSN code cannot contain NUL characters or exceed 32 characters.");
                }
            }

            var gross = Money.Round2(spec.Qty * spec.PurchaseRate);
            var discount = Money.Round2(spec.LineDiscount);
            if (discount > gross)
            {
                throw new DomainValidationException(
                    "discount_exceeds_line_total",
                    $"Line {i + 1}: Line discount cannot exceed line gross amount ({gross:F2}).");
            }

            var subtotal = Money.Round2(gross - discount);
            var gstRate = Money.Round2(spec.GstRate);
            var taxAmount = gstRate > 0m ? Money.Round2(subtotal * gstRate / 100m) : 0m;

            decimal cgst, sgst, igst;
            if (isInterState)
            {
                cgst = 0m;
                sgst = 0m;
                igst = taxAmount;
            }
            else
            {
                cgst = Money.Round2(taxAmount / 2m);
                sgst = Money.Round2(taxAmount - cgst);
                igst = 0m;
            }

            var creditableTax = spec.IsTaxCreditable ? taxAmount : 0m;
            var lineNonCreditableTax = spec.IsTaxCreditable ? 0m : taxAmount;

            lineBases.Add((
                spec,
                gross,
                discount,
                subtotal,
                normalizedHsn,
                gstRate,
                taxAmount,
                cgst,
                sgst,
                igst,
                creditableTax,
                lineNonCreditableTax));
        }

        var subtotalWeights = lineBases.Select(l => Money.Of(l.Subtotal).ToPaise()).ToArray();
        var hasPositiveSubtotal = subtotalWeights.Any(w => w > 0);
        // Zero-subtotal fallback (e.g., all free-sample lines): allocate deterministically by quantity (milli-units).
        var weights = hasPositiveSubtotal
            ? subtotalWeights
            : lineBases.Select(l => (long)decimal.Round(l.Spec.Qty * 1000m, 0, MidpointRounding.AwayFromZero)).ToArray();

        var freightShares = AllocateProportionalPaise(Money.Of(roundedFreight).ToPaise(), weights);
        var discountShares = AllocateProportionalPaise(Money.Of(roundedDiscount).ToPaise(), weights);
        var headerTaxShares = AllocateProportionalPaise(Money.Of(roundedHeaderNonCreditableTax).ToPaise(), weights);
        var otherShares = AllocateProportionalPaise(Money.Of(roundedOther).ToPaise(), weights);

        var allocatedLines = new List<AllocatedPurchaseLine>(lineBases.Count);
        decimal totalSubtotal = 0m;
        decimal totalLineDiscount = 0m;
        decimal totalCreditableTax = 0m;
        decimal totalLineNonCreditableTax = 0m;
        decimal totalCgst = 0m;
        decimal totalSgst = 0m;
        decimal totalIgst = 0m;
        decimal totalLanded = 0m;
        decimal totalAmount = 0m;

        for (var i = 0; i < lineBases.Count; i++)
        {
            var b = lineBases[i];
            var allocFreight = Money.FromPaise(freightShares[i]).Amount;
            var allocDiscount = Money.FromPaise(discountShares[i]).Amount;
            var allocHeaderTax = Money.FromPaise(headerTaxShares[i]).Amount;
            var allocOther = Money.FromPaise(otherShares[i]).Amount;
            var lineTotalNonCreditableTax = Money.Round2(b.LineNonCreditableTax + allocHeaderTax);

            var lineLandedCost = Money.Round2(
                b.Subtotal
                + allocFreight
                - allocDiscount
                + lineTotalNonCreditableTax
                + allocOther);

            if (lineLandedCost < 0m)
            {
                throw new DomainValidationException(
                    "invalid_landed_cost",
                    $"Line {i + 1}: Total landed purchase cost cannot be negative ({lineLandedCost:F2}).");
            }

            var recognizedUnitCost = Money.Round2(lineLandedCost / b.Spec.Qty);
            var lineTotalAmount = Money.Round2(lineLandedCost + b.CreditableTax);

            allocatedLines.Add(new AllocatedPurchaseLine(
                LineNumber: i + 1,
                ProductId: b.Spec.ProductId,
                ProductVariantId: b.Spec.ProductVariantId,
                Qty: b.Spec.Qty,
                PurchaseRate: b.Spec.PurchaseRate,
                LineGross: b.Gross,
                LineDiscount: b.Discount,
                LineSubtotal: b.Subtotal,
                HsnCode: b.HsnCode,
                GstRate: b.GstRate,
                IsTaxCreditable: b.Spec.IsTaxCreditable,
                TaxAmount: b.TaxAmount,
                Cgst: b.Cgst,
                Sgst: b.Sgst,
                Igst: b.Igst,
                CreditableTax: b.CreditableTax,
                LineNonCreditableTax: b.LineNonCreditableTax,
                AllocatedFreight: allocFreight,
                AllocatedPurchaseDiscount: allocDiscount,
                AllocatedNonCreditableTax: allocHeaderTax,
                AllocatedOtherAdjustments: allocOther,
                TotalNonCreditableTax: lineTotalNonCreditableTax,
                TotalLandedCost: lineLandedCost,
                RecognizedUnitCost: recognizedUnitCost,
                LineTotalAmount: lineTotalAmount));

            totalSubtotal += b.Subtotal;
            totalLineDiscount += b.Discount;
            totalCreditableTax += b.CreditableTax;
            totalLineNonCreditableTax += b.LineNonCreditableTax;
            totalCgst += b.Cgst;
            totalSgst += b.Sgst;
            totalIgst += b.Igst;
            totalLanded += lineLandedCost;
            totalAmount += lineTotalAmount;
        }

        totalSubtotal = Money.Round2(totalSubtotal);
        totalLineDiscount = Money.Round2(totalLineDiscount);
        totalCreditableTax = Money.Round2(totalCreditableTax);
        totalLineNonCreditableTax = Money.Round2(totalLineNonCreditableTax);
        var totalNonCreditableTax = Money.Round2(totalLineNonCreditableTax + roundedHeaderNonCreditableTax);
        var totalTax = Money.Round2(totalCreditableTax + totalNonCreditableTax);
        totalCgst = Money.Round2(totalCgst);
        totalSgst = Money.Round2(totalSgst);
        totalIgst = Money.Round2(totalIgst);
        totalLanded = Money.Round2(totalLanded);
        totalAmount = Money.Round2(totalAmount);

        return new PurchaseInvoiceAllocationResult(
            Lines: allocatedLines,
            Subtotal: totalSubtotal,
            LineDiscountTotal: totalLineDiscount,
            Freight: roundedFreight,
            PurchaseDiscount: roundedDiscount,
            HeaderNonCreditableTax: roundedHeaderNonCreditableTax,
            OtherAdjustments: roundedOther,
            CreditableTaxTotal: totalCreditableTax,
            LineNonCreditableTaxTotal: totalLineNonCreditableTax,
            NonCreditableTaxTotal: totalNonCreditableTax,
            TotalTax: totalTax,
            TotalCgst: totalCgst,
            TotalSgst: totalSgst,
            TotalIgst: totalIgst,
            TotalLandedCost: totalLanded,
            TotalAmount: totalAmount);
    }

    /// <summary>
    /// Allocates <paramref name="totalPaise"/> proportionally to non-negative <paramref name="weights"/>
    /// using truncation toward zero and assigning the remainder paisa to the largest line
    /// (tie-broken deterministically by lowest index). Guarantees strict sum conservation.
    /// </summary>
    public static long[] AllocateProportionalPaise(long totalPaise, IReadOnlyList<long> weights)
    {
        var count = weights.Count;
        var result = new long[count];
        if (count == 0 || totalPaise == 0)
            return result;

        decimal totalWeight = 0m;
        var largestIndex = 0;
        var largestWeight = weights[0];
        for (var i = 0; i < count; i++)
        {
            var w = weights[i];
            if (w < 0)
                throw new DomainValidationException("invalid_allocation_weight", "Allocation weights cannot be negative.");
            totalWeight += w;
            if (w > largestWeight)
            {
                largestWeight = w;
                largestIndex = i;
            }
        }

        if (totalWeight <= 0m)
        {
            result[0] = totalPaise;
            return result;
        }

        long allocatedSum = 0;
        for (var i = 0; i < count; i++)
        {
            var rawShare = (decimal)totalPaise * weights[i] / totalWeight;
            var truncated = (long)decimal.Truncate(rawShare);
            result[i] = truncated;
            allocatedSum += truncated;
        }

        var remainder = totalPaise - allocatedSum;
        result[largestIndex] += remainder;
        return result;
    }
}
