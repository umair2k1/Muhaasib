using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Application.Catalog.Products;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Suppliers;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tax;

namespace Muhaasib.Application.Purchasing;

internal sealed record PurchaseInvoicePostRequest(
    DateOnly PurchaseDate,
    IReadOnlyList<PurchaseInvoiceLineInput> Lines,
    Guid? SupplierId = null,
    string? SupplierName = null,
    string? SupplierPhone = null,
    string? SupplierAddress = null,
    string? SupplierGstin = null,
    string? SellerName = null,
    string? SellerPhone = null,
    string? SellerAddress = null,
    string? SupplierInvoiceNo = null,
    string? DocumentClassification = null,
    string? PlaceOfSupplyStateCode = null,
    decimal Freight = 0m,
    decimal PurchaseDiscount = 0m,
    decimal NonCreditableTax = 0m,
    decimal OtherAdjustments = 0m,
    decimal? PrintedBillTotal = null,
    decimal AmountPaid = 0m,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    Guid? SupplierPaymentApprovalRequestId = null,
    string? DuplicateOverrideReason = null,
    Guid? ImportBatchId = null,
    bool MirrorSingleLinePaymentTerms = false,
    string AuditAction = "purchase_invoice.created",
    Guid? SourceExtractionDraftId = null,
    Guid? SourceAttachmentId = null);

internal sealed record PurchaseInvoicePostOutcome(
    PurchaseInvoice Invoice,
    PurchaseInvoiceDto Dto);

