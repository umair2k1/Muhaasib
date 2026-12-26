using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Cash;

public record CreateInternalTransferCommand(
    Guid FromAccountId,
    Guid ToAccountId,
    decimal Amount,
    DateOnly? TransferDate = null,
    string? Reference = null,
    string? Notes = null)
    : IRequest<InternalTransferDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.ExpensesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "cash.transfers.create";
    public bool IdempotencyRequired => true;
}

public class CreateInternalTransferValidator : AbstractValidator<CreateInternalTransferCommand>
{
    public CreateInternalTransferValidator()
    {
        RuleFor(x => x.FromAccountId).NotEmpty();
        RuleFor(x => x.ToAccountId).NotEmpty();
        RuleFor(x => x.ToAccountId).NotEqual(x => x.FromAccountId)
            .WithErrorCode("internal_transfer_same_account")
            .WithMessage("Source and destination accounts must be different.");
        RuleFor(x => x.Amount).GreaterThan(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("Transfer amount must be positive with at most 2 decimal places.");
        RuleFor(x => x.Reference).MaximumLength(CashLimits.MaxReferenceLength).When(x => x.Reference is not null);
        RuleFor(x => x.Notes).MaximumLength(CashLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class CreateInternalTransferHandler : IRequestHandler<CreateInternalTransferCommand, InternalTransferDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateInternalTransferHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<InternalTransferDto> Handle(CreateInternalTransferCommand request, CancellationToken ct)
    {
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var idempotencyKey = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        var accounts = await _db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId
                && (a.Id == request.FromAccountId || a.Id == request.ToAccountId))
            .ToDictionaryAsync(a => a.Id, ct);

        if (!accounts.TryGetValue(request.FromAccountId, out var fromAccount))
            throw new DomainValidationException("financial_account_not_found", $"Source account '{request.FromAccountId}' was not found.");
        if (!accounts.TryGetValue(request.ToAccountId, out var toAccount))
            throw new DomainValidationException("financial_account_not_found", $"Destination account '{request.ToAccountId}' was not found.");

        if (!fromAccount.IsActive)
            throw new DomainValidationException("financial_account_inactive", $"Source account '{fromAccount.Name}' is inactive.");
        if (!toAccount.IsActive)
            throw new DomainValidationException("financial_account_inactive", $"Destination account '{toAccount.Name}' is inactive.");

        if (fromAccount.AccountType == FinancialAccountType.PendingVerificationClearing)
        {
            throw new DomainValidationException(
                "invalid_transfer_account_type",
                "Use Payment Verification to settle verified funds out of PendingVerificationClearing.");
        }

        if (!FinancialAccountType.TransferableTypes.Contains(fromAccount.AccountType)
            || !FinancialAccountType.TransferableTypes.Contains(toAccount.AccountType))
        {
            throw new DomainValidationException(
                "invalid_transfer_account_type",
                "Internal transfers are only allowed between ShopCash, Bank, Upi, CardClearing, and PendingVerificationClearing accounts. Use the Wasooli, Supplier, or Savings workflows for specialized ledgers.");
        }

        if (fromAccount.BranchId.HasValue)
            await CashHelper.EnsureBranchAccessibleAsync(_db, _scope, fromAccount.BranchId.Value, ct);
        if (toAccount.BranchId.HasValue)
            await CashHelper.EnsureBranchAccessibleAsync(_db, _scope, toAccount.BranchId.Value, ct);

        var transferDate = request.TransferDate ?? _clock.BusinessDate;

        // Closed-day enforcement for every branch-linked account touched by this transfer
        if (fromAccount.BranchId.HasValue)
            await DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, fromAccount.BranchId.Value, transferDate, ct);
        if (toAccount.BranchId.HasValue && toAccount.BranchId != fromAccount.BranchId)
            await DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, toAccount.BranchId.Value, transferDate, ct);

        var now = _clock.UtcNow;
        var provisionalId = Guid.NewGuid();
        var transferNumber = CashHelper.GenerateTransferNumber(transferDate, provisionalId);

        var transfer = InternalTransfer.Create(
            _scope.TenantId,
            transferNumber,
            fromAccount.Id,
            fromAccount.BranchId,
            toAccount.Id,
            toAccount.BranchId,
            request.Amount,
            transferDate,
            _scope.UserId,
            now,
            request.Reference,
            request.Notes,
            deviceId,
            operationId,
            idempotencyKey);

        var (outEntry, inEntry) = FinancialAccountLedgerEntry.CreateInternalTransferPair(
            _scope.TenantId,
            transfer.Id,
            fromAccount.Id,
            fromAccount.BranchId,
            toAccount.Id,
            toAccount.BranchId,
            transfer.Amount,
            transferDate,
            transfer.Notes,
            _scope.UserId,
            deviceId,
            operationId,
            now);

        await _db.Set<InternalTransfer>().AddAsync(transfer, ct);
        await _db.Set<FinancialAccountLedgerEntry>().AddRangeAsync(new[] { outEntry, inEntry }, ct);

        await _audit.WriteAsync(
            fromAccount.BranchId ?? toAccount.BranchId,
            "cash.internal_transfer_posted",
            "InternalTransfer",
            transfer.Id.ToString(),
            new
            {
                transfer.TransferNumber,
                fromAccount = fromAccount.Code,
                toAccount = toAccount.Code,
                transfer.Amount,
                transfer.TransferDate,
                classification = "InternalTransferNoPnlImpact"
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await CashHelper.MapTransferDtosAsync(_db, _scope.TenantId, new[] { transfer }, ct);
        return dtos[0];
    }
}

public record ReverseInternalTransferCommand(
    Guid TransferId,
    string Reason,
    DateOnly? ReversalDate = null)
    : IRequest<InternalTransferDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"cash.transfers.reverse:{TransferId}";
    public bool IdempotencyRequired => true;
}

public class ReverseInternalTransferValidator : AbstractValidator<ReverseInternalTransferCommand>
{
    public ReverseInternalTransferValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(CashLimits.MaxReasonLength);
    }
}

