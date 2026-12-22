using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Application.Savings;

public record RecordSavingsBonusCommand(
    Guid CustomerId,
    decimal Amount,
    DateOnly? EntryDate = null,
    Guid? BranchId = null,
    string? Reference = null,
    string? Notes = null)
    : IRequest<SavingsTransactionResult>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.bonus";
    public bool IdempotencyRequired { get; init; } = true;
}

public class RecordSavingsBonusValidator : AbstractValidator<RecordSavingsBonusCommand>
{
    public RecordSavingsBonusValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("Amount must be positive with at most 2 decimal places.");
        RuleFor(x => x.Reference).MaximumLength(SavingsLimits.MaxReferenceLength).When(x => x.Reference is not null);
        RuleFor(x => x.Notes).MaximumLength(SavingsLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class RecordSavingsBonusHandler : IRequestHandler<RecordSavingsBonusCommand, SavingsTransactionResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext? _operationContext;
    private readonly IAuditWriter _audit;

    public RecordSavingsBonusHandler(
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

    public async Task<SavingsTransactionResult> Handle(RecordSavingsBonusCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        SavingsHelper.EnsureOnlineOnly(_clientContext, "Recording a savings bonus");
        var isOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
        if (!isOwner)
            throw new DomainException("forbidden", "Only an owner can grant a savings scheme bonus.");

        var deviceId = SavingsHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;
        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;

        await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.CustomerId, ct);
        if (branchId.HasValue)
            await SavingsHelper.LoadBranchOrThrowAsync(_db, _scope.TenantId, branchId.Value, requireActive: false, requireCashBalance: false, ct);

        var now = _clock.UtcNow;
        var entryDate = request.EntryDate ?? _clock.BusinessDate;

        var account = await SavingsHelper.GetOrCreateActiveAccountAsync(
            _db, _scope.TenantId, request.CustomerId, _scope.UserId, deviceId, now, ct);

        var entry = CustomerSavingsLedgerEntry.CreateBonus(
            _scope.TenantId, account.Id, request.CustomerId, branchId,
            request.Amount, entryDate, request.Reference, request.Notes,
            _scope.UserId, deviceId, operationId, now);

        account.Touch(now);
        await _db.Set<CustomerSavingsLedgerEntry>().AddAsync(entry, ct);

        await _audit.WriteAsync(
            branchId,
            "savings.bonus_granted",
            "CustomerSavingsLedgerEntry",
            entry.Id.ToString(),
            new { accountId = account.Id, customerId = request.CustomerId, amount = entry.Credit, entryDate, entry.Notes },
            ct);

        await _db.SaveChangesAsync(ct);

        var accountDto = await SavingsHelper.MapAccountDtoAsync(_db, _scope.TenantId, account, ct);
        var entryDtos = await SavingsHelper.MapLedgerDtosAsync(_db, _scope.TenantId, new[] { entry }, includeRunningBalance: false, ct);
        return new SavingsTransactionResult(accountDto, entryDtos);
    }
}
