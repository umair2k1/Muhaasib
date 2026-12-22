using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Application.Savings;

public record RecordSavingsDepositCommand(
    Guid CustomerId,
    decimal Amount,
    string PaymentMode,
    DateOnly? EntryDate = null,
    Guid? BranchId = null,
    Guid? PaymentAccountId = null,
    string? Reference = null,
    string? Notes = null)
    : IRequest<SavingsTransactionResult>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.deposit";
    public bool IdempotencyRequired { get; init; } = true;
}

public class RecordSavingsDepositValidator : AbstractValidator<RecordSavingsDepositCommand>
{
    public RecordSavingsDepositValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("Amount must be positive with at most 2 decimal places.");
        RuleFor(x => x.PaymentMode).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Reference).MaximumLength(SavingsLimits.MaxReferenceLength).When(x => x.Reference is not null);
        RuleFor(x => x.Notes).MaximumLength(SavingsLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class RecordSavingsDepositHandler : IRequestHandler<RecordSavingsDepositCommand, SavingsTransactionResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext? _operationContext;
    private readonly IAuditWriter _audit;

    public RecordSavingsDepositHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
        _audit = audit;
    }

    public async Task<SavingsTransactionResult> Handle(RecordSavingsDepositCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Branch context is required for a savings deposit.");
        var deviceId = SavingsHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;
        var mode = SavingsPaymentMode.Normalize(request.PaymentMode);

        await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.CustomerId, ct);
        await SavingsHelper.LoadBranchOrThrowAsync(
            _db, _scope.TenantId, branchId, requireActive: true,
            requireCashBalance: mode == SavingsPaymentMode.Cash, ct);

        var now = _clock.UtcNow;
        var entryDate = request.EntryDate ?? _clock.BusinessDate;
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, entryDate, ct);
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, mode, branchId, ct);

        var account = await SavingsHelper.GetOrCreateActiveAccountAsync(
            _db, _scope.TenantId, request.CustomerId, _scope.UserId, deviceId, now, ct);

        var entry = CustomerSavingsLedgerEntry.CreateDeposit(
            _scope.TenantId, account.Id, request.CustomerId, branchId,
            request.Amount, entryDate, mode, request.PaymentAccountId,
            request.Reference, request.Notes, _scope.UserId, deviceId, operationId, now);

        account.Touch(now);
        await _db.Set<CustomerSavingsLedgerEntry>().AddAsync(entry, ct);
        await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
            _db, _scope.TenantId, entry.PaymentAccountId, branchId,
            isInflow: true, entry.Credit, entryDate,
            "SavingsDeposit", entry.Id.ToString(), entry.Notes ?? entry.Reference,
            _scope.UserId, deviceId, operationId, now, ct);

        await _audit.WriteAsync(
            branchId,
            "savings.deposit_recorded",
            "CustomerSavingsLedgerEntry",
            entry.Id.ToString(),
            new
            {
                accountId = account.Id,
                customerId = request.CustomerId,
                amount = entry.Credit,
                paymentMode = entry.PaymentMode,
                entryDate,
                reference = entry.Reference,
                classification = "CustomerSavingsLiability"
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var accountDto = await SavingsHelper.MapAccountDtoAsync(_db, _scope.TenantId, account, ct);
        var entryDtos = await SavingsHelper.MapLedgerDtosAsync(_db, _scope.TenantId, new[] { entry }, includeRunningBalance: false, ct);
        return new SavingsTransactionResult(accountDto, entryDtos);
    }
}