public class ReverseInternalTransferHandler : IRequestHandler<ReverseInternalTransferCommand, InternalTransferDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ReverseInternalTransferHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<InternalTransferDto> Handle(ReverseInternalTransferCommand request, CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Reversing an internal transfer");
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var idempotencyKey = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        var original = await _db.Set<InternalTransfer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TenantId == _scope.TenantId && t.Id == request.TransferId, ct)
            ?? throw new DomainValidationException("internal_transfer_not_found", $"Internal transfer '{request.TransferId}' was not found.");

        var linkedVerification = await _db.Set<Muhaasib.Domain.Sales.PaymentVerification>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(v => v.TenantId == _scope.TenantId && v.SettlementTransferId == original.Id, ct);
        if (linkedVerification)
            throw new DomainValidationException(
                "transfer_linked_to_payment_verification",
                "Transfers linked to a Payment Verification cannot be reversed through generic cash transfers.");

        var alreadyReversed = await _db.Set<InternalTransfer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(t => t.TenantId == _scope.TenantId && t.ReversalOfTransferId == original.Id, ct);
        if (alreadyReversed)
            throw new DomainValidationException("transfer_already_reversed", "This internal transfer has already been reversed.");

        var reversalDate = request.ReversalDate ?? _clock.BusinessDate;
        if (reversalDate < original.TransferDate)
            throw new DomainValidationException("reversal_date_before_entry", "Reversal date cannot be earlier than the original transfer date.");

        if (original.FromBranchId.HasValue)
            await DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, original.FromBranchId.Value, reversalDate, ct);
        if (original.ToBranchId.HasValue && original.ToBranchId != original.FromBranchId)
            await DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, original.ToBranchId.Value, reversalDate, ct);

        var now = _clock.UtcNow;
        var reversalNumber = CashHelper.GenerateTransferNumber(reversalDate, Guid.NewGuid());
        var reversal = InternalTransfer.CreateReversal(
            original,
            reversalNumber,
            reversalDate,
            request.Reason,
            _scope.UserId,
            now,
            deviceId,
            operationId,
            idempotencyKey);

        var (outEntry, inEntry) = FinancialAccountLedgerEntry.CreateInternalTransferReversalPair(
            _scope.TenantId,
            reversal.Id,
            reversal.FromAccountId,
            reversal.FromBranchId,
            reversal.ToAccountId,
            reversal.ToBranchId,
            reversal.Amount,
            reversalDate,
            reversal.ReversalReason,
            _scope.UserId,
            deviceId,
            operationId,
            now);

        await _db.Set<InternalTransfer>().AddAsync(reversal, ct);
        await _db.Set<FinancialAccountLedgerEntry>().AddRangeAsync(new[] { outEntry, inEntry }, ct);

        await _audit.WriteAsync(
            reversal.FromBranchId ?? reversal.ToBranchId,
            "cash.internal_transfer_reversed",
            "InternalTransfer",
            reversal.Id.ToString(),
            new
            {
                originalTransferId = original.Id,
                originalTransferNumber = original.TransferNumber,
                reversal.TransferNumber,
                reversal.Amount,
                reversal.ReversalReason
            },
            ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (CashHelper.IsUniqueViolation(ex, "ux_internal_transfers_reversal_of_id"))
        {
            throw new DomainValidationException("transfer_already_reversed", "This internal transfer has already been reversed.");
        }

        var dtos = await CashHelper.MapTransferDtosAsync(_db, _scope.TenantId, new[] { reversal }, ct);
        return dtos[0];
    }
}
