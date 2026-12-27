using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Suppliers;

namespace Muhaasib.Application.Purchasing.StockIn;

public class StockInHandler : IRequestHandler<StockInCommand, StockInResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ISupplierLedgerService _supplierLedger;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;
    private readonly IBusinessClock _clock;

    public StockInHandler(IAppDbContext db, IAccessScope scope, IBranchContext branchContext,
        IInventoryStockService stockService, ISupplierLedgerService supplierLedger, IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null, IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _supplierLedger = supplierLedger;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<StockInResult> Handle(StockInCommand request, CancellationToken ct)
    {
        if (request.SourceExtractionDraftId.HasValue)
        {
            throw new Muhaasib.Domain.Exceptions.DomainValidationException(
                "extraction_draft_direct_post_forbidden",
                "AI-extracted drafts cannot be posted directly. Review and confirm them via /api/purchases/extraction-drafts/{id}/confirm.");
        }

        var outcome = await PurchaseInvoicePostingService.PostAsync(
            _db,
            _scope,
            _branchContext,
            _stockService,
            _supplierLedger,
            _audit,
            _clock,
            _clientContext,
            _operationContext,
            new PurchaseInvoicePostRequest(
                PurchaseDate: request.PurchaseDate,
                Lines: new[]
                {
                    new PurchaseInvoiceLineInput(
                        ProductId: request.ProductId,
                        Qty: request.Qty,
                        PurchaseRate: request.PurchaseRate,
                        ProductVariantId: request.ProductVariantId,
                        LineDiscount: 0m,
                        HsnCode: null,
                        GstRate: 0m,
                        IsTaxCreditable: true,
                        Imeis: request.Imeis,
                        Unit: request.Unit)
                },
                SupplierId: request.SupplierId,
                SupplierName: request.SupplierName,
                SupplierPhone: request.SupplierPhone,
                SupplierAddress: request.SupplierAddress,
                SupplierInvoiceNo: request.SupplierInvoiceNo,
                DocumentClassification: request.DocumentClassification,
                Freight: request.Freight,
                PurchaseDiscount: request.PurchaseDiscount,
                NonCreditableTax: request.NonCreditableTax,
                OtherAdjustments: request.OtherAdjustments,
                AmountPaid: request.AmountPaid,
                PaymentMode: request.PaymentMode,
                PaymentAccountId: request.PaymentAccountId,
                SupplierPaymentApprovalRequestId: request.SupplierPaymentApprovalRequestId,
                MirrorSingleLinePaymentTerms: true,
                AuditAction: "purchase.stock_in"),
            ct);

        var line = outcome.Dto.Lines[0];
        return new StockInResult(
            PurchaseId: line.Id,
            NewStockQty: line.NewStockQty,
            CreatedImeiIds: line.CreatedImeiIds ?? Array.Empty<Guid>(),
            PooledAverageCost: line.PooledAverageCost,
            RecognizedUnitCost: line.RecognizedUnitCost,
            TotalAmount: outcome.Invoice.TotalAmount,
            AmountPaid: outcome.Invoice.AmountPaid,
            OutstandingAmount: outcome.Invoice.OutstandingAmount,
            PaymentMode: outcome.Invoice.PaymentMode,
            PaymentAccountId: outcome.Invoice.PaymentAccountId,
            DocumentClassification: outcome.Invoice.DocumentClassification,
            SupplierPaymentApprovalRequestId: outcome.Invoice.SupplierPaymentApprovalRequestId);
    }
}
