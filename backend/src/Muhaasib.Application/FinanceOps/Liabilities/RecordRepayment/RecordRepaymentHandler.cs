using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.Liabilities.RecordRepayment;

public class RecordRepaymentHandler : IRequestHandler<RecordRepaymentCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly ILiabilityBalanceService _balanceService;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordRepaymentHandler(
        IAppDbContext db,
        IAccessScope scope,
        ILiabilityBalanceService balanceService,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _balanceService = balanceService;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<Guid> Handle(RecordRepaymentCommand request, CancellationToken ct)
    {
        var liability = await _db.Set<Liability>().FirstOrDefaultAsync(l => l.Id == request.LiabilityId, ct);
        if (liability == null)
        {
            throw new DomainException("liability_not_found", $"Liability '{request.LiabilityId}' was not found.");
        }

        var currentBalance = await _balanceService.GetCurrentBalanceAsync(request.LiabilityId, ct);
        if (request.Amount > currentBalance)
        {
            throw new DomainValidationException(
                "repayment_exceeds_balance",
                $"Repayment amount {request.Amount} exceeds current balance {currentBalance}.");
        }

        var paymentAccount = await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, request.PaymentMode, null, ct);
        if (paymentAccount?.BranchId is Guid accountBranchId)
        {
            await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(
                _db, _scope.TenantId, accountBranchId, request.PaymentDate, ct);
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        var payment = LiabilityPayment.Create(
            _scope.TenantId,
            request.LiabilityId,
            request.Amount,
            request.PaymentMode,
            request.PaymentDate,
            request.Notes,
            deviceId: deviceId,
            operationId: operationId,
            paymentAccountId: request.PaymentAccountId);

        await _db.Set<LiabilityPayment>().AddAsync(payment, ct);
        await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
            _db, _scope.TenantId, payment.PaymentAccountId, paymentAccount?.BranchId,
            isInflow: false, payment.Amount, payment.PaymentDate,
            "LiabilityPayment", payment.Id.ToString(), payment.Notes ?? liability.Title,
            _scope.UserId, deviceId, operationId, payment.CreatedAt, ct);
        await _db.SaveChangesAsync(ct);

        return payment.Id;
    }
}
