using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.CreditNotes;

namespace Muhaasib.Application.Sales.RefundSale;

public class RefundSaleHandler : IRequestHandler<RefundSaleCommand>
{
    private readonly IAppDbContext _db;
    private readonly IInventoryStockService _stockService;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IAccessScope? _scope;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RefundSaleHandler(
        IAppDbContext db,
        IInventoryStockService stockService,
        ICustomerLedgerService ledgerService,
        IInvoiceSequenceAllocator sequenceAllocator,
        IAuditWriter audit,
        IBusinessClock clock,
        IAccessScope? scope = null,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _stockService = stockService;
        _ledgerService = ledgerService;
        _sequenceAllocator = sequenceAllocator;
        _audit = audit;
        _clock = clock;
        _scope = scope;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task Handle(RefundSaleCommand request, CancellationToken ct)
    {
        var deviceId = _scope is not null ? RequestAttribution.ResolveDeviceId(_scope, _clientContext) : null;
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        await LinkedSaleRefundExecutor.ExecuteAsync(
            _db,
            _stockService,
            _ledgerService,
            _sequenceAllocator,
            _audit,
            _clock,
            _scope,
            request.SaleId,
            request.SaleItemIds,
            request.DamagedSaleItemIds,
            request.ReturnBranchId,
            request.RefundAmount,
            request.Reason,
            deviceId,
            operationId,
            ct);

        await _db.SaveChangesAsync(ct);
    }
}
