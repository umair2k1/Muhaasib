using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tax;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.CreditNotes;

public sealed class CreateCreditNoteHandler : IRequestHandler<CreateCreditNoteCommand, CreditNoteDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateCreditNoteHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        ICustomerLedgerService ledgerService,
        IInvoiceSequenceAllocator sequenceAllocator,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _ledgerService = ledgerService;
        _sequenceAllocator = sequenceAllocator;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<CreditNoteDetailDto> Handle(CreateCreditNoteCommand request, CancellationToken ct)
    {
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        CreditNote creditNote;
        if (!request.IsNoBillReturn)
        {
            creditNote = await LinkedSaleRefundExecutor.ExecuteAsync(
                _db,
                _stockService,
                _ledgerService,
                _sequenceAllocator,
                _audit,
                _clock,
                _scope,
                request.OriginalSaleId!.Value,
                request.SaleItemIds,
                request.DamagedSaleItemIds,
                request.ReturnBranchId,
                request.RefundAmount,
                request.Reason,
                deviceId,
                operationId,
                ct);
        }
        else
        {
            creditNote = await HandleNoBillReturnAsync(request, deviceId, operationId, ct);
        }

        await _db.SaveChangesAsync(ct);
        return MapToDetailDto(creditNote);
    }

    private async Task<CreditNote> HandleNoBillReturnAsync(
        CreateCreditNoteCommand request,
        string? deviceId,
        string? operationId,
        CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Branch context is required for a no-bill return.");
        var stockBranchId = request.ReturnBranchId ?? branchId;
        var branch = await _db.Set<Branch>().AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("branch_not_found", "Branch not found.");

        await LocationTypeResolver.EnsureInventoryReturnLocationAsync(_db, _scope.TenantId, stockBranchId, ct);

        var businessDate = _clock.BusinessDate;
        var now = _clock.UtcNow;
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, businessDate, ct);

        var approvalId = request.NoBillApprovalRequestId
            ?? throw new DomainValidationException("no_bill_return_approval_required", "Owner approval is required for a return without an original bill.");

        await _db.ExecuteRawSqlAsync(
            "SELECT 1 FROM public.approval_requests WHERE tenant_id = {0} AND id = {1} FOR UPDATE",
            new object[] { _scope.TenantId, approvalId },
            ct);

        var approval = await _db.Set<ApprovalRequest>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == approvalId, ct);

        if (approval is null
            || approval.OperationType != ApprovalOperationTypes.NoBillReturn
            || approval.Decision != ApprovalDecision.Approved
            || !approval.ApproverUserId.HasValue
            || approval.ApproverUserId.Value == approval.RequesterUserId
            || !await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, approval.ApproverUserId.Value, ct))
        {
            throw new DomainValidationException(
                "no_bill_return_approval_required",
                "A valid owner-approved NoBillReturn request (non-self-approved) is required.");
        }

        if (approval.BranchId.HasValue && approval.BranchId.Value != branchId)
        {
            throw new DomainValidationException(
                "no_bill_return_approval_required",
                "The NoBillReturn approval request belongs to a different branch.");
        }

        var callerIsOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
        if (!callerIsOwner && approval.RequesterUserId != _scope.UserId)
        {
            throw new DomainValidationException(
                "no_bill_return_approval_required",
                "The NoBillReturn approval request does not belong to the current user.");
        }

        var alreadyUsed = await _db.Set<CreditNote>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(cn => cn.TenantId == _scope.TenantId && cn.NoBillApprovalRequestId == approval.Id, ct);
        if (alreadyUsed)
        {
            throw new DomainValidationException(
                "no_bill_return_approval_already_used",
                "This NoBillReturn approval request has already been consumed by another credit note.");
        }

        string? customerName = request.CustomerName;
        string? customerGstin = request.CustomerGstin;
        Customer? customer = null;
        if (request.CustomerId.HasValue)
        {
            await _db.ExecuteRawSqlAsync(
                "SELECT 1 FROM public.customers WHERE tenant_id = {0} AND id = {1} FOR UPDATE",
                new object[] { _scope.TenantId, request.CustomerId.Value },
                ct);
            customer = await _db.Set<Customer>()
                .FirstOrDefaultAsync(c => c.Id == request.CustomerId.Value && c.TenantId == _scope.TenantId, ct)
                ?? throw new DomainValidationException("customer_not_found", $"Customer '{request.CustomerId.Value}' not found.");
            customerName = customer.Name;
            customerGstin = customer.Gstin;
        }

        var (placeOfSupplyStateCode, isInterState) = GstSupplyContext.Resolve(
            branch.Gstin,
            customerGstin,
            request.PlaceOfSupplyStateCode);

        var lines = request.NoBillLines ?? Array.Empty<NoBillReturnLineInput>();
        if (lines.Count == 0)
        {
            throw new DomainValidationException("no_lines_to_refund", "At least one return line is required.");
        }

        var computedLines = new List<(NoBillReturnLineInput Input, string Name, string Category, string? Hsn, decimal GstRate, LineTax Tax, decimal LineTotal, decimal? PurchasePrice)>();
        foreach (var line in lines)
        {
            Product? product = null;
            if (line.ProductId.HasValue)
            {
                product = await _db.Set<Product>().AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == line.ProductId.Value && p.TenantId == _scope.TenantId, ct)
                    ?? throw new DomainValidationException("product_not_found", $"Product '{line.ProductId.Value}' not found.");

                ProductVariant? variant = null;
                if (line.ProductVariantId.HasValue)
                {
                    variant = await _db.Set<ProductVariant>().AsNoTracking()
                        .FirstOrDefaultAsync(v => v.Id == line.ProductVariantId.Value
                                    && v.ProductId == line.ProductId.Value
                                    && v.TenantId == _scope.TenantId, ct);
                    if (variant is null)
                    {
                        throw new DomainValidationException(
                            "variant_not_found",
                            $"Product variant '{line.ProductVariantId.Value}' was not found for product '{line.ProductId.Value}'.");
                    }
                }

                var effectiveUom = product.ResolveEffectiveUom(variant);
                QuantityRules.ConvertToBase(line.Qty, null, effectiveUom, allowZero: false, fieldName: "Return quantity");
            }
            else if (line.ProductVariantId.HasValue)
            {
                throw new DomainValidationException(
                    "product_not_found",
                    "ProductId is required when ProductVariantId is specified.");
            }

            var lineTotal = Money.Round2(line.Qty * line.UnitPrice);
            var effectiveRate = product is not null
                ? (product.IsTaxable ? product.GstRate : 0m)
                : line.GstRate;
            var tax = effectiveRate > 0m
                ? TaxEngine.StandardGst(lineTotal, effectiveRate, isInterState)
                : TaxEngine.Exempt(lineTotal);

            computedLines.Add((
                line,
                string.IsNullOrWhiteSpace(line.ItemName) ? (product?.Name ?? "Returned Item") : line.ItemName.Trim(),
                string.IsNullOrWhiteSpace(line.Category) ? (product?.Category ?? "General") : line.Category.Trim(),
                string.IsNullOrWhiteSpace(line.HsnCode) ? product?.HsnCode : line.HsnCode.Trim(),
                effectiveRate,
                tax,
                lineTotal,
                product?.PurchasePrice));
        }

        var totalTaxable = Money.Round2(computedLines.Sum(l => l.Tax.Taxable));
        var totalCgst = Money.Round2(computedLines.Sum(l => l.Tax.Cgst));
        var totalSgst = Money.Round2(computedLines.Sum(l => l.Tax.Sgst));
        var totalIgst = Money.Round2(computedLines.Sum(l => l.Tax.Igst));
        var grandTotal = Money.Round2(computedLines.Sum(l => l.LineTotal));

        if (!approval.RequestedValue.HasValue || grandTotal > approval.RequestedValue.Value)
        {
            throw new DomainValidationException(
                "no_bill_return_approval_required",
                $"No-bill return total ({grandTotal:F2}) exceeds the owner-approved amount ({approval.RequestedValue?.ToString("F2") ?? "unspecified"}).");
        }

        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        var seriesKey = InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.CreditNote, fyLabel);
        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, seriesKey, ct);
        var creditNoteNumber = InvoiceNumberFormatter.FormatDocumentNumber(
            branch.Code, DocumentSeriesCodes.CreditNote, fyLabel, seq);

        var creditNote = CreditNote.Create(
            _scope.TenantId,
            branchId,
            creditNoteNumber,
            businessDate,
            originalSaleId: null,
            originalInvoiceNumber: null,
            saleExchangeId: null,
            customerId: request.CustomerId,
            customerName: customerName,
            customerGstin: customerGstin,
            placeOfSupplyStateCode: placeOfSupplyStateCode,
            isInterState: isInterState,
            isNoBillReturn: true,
            noBillApprovalRequestId: approval.Id,
            evidenceNotes: request.EvidenceNotes,
            reason: request.Reason,
            totalTaxable: totalTaxable,
            totalCgst: totalCgst,
            totalSgst: totalSgst,
            totalIgst: totalIgst,
            grandTotal: grandTotal,
            createdBy: _scope.UserId,
            createdAt: now,
            deviceId: deviceId,
            operationId: operationId);

        await _db.Set<CreditNote>().AddAsync(creditNote, ct);

        foreach (var entry in computedLines)
        {
            var cnItem = CreditNoteItem.Create(
                _scope.TenantId,
                creditNote.Id,
                originalSaleItemId: null,
                entry.Input.ProductId,
                entry.Input.ProductVariantId,
                entry.Name,
                entry.Category,
                entry.Hsn,
                entry.GstRate,
                entry.Input.Qty,
                entry.Input.UnitPrice,
                entry.Tax.Taxable,
                entry.Tax.Cgst,
                entry.Tax.Sgst,
                entry.Tax.Igst,
                entry.LineTotal,
                entry.Input.IsDamaged,
                entry.Input.Imei);
            creditNote.AddItem(cnItem);
            await _db.Set<CreditNoteItem>().AddAsync(cnItem, ct);

            if (entry.Input.ProductId.HasValue)
            {
                var prodId = entry.Input.ProductId.Value;
                var pooledCost = await _stockService.GetPooledAverageCostAsync(
                    prodId, entry.Input.ProductVariantId, ct, stockBranchId);
                decimal? seedCost = pooledCost > 0m ? pooledCost : (entry.PurchasePrice is > 0m ? entry.PurchasePrice.Value : null);

                if (entry.Input.IsDamaged)
                {
                    await _stockService.IncreaseDamagedStockAsync(
                        stockBranchId, prodId, entry.Input.Qty, seedCost,
                        "CreditNote", creditNote.Id.ToString(), ct,
                        entry.Input.ProductVariantId, MovementType.SaleRefundDamaged);
                    await _stockService.AdjustCostPoolQuantityOnlyAsync(
                        prodId, entry.Input.ProductVariantId, entry.Input.Qty, ct);
                }
                else
                {
                    await _stockService.IncreaseStockAsync(
                        stockBranchId, prodId, entry.Input.Qty, seedCost,
                        MovementType.SaleRefund, "CreditNote", creditNote.Id.ToString(), ct,
                        entry.Input.ProductVariantId);
                }
            }
        }

        if (customer is not null)
        {
            var ledgerCredit = CustomerLedgerEntry.CreateCredit(
                _scope.TenantId,
                customer.Id,
                saleId: null,
                CustomerLedgerEntryType.Refund,
                grandTotal,
                branchId,
                businessDate,
                creditNote.Id.ToString(),
                now);
            await _db.Set<CustomerLedgerEntry>().AddAsync(ledgerCredit, ct);
            customer.SubtractFromTotalPurchases(grandTotal);
        }

        await _audit.WriteAsync(
            branchId,
            "credit_note.no_bill_created",
            "CreditNote",
            creditNote.Id.ToString(),
            new
            {
                creditNote.CreditNoteNumber,
                creditNote.NoBillApprovalRequestId,
                creditNote.EvidenceNotes,
                creditNote.GrandTotal,
                creditNote.Reason,
                ReturnBranchId = stockBranchId
            },
            ct);

        return creditNote;
    }

    internal static CreditNoteDetailDto MapToDetailDto(CreditNote cn) => new(
        cn.Id,
        cn.BranchId,
        cn.CreditNoteNumber,
        cn.CreditNoteDate,
        cn.OriginalSaleId,
        cn.OriginalInvoiceNumber,
        cn.SaleExchangeId,
        cn.CustomerId,
        cn.CustomerName,
        cn.CustomerGstin,
        cn.PlaceOfSupplyStateCode,
        cn.IsInterState,
        cn.IsNoBillReturn,
        cn.NoBillApprovalRequestId,
        cn.EvidenceNotes,
        cn.Reason,
        cn.TotalTaxable,
        cn.TotalCgst,
        cn.TotalSgst,
        cn.TotalIgst,
        cn.GrandTotal,
        cn.CreatedBy,
        cn.CreatedAt,
        cn.DeviceId,
        cn.OperationId,
        cn.Items.Select(i => new CreditNoteItemDto(
            i.Id,
            i.OriginalSaleItemId,
            i.ProductId,
            i.ProductVariantId,
            i.ItemName,
            i.Category,
            i.HsnSnapshot,
            i.GstRate,
            i.Qty,
            i.UnitPrice,
            i.Taxable,
            i.Cgst,
            i.Sgst,
            i.Igst,
            i.LineTotal,
            i.IsDamaged,
            i.Imei)).ToList());
}
