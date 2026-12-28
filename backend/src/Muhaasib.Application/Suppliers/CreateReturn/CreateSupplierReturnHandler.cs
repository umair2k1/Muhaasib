using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tax;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Suppliers.CreateReturn;

public class CreateSupplierReturnHandler : IRequestHandler<CreateSupplierReturnCommand, CreateSupplierReturnResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ISupplierLedgerService _supplierLedger;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock? _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateSupplierReturnHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        ISupplierLedgerService supplierLedger,
        IInvoiceSequenceAllocator sequenceAllocator,
        IAuditWriter audit,
        IBusinessClock? clock = null,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _supplierLedger = supplierLedger;
        _sequenceAllocator = sequenceAllocator;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<CreateSupplierReturnResult> Handle(CreateSupplierReturnCommand request, CancellationToken ct)
    {
        if (!_branchContext.HasBranchContext || !_branchContext.CurrentBranchId.HasValue)
            throw new DomainException("branch_context_required", "This operation requires branch context.");

        var branchId = _branchContext.CurrentBranchId.Value;
        var branch = await _db.Set<Branch>().FirstOrDefaultAsync(b => b.Id == branchId, ct)
            ?? throw new DomainException("branch_not_found", "Branch not found.");

        var supplier = await _db.Set<Supplier>().FirstOrDefaultAsync(s => s.Id == request.SupplierId, ct)
            ?? throw new DomainValidationException("supplier_not_found", "Supplier not found.");

        string? supplierInvoiceNumber = null;
        if (request.PurchaseId.HasValue)
        {
            var purchase = await _db.Set<Purchase>().AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.PurchaseId.Value
                                       && p.TenantId == _scope.TenantId
                                       && p.SupplierId == request.SupplierId
                                       && p.BranchId == branchId, ct)
                ?? throw new DomainValidationException("purchase_not_found", $"Purchase '{request.PurchaseId.Value}' not found for this supplier and branch.");
            supplierInvoiceNumber = purchase.SupplierInvoiceNo;
        }

        var supplierGstin = string.IsNullOrWhiteSpace(request.SupplierGstin)
            ? supplier.Gstin
            : request.SupplierGstin.Trim().ToUpperInvariant();
        var (placeOfSupply, isInterState) = GstSupplyContext.Resolve(
            branch.Gstin, supplierGstin, request.PlaceOfSupplyStateCode);

        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId,
            $"RETURN-{request.ReturnDate:yyyyMMdd}", ct);
        var returnNumber = SupplierReturnNumberFormatter.Format(branch.Code, request.ReturnDate, seq);

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var now = _clock?.UtcNow ?? TimeProvider.System.GetUtcNow();

        var supplierReturn = SupplierReturn.Create(_scope.TenantId, branchId, returnNumber,
            request.ReturnDate, request.SupplierId, supplier.Phone, supplier.Address,
            request.SettlementType, request.Reason, request.Notes, _scope.UserId,
            createdAt: now, deviceId: deviceId, operationId: operationId);

        // Preliminary flush so supplierReturn.Id is persisted and available as refId for stock service
        await _db.Set<SupplierReturn>().AddAsync(supplierReturn, ct);
        await _db.SaveChangesAsync(ct);

        decimal totalAmount = 0m;
        decimal totalQty = 0m;
        var debitLines = new List<(SupplierReturnItem Item, string? Hsn, decimal GstRate, LineTax Tax)>();

        foreach (var line in request.Lines)
        {
            Product? product = null;
            var effectiveQty = line.Qty;
            if (line.ProductId is not null)
            {
                product = await _db.Set<Product>().AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == line.ProductId.Value && p.TenantId == _scope.TenantId, ct);

                var converted = await UomResolutionHelper.ConvertToBaseAsync(
                    _db, _scope.TenantId, line.ProductId.Value, line.ProductVariantId,
                    line.Qty, line.Unit, allowZero: false, fieldName: "Return quantity", ct: ct);
                effectiveQty = converted.BaseQty;

                await _stockService.ReserveAndDecrementStockAsync(branchId, line.ProductId.Value, effectiveQty,
                    MovementType.SupplierReturn, "SupplierReturn", supplierReturn.Id.ToString(), ct,
                    productVariantId: line.ProductVariantId);
            }
            else
            {
                QuantityRules.EnsurePositive(effectiveQty, "Return quantity");
            }

            var lineTotal = Money.Round2(effectiveQty * line.ReturnRate);
            var item = SupplierReturnItem.Create(_scope.TenantId, supplierReturn.Id, line.ProductId,
                line.ItemName, effectiveQty, line.PurchasePrice, line.ReturnRate, lineTotal, line.ImeiNumbers);
            supplierReturn.AddItem(item);
            await _db.Set<SupplierReturnItem>().AddAsync(item, ct);

            var hsn = string.IsNullOrWhiteSpace(line.HsnCode) ? product?.HsnCode : line.HsnCode.Trim();
            var gstRate = product is not null
                ? (product.IsTaxable ? (line.GstRate ?? product.GstRate) : 0m)
                : (line.GstRate ?? 0m);
            var tax = gstRate > 0m
                ? TaxEngine.StandardGst(lineTotal, gstRate, isInterState)
                : TaxEngine.Exempt(lineTotal);
            debitLines.Add((item, hsn, gstRate, tax));

            totalAmount += lineTotal;
            totalQty += effectiveQty;

            if (line.ImeiNumbers is { Length: > 0 })
            {
                if (!QuantityRules.IsInteger(effectiveQty) || line.ImeiNumbers.Length != (int)effectiveQty)
                {
                    throw new DomainValidationException(
                        "imei_count_mismatch",
                        $"The number of IMEIs ({line.ImeiNumbers.Length}) must exactly match the return quantity ({QuantityRules.Format(effectiveQty)}).");
                }

                var seenImeis = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var rawImei in line.ImeiNumbers)
                {
                    var imeiStr = rawImei?.Trim() ?? string.Empty;
                    if (imeiStr.Length == 0)
                    {
                        throw new DomainValidationException("invalid_imei", "IMEI cannot be empty.");
                    }

                    if (!seenImeis.Add(imeiStr))
                    {
                        throw new DomainValidationException("duplicate_imei", $"Duplicate IMEI '{imeiStr}' in supplier return line.");
                    }

                    var imeiRow = await _db.Set<InventoryImei>()
                        .FirstOrDefaultAsync(i => i.TenantId == _scope.TenantId && i.BranchId == branchId && i.Imei == imeiStr, ct)
                        ?? throw new DomainValidationException("imei_not_found", $"IMEI {imeiStr} not found at this branch.");

                    if (!line.ProductId.HasValue || imeiRow.ProductId != line.ProductId.Value)
                    {
                        throw new DomainValidationException(
                            "imei_product_mismatch",
                            $"IMEI {imeiStr} does not belong to product '{line.ItemName}'.");
                    }

                    imeiRow.MarkReturnedToSupplier(supplierReturn.Id);
                }
            }
        }

        supplierReturn.SetTotals(totalQty, totalAmount);

        DebitNote? debitNote = null;
        if (totalAmount > 0m && totalQty > 0)
        {
            var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(request.ReturnDate);
            var dnSeriesKey = InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.DebitNote, fyLabel);
            var dnSeq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, dnSeriesKey, ct);
            var debitNoteNumber = InvoiceNumberFormatter.FormatDocumentNumber(
                branch.Code, DocumentSeriesCodes.DebitNote, fyLabel, dnSeq);

            var totalTaxable = Money.Round2(debitLines.Sum(l => l.Tax.Taxable));
            var totalCgst = Money.Round2(debitLines.Sum(l => l.Tax.Cgst));
            var totalSgst = Money.Round2(debitLines.Sum(l => l.Tax.Sgst));
            var totalIgst = Money.Round2(debitLines.Sum(l => l.Tax.Igst));

            debitNote = DebitNote.Create(
                _scope.TenantId,
                branchId,
                debitNoteNumber,
                request.ReturnDate,
                supplierReturn.Id,
                request.PurchaseId,
                supplierInvoiceNumber,
                supplier.Id,
                supplier.Name,
                supplierGstin,
                supplier.Phone,
                supplier.Address,
                placeOfSupply,
                isInterState,
                request.SettlementType,
                request.Reason,
                request.Notes,
                totalQty,
                totalTaxable,
                totalCgst,
                totalSgst,
                totalIgst,
                totalAmount,
                _scope.UserId,
                now,
                deviceId,
                operationId);

            await _db.Set<DebitNote>().AddAsync(debitNote, ct);

            foreach (var entry in debitLines)
            {
                var dnItem = DebitNoteItem.Create(
                    _scope.TenantId,
                    debitNote.Id,
                    entry.Item.Id,
                    entry.Item.ProductId,
                    entry.Item.ItemName,
                    entry.Hsn,
                    entry.GstRate,
                    entry.Item.Qty,
                    entry.Item.ReturnRate,
                    entry.Tax.Taxable,
                    entry.Tax.Cgst,
                    entry.Tax.Sgst,
                    entry.Tax.Igst,
                    entry.Item.LineTotal,
                    entry.Item.ImeiNumbers);
                debitNote.AddItem(dnItem);
                await _db.Set<DebitNoteItem>().AddAsync(dnItem, ct);
            }
        }

        // Ledger posting by settlement type (Plan §10.4):
        switch (request.SettlementType)
        {
            case SettlementType.PayableDeduction:
                await _supplierLedger.RecordReturnCreditAsync(request.SupplierId, totalAmount, branchId, request.ReturnDate, supplierReturn.Id.ToString(), ct);
                break;
            case SettlementType.CashRefund:
                break;
            case SettlementType.PendingCredit:
                await _supplierLedger.RecordReturnCreditAsync(request.SupplierId, totalAmount, branchId, request.ReturnDate, supplierReturn.Id.ToString(), ct);
                break;
            default:
                throw new DomainValidationException("invalid_settlement_type", $"Unknown settlement type '{request.SettlementType}'.");
        }

        await _audit.WriteAsync(branchId, "supplier_return.created", "SupplierReturn", supplierReturn.Id.ToString(),
            new { returnNumber, totalAmount, request.SettlementType, debitNoteId = debitNote?.Id, debitNoteNumber = debitNote?.DebitNoteNumber }, ct);

        await _db.SaveChangesAsync(ct);

        return new CreateSupplierReturnResult(supplierReturn.Id, returnNumber, totalAmount, debitNote?.Id, debitNote?.DebitNoteNumber);
    }
}