internal static class PurchaseInvoicePostingService
{
    public static async Task<PurchaseInvoicePostOutcome> PostAsync(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        ISupplierLedgerService supplierLedger,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext,
        IOperationContext? operationContext,
        PurchaseInvoicePostRequest request,
        CancellationToken ct)
    {
        var branchId = branchContext.CurrentBranchId
            ?? throw new DomainException("branch_context_required", "This operation requires branch context.");

        await DailyCashCloseGuard.EnsureDayOpenAsync(db, scope.TenantId, branchId, request.PurchaseDate, ct);
        await CashHelper.ValidateOptionalPaymentAccountAsync(
            db, scope.TenantId, request.PaymentAccountId, request.PaymentMode, branchId, ct);

        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(db, scope.TenantId, branchId, ct);
        if (!branchCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        if (!branchCaps.HoldsInventory)
        {
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");
        }

        string? supplierName = request.SupplierName;
        string? supplierPhone = request.SupplierPhone;
        string? supplierAddress = request.SupplierAddress;
        string? supplierGstin = string.IsNullOrWhiteSpace(request.SupplierGstin)
            ? null
            : request.SupplierGstin.Trim().ToUpperInvariant();

        if (request.SupplierId.HasValue)
        {
            var supplier = await db.Set<Supplier>()
                .AsNoTracking()
                .Where(s => s.TenantId == scope.TenantId && s.Id == request.SupplierId.Value)
                .Select(s => new { s.Name, s.Phone, s.Address, s.Gstin })
                .FirstOrDefaultAsync(ct)
                ?? throw new DomainValidationException("supplier_not_found", "The specified supplier was not found.");

            supplierName = string.IsNullOrWhiteSpace(supplierName) ? supplier.Name : supplierName;
            supplierPhone = string.IsNullOrWhiteSpace(supplierPhone) ? supplier.Phone : supplierPhone;
            supplierAddress = string.IsNullOrWhiteSpace(supplierAddress) ? supplier.Address : supplierAddress;
            supplierGstin ??= supplier.Gstin;
        }

        var (placeOfSupplyStateCode, isInterState) = GstSupplyContext.Resolve(
            branchCaps.Branch.Gstin,
            supplierGstin,
            request.PlaceOfSupplyStateCode);

        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        var operationId = RequestAttribution.ResolveOperationId(operationContext, clientContext);
        var now = clock.UtcNow;

        if (request.Lines is null || request.Lines.Count == 0)
        {
            throw new DomainValidationException(
                "purchase_lines_required",
                "A purchase invoice must contain at least one line item.");
        }

        var seenImeis = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNewBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lineSpecs = new List<PurchaseInvoiceLineSpec>(request.Lines.Count);
        var convertedLines = new List<QuantityConversionResult>(request.Lines.Count);
        var lineImeis = new List<IReadOnlyList<string>?>(request.Lines.Count);
        var autoCreatedProducts = new List<(Product Product, ProductVariant Variant, ProductBarcode? Barcode)>();
        BarcodeSettingsConfig? barcodeSettings = null;

        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            Guid resolvedProductId;
            Guid? resolvedVariantId = line.ProductVariantId;
            QuantityConversionResult convertedQty;
            string? resolvedHsn = line.HsnCode;
            decimal resolvedGst = line.GstRate ?? 0m;

            if (line.NewProduct is not null)
            {
                if (line.ProductId.HasValue && line.ProductId.Value != Guid.Empty)
                {
                    throw new DomainValidationException(
                        "invalid_inline_product",
                        $"Line {i + 1}: Specify either ProductId or NewProduct, not both.");
                }

                var np = line.NewProduct;
                if (string.IsNullOrWhiteSpace(np.Name))
                {
                    throw new DomainValidationException(
                        "invalid_inline_product",
                        $"Line {i + 1}: New product name is required.");
                }

                var category = await CatalogAttributeHelper.ResolveCategoryAsync(
                    db, scope.TenantId, np.CategoryId, np.Category, ct);
                var effectiveCategoryName = category?.Name ?? np.Category;
                resolvedHsn = !string.IsNullOrWhiteSpace(line.HsnCode) ? line.HsnCode : np.HsnCode;
                resolvedGst = line.GstRate ?? np.GstRate;

                var product = Product.Create(
                    tenantId: scope.TenantId,
                    name: np.Name,
                    category: effectiveCategoryName,
                    sellPrice: np.SellPrice,
                    purchasePrice: line.PurchaseRate,
                    gstRate: resolvedGst,
                    hsnCode: string.IsNullOrWhiteSpace(resolvedHsn) ? null : resolvedHsn.Trim(),
                    createdAt: now,
                    categoryId: category?.Id,
                    wholesalePrice: np.WholesalePrice,
                    minimumSellingPrice: np.MinimumSellingPrice,
                    isSerialized: np.IsSerialized,
                    warrantyMonths: np.WarrantyMonths,
                    unitOfMeasure: np.UnitOfMeasure ?? line.Unit,
                    allowDecimalQty: np.AllowDecimalQty,
                    mrp: np.Mrp,
                    exchangePrice: np.ExchangePrice);
                product.SetTaxable(np.IsTaxable);

                var defaultSku = $"SKU-{product.Id.ToString("N")[..8].ToUpperInvariant()}";
                var defaultVariant = ProductVariant.Create(
                    tenantId: scope.TenantId,
                    productId: product.Id,
                    sku: defaultSku,
                    name: "Default",
                    sellPrice: product.SellPrice,
                    purchasePrice: product.PurchasePrice,
                    isDefault: true,
                    createdAt: now,
                    wholesalePrice: product.WholesalePrice,
                    minimumSellingPrice: product.MinimumSellingPrice,
                    mrp: product.Mrp,
                    exchangePrice: product.ExchangePrice);

                ProductBarcode? barcodeEntity = null;
                if (!string.IsNullOrWhiteSpace(np.Barcode))
                {
                    var normalizedBc = ProductBarcode.Normalize(np.Barcode);
                    barcodeSettings ??= await BarcodeSettingsHelper.LoadAsync(db, scope.TenantId, ct);
                    if (!barcodeSettings.AllowDuplicateBarcodeAcrossVariants)
                    {
                        if (!seenNewBarcodes.Add(normalizedBc))
                        {
                            throw new DomainException(
                                "barcode_already_assigned",
                                $"Barcode '{np.Barcode.Trim()}' appears on multiple new product lines in this invoice.");
                        }

                        var existsInDb = await db.Set<ProductBarcode>()
                            .AsNoTracking()
                            .AnyAsync(b => b.TenantId == scope.TenantId && b.NormalizedBarcode == normalizedBc, ct);
                        if (existsInDb)
                        {
                            throw new DomainException(
                                "barcode_already_assigned",
                                $"Barcode '{np.Barcode.Trim()}' is already assigned to an existing product.");
                        }
                    }

                    barcodeEntity = ProductBarcode.Create(
                        tenantId: scope.TenantId,
                        productId: product.Id,
                        productVariantId: defaultVariant.Id,
                        barcode: np.Barcode,
                        barcodeType: BarcodeTypes.Manufacturer,
                        isPrimary: true,
                        createdByUserId: scope.UserId,
                        createdAt: now);
                }

                await db.Set<Product>().AddAsync(product, ct);
                await db.Set<ProductVariant>().AddAsync(defaultVariant, ct);
                if (barcodeEntity is not null)
                {
                    await db.Set<ProductBarcode>().AddAsync(barcodeEntity, ct);
                }

                autoCreatedProducts.Add((product, defaultVariant, barcodeEntity));
                resolvedProductId = product.Id;
                resolvedVariantId = defaultVariant.Id;
                convertedQty = QuantityRules.ConvertToBase(
                    line.Qty,
                    line.Unit,
                    product.ResolveEffectiveUom(defaultVariant),
                    allowZero: false,
                    fieldName: $"Line {i + 1} quantity");
            }
            else
            {
                if (!line.ProductId.HasValue || line.ProductId.Value == Guid.Empty)
                {
                    throw new DomainValidationException(
                        "invalid_product_id",
                        $"Line {i + 1}: Product ID is required when NewProduct is not supplied.");
                }

                resolvedProductId = line.ProductId.Value;
                convertedQty = await UomResolutionHelper.ConvertToBaseAsync(
                    db, scope.TenantId, resolvedProductId, resolvedVariantId,
                    line.Qty, line.Unit, allowZero: false, fieldName: $"Line {i + 1} quantity", ct: ct);
            }

            if (line.Imeis is { Count: > 0 })
            {
                if (!QuantityRules.IsInteger(convertedQty.BaseQty) || line.Imeis.Count != (int)convertedQty.BaseQty)
                {
                    throw new DomainValidationException(
                        "imei_count_mismatch",
                        $"Line {i + 1}: The number of IMEIs ({line.Imeis.Count}) must exactly match the purchase quantity ({QuantityRules.Format(convertedQty.BaseQty)}).");
                }

                foreach (var rawImei in line.Imeis)
                {
                    if (string.IsNullOrWhiteSpace(rawImei))
                    {
                        throw new DomainValidationException(
                            "invalid_imei",
                            $"Line {i + 1}: IMEI cannot be empty.");
                    }

                    if (!seenImeis.Add(rawImei.Trim()))
                    {
                        throw new DomainValidationException(
                            "duplicate_imei",
                            $"Line {i + 1}: Duplicate IMEI '{rawImei.Trim()}' submitted in the same purchase invoice.");
                    }
                }
            }

            lineSpecs.Add(new PurchaseInvoiceLineSpec(
                ProductId: resolvedProductId,
                ProductVariantId: resolvedVariantId,
                Qty: convertedQty.BaseQty,
                PurchaseRate: line.PurchaseRate,
                LineDiscount: line.LineDiscount,
                HsnCode: resolvedHsn,
                GstRate: resolvedGst,
                IsTaxCreditable: line.IsTaxCreditable));
            convertedLines.Add(convertedQty);
            lineImeis.Add(line.Imeis);
        }

        // Duplicate invoice check for INVOICED bills with a linked supplier.
        var trimmedInvoiceNo = PurchaseInvoiceAllocator.TrimSupplierInvoiceNo(request.SupplierInvoiceNo);
        var normalizedInvoiceNo = PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo(trimmedInvoiceNo);
        var resolvedClassification = string.IsNullOrWhiteSpace(request.DocumentClassification)
            ? PurchaseDocumentClassification.DefaultForInvoiceNo(trimmedInvoiceNo)
            : PurchaseDocumentClassification.NormalizeOrThrow(request.DocumentClassification);
        var financialYear = InvoiceNumberFormatter.FinancialYearLabel(request.PurchaseDate);

        Guid? duplicateOverrideUserId = null;
        DateTimeOffset? duplicateOverrideAt = null;
        string? duplicateOverrideReason = null;
        Guid? matchedDuplicateInvoiceId = null;

        if (request.SupplierId.HasValue
            && string.Equals(resolvedClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal)
            && normalizedInvoiceNo is not null)
        {
            var duplicateCheck = await ResolveDuplicateHandlingAsync(
                db,
                scope,
                request.SupplierId.Value,
                trimmedInvoiceNo!,
                normalizedInvoiceNo,
                financialYear,
                request.DuplicateOverrideReason,
                request.ImportBatchId,
                excludeInvoiceId: null,
                now,
                ct);

            matchedDuplicateInvoiceId = duplicateCheck.MatchedDuplicateId;
            duplicateOverrideUserId = duplicateCheck.OverrideUserId;
            duplicateOverrideAt = duplicateCheck.OverrideAt;
            duplicateOverrideReason = duplicateCheck.OverrideReason;
        }

        // Build aggregate first to validate line math, landed costs, printed bill total, and payment terms
        // before checking approval thresholds so validation failures return their exact domain error.
        var invoice = PurchaseInvoice.Create(
            tenantId: scope.TenantId,
            branchId: branchId,
            purchaseDate: request.PurchaseDate,
            createdBy: scope.UserId,
            lineSpecs: lineSpecs,
            supplierId: request.SupplierId,
            supplierName: supplierName,
            supplierPhone: supplierPhone,
            supplierAddress: supplierAddress,
            supplierGstin: supplierGstin,
            sellerName: request.SellerName,
            sellerPhone: request.SellerPhone,
            sellerAddress: request.SellerAddress,
            supplierInvoiceNo: trimmedInvoiceNo,
            documentClassification: resolvedClassification,
            placeOfSupplyStateCode: placeOfSupplyStateCode,
            isInterState: isInterState,
            importBatchId: request.ImportBatchId,
            freight: request.Freight,
            purchaseDiscount: request.PurchaseDiscount,
            nonCreditableTax: request.NonCreditableTax,
            otherAdjustments: request.OtherAdjustments,
            printedBillTotal: request.PrintedBillTotal,
            amountPaid: request.AmountPaid,
            paymentMode: request.PaymentMode,
            paymentAccountId: request.PaymentAccountId,
            supplierPaymentApprovalRequestId: null,
            duplicateOverrideByUserId: duplicateOverrideUserId,
            duplicateOverrideAt: duplicateOverrideAt,
            duplicateOverrideReason: duplicateOverrideReason,
            createdAt: now,
            deviceId: deviceId,
            operationId: operationId,
            mirrorSingleLinePaymentTerms: request.MirrorSingleLinePaymentTerms,
            sourceExtractionDraftId: request.SourceExtractionDraftId,
            sourceAttachmentId: request.SourceAttachmentId);

        ApprovedThresholdCheckResult? approvedPaymentCheck = null;
        if (invoice.AmountPaid > 0m)
        {
            approvedPaymentCheck = await ApprovalThresholdHelper.EnsureThresholdSatisfiedAsync(
                db,
                scope,
                ApprovalOperationTypes.SupplierPaymentThreshold,
                invoice.AmountPaid,
                branchId,
                expectedEntityType: "Supplier",
                expectedEntityId: invoice.SupplierId?.ToString(),
                request.SupplierPaymentApprovalRequestId,
                isAlreadyUsedAsync: async approvalId =>
                    await db.Set<SupplierTransaction>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(t => t.TenantId == scope.TenantId && t.ApprovalRequestId == approvalId, ct)
                    || await db.Set<PurchaseInvoice>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(pi => pi.TenantId == scope.TenantId && pi.SupplierPaymentApprovalRequestId == approvalId, ct)
                    || await db.Set<Purchase>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(p => p.TenantId == scope.TenantId && p.SupplierPaymentApprovalRequestId == approvalId, ct),
                requiredErrorCode: "supplier_payment_approval_required",
                alreadyUsedErrorCode: "supplier_payment_approval_already_used",
                ct);

            if (approvedPaymentCheck is not null)
            {
                invoice.AttachSupplierPaymentApproval(
                    approvedPaymentCheck.Approval.Id,
                    mirrorToSingleLine: request.MirrorSingleLinePaymentTerms);
            }
        }

        await db.Set<PurchaseInvoice>().AddAsync(invoice, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_purchase_invoices_supplier_invoice_fy"))
        {
            throw new DomainException(
                "duplicate_supplier_invoice",
                $"Supplier invoice '{trimmedInvoiceNo}' already exists for this supplier in financial year {financialYear}.");
        }
        catch (DbUpdateException ex) when (
            ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_purchase_invoices_supplier_payment_approval_request_id")
            || ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_purchases_supplier_payment_approval_request_id"))
        {
            throw new DomainValidationException(
                "supplier_payment_approval_already_used",
                "This SupplierPaymentThreshold approval request has already been used.");
        }
        catch (DbUpdateException ex) when (IsBarcodeUniqueViolation(ex))
        {
            throw new DomainException(
                "barcode_already_assigned",
                "One or more barcodes on the new products are already assigned to an existing product.");
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            throw new DomainValidationException("supplier_not_found", "The specified supplier was not found.");
        }

        // Persist stock receipts, pooled WAC updates, and serialized IMEIs for every line.
        var avgCostByLineId = new Dictionary<Guid, decimal>(invoice.Lines.Count);
        var imeiIdsByLineId = new Dictionary<Guid, IReadOnlyList<Guid>>(invoice.Lines.Count);

        for (var i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            var lineAllocation = new LandedCostAllocation(
                BaseCost: line.LineSubtotal,
                Freight: line.Freight,
                PurchaseDiscount: line.PurchaseDiscount,
                NonCreditableTax: line.NonCreditableTax,
                OtherAdjustments: line.OtherAdjustments,
                TotalLandedCost: line.TotalLandedCost,
                RecognizedUnitCost: line.RecognizedUnitCost);

            var recalculation = await stockService.RecordPurchaseStockAsync(
                branchId,
                line.ProductId,
                line.ProductVariantId,
                line.Id,
                line.Qty,
                line.PurchaseRate,
                lineAllocation,
                now,
                scope.UserId,
                deviceId,
                operationId,
                ct);

            avgCostByLineId[line.Id] = recalculation.NewAvgCost;

            var createdImeiIds = new List<Guid>();
            var imeisForLine = lineImeis[i];
            if (imeisForLine is { Count: > 0 })
            {
                foreach (var imeiStr in imeisForLine)
                {
                    var imeiRow = InventoryImei.Create(
                        scope.TenantId,
                        branchId,
                        line.ProductId,
                        line.Id,
                        imeiStr,
                        invoice.PurchaseDate,
                        line.RecognizedUnitCost);
                    await db.Set<InventoryImei>().AddAsync(imeiRow, ct);
                    createdImeiIds.Add(imeiRow.Id);
                }
            }
            imeiIdsByLineId[line.Id] = createdImeiIds;
        }

        // Emit exactly ONE SupplierTransaction Bill (+ optional Payment) per invoice header.
        if (invoice.SupplierId.HasValue && invoice.TotalAmount > 0m)
        {
            var referenceNo = string.IsNullOrWhiteSpace(invoice.SupplierInvoiceNo)
                ? invoice.Id.ToString()
                : invoice.SupplierInvoiceNo;

            var billTxn = SupplierTransaction.Create(
                scope.TenantId,
                invoice.SupplierId.Value,
                branchId,
                SupplierTransactionType.Bill,
                invoice.TotalAmount,
                invoice.AmountPaid == 0m ? SupplierPaymentMode.Credit : null,
                referenceNo,
                invoice.PurchaseDate,
                $"Purchase invoice {referenceNo} ({invoice.Lines.Count} line(s))",
                scope.UserId,
                createdAt: now,
                deviceId: deviceId,
                operationId: operationId);

            await db.Set<SupplierTransaction>().AddAsync(billTxn, ct);
            await supplierLedger.RecordBillAsync(
                invoice.SupplierId.Value,
                invoice.TotalAmount,
                branchId,
                invoice.PurchaseDate,
                billTxn.Id.ToString(),
                ct);

            if (invoice.AmountPaid > 0m)
            {
                var paymentTxn = SupplierTransaction.Create(
                    scope.TenantId,
                    invoice.SupplierId.Value,
                    branchId,
                    SupplierTransactionType.Payment,
                    invoice.AmountPaid,
                    invoice.PaymentMode,
                    referenceNo,
                    invoice.PurchaseDate,
                    $"Upfront payment for purchase invoice {referenceNo}",
                    scope.UserId,
                    createdAt: now,
                    deviceId: deviceId,
                    operationId: operationId,
                    paymentAccountId: invoice.PaymentAccountId,
                    approvalRequestId: approvedPaymentCheck?.Approval.Id);

                await db.Set<SupplierTransaction>().AddAsync(paymentTxn, ct);
                await supplierLedger.RecordPaymentAsync(
                    invoice.SupplierId.Value,
                    invoice.AmountPaid,
                    branchId,
                    invoice.PurchaseDate,
                    paymentTxn.Id.ToString(),
                    ct);
                await CashHelper.RecordPaymentAccountEntryAsync(
                    db, scope.TenantId, invoice.PaymentAccountId, branchId,
                    isInflow: false, invoice.AmountPaid, invoice.PurchaseDate,
                    "SupplierPayment", paymentTxn.Id.ToString(), $"Upfront payment for purchase invoice {referenceNo}",
                    scope.UserId, deviceId, operationId, now, ct);
            }
        }
        else if (invoice.AmountPaid > 0m)
        {
            await CashHelper.RecordPaymentAccountEntryAsync(
                db, scope.TenantId, invoice.PaymentAccountId, branchId,
                isInflow: false, invoice.AmountPaid, invoice.PurchaseDate,
                "PurchasePayment", invoice.Id.ToString(), $"Unregistered purchase invoice {invoice.Id}",
                scope.UserId, deviceId, operationId, now, ct);
        }

        if (autoCreatedProducts.Count > 0)
        {
            foreach (var created in autoCreatedProducts)
            {
                await audit.WriteAsync(
                    branchId,
                    "purchase_invoice.product_auto_created",
                    "Product",
                    created.Product.Id.ToString(),
                    new
                    {
                        PurchaseInvoiceId = invoice.Id,
                        ProductId = created.Product.Id,
                        VariantId = created.Variant.Id,
                        created.Product.Name,
                        created.Product.Category,
                        created.Product.HsnCode,
                        created.Product.GstRate,
                        created.Product.PurchasePrice,
                        created.Product.SellPrice,
                        created.Product.Mrp,
                        created.Product.ExchangePrice,
                        Barcode = created.Barcode?.Barcode
                    },
                    ct);
            }
        }

        await audit.WriteAsync(
            branchId,
            request.AuditAction,
            "PurchaseInvoice",
            invoice.Id.ToString(),
            new
            {
                invoice.SupplierId,
                invoice.SupplierInvoiceNo,
                invoice.FinancialYear,
                invoice.DocumentClassification,
                LineCount = invoice.Lines.Count,
                invoice.Subtotal,
                invoice.LineDiscountTotal,
                invoice.Freight,
                invoice.PurchaseDiscount,
                invoice.NonCreditableTax,
                invoice.OtherAdjustments,
                invoice.CreditableTaxTotal,
                invoice.NonCreditableTaxTotal,
                invoice.TotalTax,
                invoice.TotalLandedCost,
                invoice.TotalAmount,
                invoice.PrintedBillTotal,
                invoice.RoundOffVariance,
                invoice.AmountPaid,
                invoice.OutstandingAmount,
                invoice.PaymentMode,
                invoice.PaymentAccountId,
                invoice.SupplierPaymentApprovalRequestId,
                invoice.SourceExtractionDraftId,
                invoice.SourceAttachmentId,
                Lines = invoice.Lines.Select((l, idx) => new
                {
                    l.Id,
                    l.LineNumber,
                    l.ProductId,
                    l.ProductVariantId,
                    Qty = l.Qty,
                    EnteredQty = convertedLines[idx].EnteredQty,
                    EnteredUnit = convertedLines[idx].EnteredUnit,
                    l.PurchaseRate,
                    l.LineDiscount,
                    l.GstRate,
                    l.IsTaxCreditable,
                    l.TotalLandedCost,
                    l.RecognizedUnitCost,
                    NewAvgCost = avgCostByLineId[l.Id],
                    ImeiCount = imeiIdsByLineId[l.Id].Count
                }).ToList()
            },
            ct);

        if (matchedDuplicateInvoiceId.HasValue && duplicateOverrideUserId.HasValue)
        {
            await audit.WriteAsync(
                branchId,
                "purchase_invoice.duplicate_override",
                "PurchaseInvoice",
                invoice.Id.ToString(),
                new
                {
                    MatchedDuplicateInvoiceId = matchedDuplicateInvoiceId.Value,
                    invoice.SupplierId,
                    invoice.SupplierInvoiceNo,
                    invoice.NormalizedSupplierInvoiceNo,
                    invoice.FinancialYear,
                    OverrideByUserId = duplicateOverrideUserId.Value,
                    OverrideAt = duplicateOverrideAt,
                    OverrideReason = duplicateOverrideReason
                },
                ct);
        }

        if (approvedPaymentCheck is not null)
        {
            await audit.WriteAsync(
                branchId,
                "supplier_payment.threshold_approval_used",
                "PurchaseInvoice",
                invoice.Id.ToString(),
                ApprovalThresholdHelper.BuildApprovalAuditPayload(
                    "PurchaseInvoice",
                    invoice.Id,
                    invoice.AmountPaid,
                    approvedPaymentCheck),
                ct);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_supplier_transactions_approval_request_id"))
        {
            throw new DomainValidationException(
                "supplier_payment_approval_already_used",
                "This SupplierPaymentThreshold approval request has already been used.");
        }
        catch (DbUpdateException ex) when (IsImeiUniqueViolation(ex))
        {
            throw new DomainException(
                "imei_already_active",
                "One or more IMEIs submitted in this purchase invoice are already active in inventory.");
        }

        var dto = await LoadInvoiceDtoAsync(db, scope.TenantId, invoice, avgCostByLineId, imeiIdsByLineId, ct);
        return new PurchaseInvoicePostOutcome(invoice, dto);
    }

    internal static async Task<(Guid? MatchedDuplicateId, Guid? OverrideUserId, DateTimeOffset? OverrideAt, string? OverrideReason)>
        ResolveDuplicateHandlingAsync(
            IAppDbContext db,
            IAccessScope scope,
            Guid supplierId,
            string displayInvoiceNo,
            string normalizedInvoiceNo,
            string financialYear,
            string? overrideReasonInput,
            Guid? importBatchId,
            Guid? excludeInvoiceId,
            DateTimeOffset now,
            CancellationToken ct)
    {
        var query = db.Set<PurchaseInvoice>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(pi => pi.TenantId == scope.TenantId
                && pi.SupplierId == supplierId
                && pi.DocumentClassification == PurchaseDocumentClassification.Invoiced
                && pi.NormalizedSupplierInvoiceNo == normalizedInvoiceNo
                && pi.FinancialYear == financialYear);

        if (excludeInvoiceId.HasValue)
        {
            query = query.Where(pi => pi.Id != excludeInvoiceId.Value);
        }

        if (importBatchId.HasValue)
        {
            query = query.Where(pi => pi.ImportBatchId == null || pi.ImportBatchId != importBatchId.Value);
        }

        var existingDuplicateId = await query
            .Select(pi => (Guid?)pi.Id)
            .FirstOrDefaultAsync(ct);

        if (!existingDuplicateId.HasValue)
        {
            return (null, null, null, null);
        }

        var isLiveOwner = await IsLiveOwnerAsync(db, scope, ct);
        if (!isLiveOwner)
        {
            throw new DomainException(
                "duplicate_supplier_invoice",
                $"Supplier invoice '{displayInvoiceNo}' already exists for this supplier in financial year {financialYear}. Duplicate invoices are blocked for staff accounts.");
        }

        if (overrideReasonInput is null)
        {
            throw new DomainException(
                "duplicate_supplier_invoice",
                $"Supplier invoice '{displayInvoiceNo}' already exists for this supplier in financial year {financialYear}. Provide a duplicate override reason to proceed as owner.");
        }

        var validatedReason = PurchaseInvoice.ValidateReason(
            overrideReasonInput,
            "duplicate_override_reason_required",
            "invalid_duplicate_override_reason",
            "Duplicate override");

        return (existingDuplicateId.Value, scope.UserId, now, validatedReason);
    }

    internal static async Task<bool> IsLiveOwnerAsync(IAppDbContext db, IAccessScope scope, CancellationToken ct)
    {
        var access = await UserAccessLoader.LoadAsync(db, scope.UserId, scope.TenantId, ct);
        var hasLiveRoles = access.AllBranches || access.Permissions.Count > 0;
        return hasLiveRoles ? access.IsOwner : scope.IsOwner;
    }

    internal static async Task<PurchaseInvoiceDto> LoadInvoiceDtoAsync(
        IAppDbContext db,
        Guid tenantId,
        PurchaseInvoice invoice,
        IReadOnlyDictionary<Guid, decimal>? avgCostByLineId = null,
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>? imeiIdsByLineId = null,
        CancellationToken ct = default)
    {
        var lines = invoice.Lines.OrderBy(l => l.LineNumber).ToList();
        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var variantIds = lines.Where(l => l.ProductVariantId.HasValue).Select(l => l.ProductVariantId!.Value).Distinct().ToList();

        var productNames = productIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Product>()
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId && productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var variantNames = variantIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<ProductVariant>()
                .AsNoTracking()
                .Where(v => v.TenantId == tenantId && variantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        var branchStock = productIds.Count == 0
            ? new List<(Guid ProductId, Guid? ProductVariantId, decimal Qty, decimal Cost)>()
            : (await db.Set<BranchInventory>()
                .AsNoTracking()
                .Where(bi => bi.TenantId == tenantId && bi.BranchId == invoice.BranchId && productIds.Contains(bi.ProductId))
                .Select(bi => new { bi.ProductId, bi.ProductVariantId, bi.StockQty, bi.CostPrice })
                .ToListAsync(ct))
                .Select(x => (ProductId: x.ProductId, ProductVariantId: x.ProductVariantId, Qty: x.StockQty, Cost: x.CostPrice))
                .ToList();

        var stockLookup = branchStock.ToDictionary(
            x => (x.ProductId, x.ProductVariantId),
            x => (x.Qty, x.Cost));

        var lineDtos = lines.Select(l =>
        {
            stockLookup.TryGetValue((l.ProductId, l.ProductVariantId), out var stockInfo);
            var pooledCost = avgCostByLineId is not null && avgCostByLineId.TryGetValue(l.Id, out var c)
                ? c
                : stockInfo.Cost;
            var imeiIds = imeiIdsByLineId is not null && imeiIdsByLineId.TryGetValue(l.Id, out var ids)
                ? ids
                : null;
            productNames.TryGetValue(l.ProductId, out var productName);
            string? variantName = null;
            if (l.ProductVariantId.HasValue)
                variantNames.TryGetValue(l.ProductVariantId.Value, out variantName);

            return new PurchaseInvoiceLineDto(
                Id: l.Id,
                PurchaseInvoiceId: l.PurchaseInvoiceId,
                LineNumber: l.LineNumber,
                ProductId: l.ProductId,
                ProductName: productName,
                ProductVariantId: l.ProductVariantId,
                VariantName: variantName,
                Qty: l.Qty,
                PurchaseRate: l.PurchaseRate,
                LineDiscount: l.LineDiscount,
                LineSubtotal: l.LineSubtotal,
                HsnCode: l.HsnCode,
                GstRate: l.GstRate,
                IsTaxCreditable: l.IsTaxCreditable,
                Cgst: l.Cgst,
                Sgst: l.Sgst,
                Igst: l.Igst,
                CreditableTax: l.CreditableTax,
                LineNonCreditableTax: l.LineNonCreditableTax,
                AllocatedFreight: l.Freight,
                AllocatedPurchaseDiscount: l.PurchaseDiscount,
                AllocatedNonCreditableTax: l.AllocatedNonCreditableTax,
                AllocatedOtherAdjustments: l.OtherAdjustments,
                NonCreditableTax: l.NonCreditableTax,
                TotalLandedCost: l.TotalLandedCost,
                RecognizedUnitCost: l.RecognizedUnitCost,
                TotalAmount: l.TotalAmount,
                NewStockQty: stockInfo.Qty,
                PooledAverageCost: pooledCost,
                CreatedImeiIds: imeiIds);
        }).ToList();

        return new PurchaseInvoiceDto(
            Id: invoice.Id,
            BranchId: invoice.BranchId,
            SupplierId: invoice.SupplierId,
            SupplierName: invoice.SupplierName,
            SupplierPhone: invoice.SupplierPhone,
            SupplierAddress: invoice.SupplierAddress,
            SupplierGstin: invoice.SupplierGstin,
            SellerName: invoice.SellerName,
            SellerPhone: invoice.SellerPhone,
            SellerAddress: invoice.SellerAddress,
            SupplierInvoiceNo: invoice.SupplierInvoiceNo,
            FinancialYear: invoice.FinancialYear,
            PurchaseDate: invoice.PurchaseDate,
            DocumentClassification: invoice.DocumentClassification,
            PlaceOfSupplyStateCode: invoice.PlaceOfSupplyStateCode,
            IsInterState: invoice.IsInterState,
            ImportBatchId: invoice.ImportBatchId,
            Subtotal: invoice.Subtotal,
            LineDiscountTotal: invoice.LineDiscountTotal,
            Freight: invoice.Freight,
            PurchaseDiscount: invoice.PurchaseDiscount,
            NonCreditableTax: invoice.NonCreditableTax,
            OtherAdjustments: invoice.OtherAdjustments,
            CreditableTaxTotal: invoice.CreditableTaxTotal,
            LineNonCreditableTaxTotal: invoice.LineNonCreditableTaxTotal,
            NonCreditableTaxTotal: invoice.NonCreditableTaxTotal,
            TotalTax: invoice.TotalTax,
            TotalCgst: invoice.TotalCgst,
            TotalSgst: invoice.TotalSgst,
            TotalIgst: invoice.TotalIgst,
            TotalLandedCost: invoice.TotalLandedCost,
            TotalAmount: invoice.TotalAmount,
            PrintedBillTotal: invoice.PrintedBillTotal,
            RoundOffVariance: invoice.RoundOffVariance,
            AmountPaid: invoice.AmountPaid,
            OutstandingAmount: invoice.OutstandingAmount,
            PaymentMode: invoice.PaymentMode,
            PaymentAccountId: invoice.PaymentAccountId,
            SupplierPaymentApprovalRequestId: invoice.SupplierPaymentApprovalRequestId,
            ReclassifiedByUserId: invoice.ReclassifiedByUserId,
            ReclassifiedAt: invoice.ReclassifiedAt,
            ReclassificationReason: invoice.ReclassificationReason,
            DuplicateOverrideByUserId: invoice.DuplicateOverrideByUserId,
            DuplicateOverrideAt: invoice.DuplicateOverrideAt,
            DuplicateOverrideReason: invoice.DuplicateOverrideReason,
            CreatedBy: invoice.CreatedBy,
            CreatedAt: invoice.CreatedAt,
            RowVersion: invoice.RowVersion,
            Lines: lineDtos,
            SourceExtractionDraftId: invoice.SourceExtractionDraftId,
            SourceAttachmentId: invoice.SourceAttachmentId);
    }

    private static bool IsConstraintViolation(DbUpdateException ex, string expectedSqlState, Func<string, bool> constraintMatches)
    {
        var current = ex.InnerException;
        while (current is not null)
        {
            if (current is DbException dbEx && string.Equals(dbEx.SqlState, expectedSqlState, StringComparison.Ordinal))
            {
                var constraintName = current.GetType().GetProperty("ConstraintName")?.GetValue(current) as string;
                if (!string.IsNullOrEmpty(constraintName) && constraintMatches(constraintName))
                    return true;
            }

            current = current.InnerException;
        }

        return false;
    }

    private static bool IsImeiUniqueViolation(DbUpdateException ex)
        => IsConstraintViolation(
            ex,
            "23505",
            name => string.Equals(name, "ux_imei_active", StringComparison.OrdinalIgnoreCase));

    private static bool IsBarcodeUniqueViolation(DbUpdateException ex)
        => IsConstraintViolation(
            ex,
            "23505",
            name => name.Contains("product_barcodes", StringComparison.OrdinalIgnoreCase));

    private static bool IsForeignKeyViolation(DbUpdateException ex)
        => IsConstraintViolation(
            ex,
            "23503",
            name => string.Equals(name, "FK_purchase_invoices_suppliers_supplier_id", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(name, "fk_purchases_supplier", StringComparison.OrdinalIgnoreCase));
}
