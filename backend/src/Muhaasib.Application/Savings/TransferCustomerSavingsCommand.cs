using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Application.Savings;

public record TransferCustomerSavingsCommand(
    Guid FromCustomerId,
    Guid ToCustomerId,
    decimal Amount,
    Guid? ApprovalRequestId = null,
    DateOnly? EntryDate = null,
    Guid? BranchId = null,
    string? Reference = null,
    string? Notes = null)
    : IRequest<SavingsTransferResult>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.transfer";
    public bool IdempotencyRequired { get; init; } = true;
}

public class TransferCustomerSavingsValidator : AbstractValidator<TransferCustomerSavingsCommand>
{
    public TransferCustomerSavingsValidator()
    {
        RuleFor(x => x.FromCustomerId).NotEmpty();
        RuleFor(x => x.ToCustomerId).NotEmpty()
            .NotEqual(x => x.FromCustomerId)
            .WithMessage("Source and destination customers must be different.");
        RuleFor(x => x.Amount).GreaterThan(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("Amount must be positive with at most 2 decimal places.");
        RuleFor(x => x.Reference).MaximumLength(SavingsLimits.MaxReferenceLength).When(x => x.Reference is not null);
        RuleFor(x => x.Notes).MaximumLength(SavingsLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class TransferCustomerSavingsHandler : IRequestHandler<TransferCustomerSavingsCommand, SavingsTransferResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext? _operationContext;
    private readonly IAuditWriter _audit;

    public TransferCustomerSavingsHandler(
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

    public async Task<SavingsTransferResult> Handle(TransferCustomerSavingsCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        SavingsHelper.EnsureOnlineOnly(_clientContext, "Customer-to-customer savings transfer");
        if (request.FromCustomerId == request.ToCustomerId)
            throw new DomainValidationException("savings_transfer_same_customer", "Source and destination customers must be different.");

        var deviceId = SavingsHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;
        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;

        await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.FromCustomerId, ct);
        await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.ToCustomerId, ct);
        if (branchId.HasValue)
            await SavingsHelper.LoadBranchOrThrowAsync(_db, _scope.TenantId, branchId.Value, requireActive: false, requireCashBalance: false, ct);

        var fromAccount = await _db.Set<CustomerSavingsAccount>()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.CustomerId == request.FromCustomerId, ct)
            ?? throw new DomainValidationException("savings_account_not_found", $"Source customer '{request.FromCustomerId}' does not have a savings account.");

        var now = _clock.UtcNow;
        var entryDate = request.EntryDate ?? _clock.BusinessDate;

        var approval = await SavingsHelper.ValidateOwnerOrApprovalAsync(
            _db, _scope, ApprovalOperationTypes.SavingsTransfer, fromAccount.Id, request.Amount,
            request.ApprovalRequestId, deviceId, now,
            metadataValidator: ar =>
                SavingsHelper.TryGetMetadataGuid(ar, "toCustomerId", out var approvedToCustomerId)
                && approvedToCustomerId == request.ToCustomerId,
            mismatchMessage: "Approved savings transfer request must match the source account, destination customer (metadata.toCustomerId), and amount.",
            ct);

        var fromBreakdown = await SavingsHelper.ComputeBreakdownAsync(_db, _scope.TenantId, fromAccount.Id, ct);
        if (request.Amount > fromBreakdown.Balance)
        {
            throw new DomainValidationException(
                "insufficient_savings_balance",
                $"Requested transfer ({request.Amount:F2}) exceeds source savings balance ({fromBreakdown.Balance:F2}).");
        }

        var toAccount = await SavingsHelper.GetOrCreateActiveAccountAsync(
            _db, _scope.TenantId, request.ToCustomerId, _scope.UserId, deviceId, now, ct);

        var (outEntry, inEntry) = CustomerSavingsLedgerEntry.CreateTransferPair(
            _scope.TenantId,
            fromAccount.Id, request.FromCustomerId,
            toAccount.Id, request.ToCustomerId,
            branchId, request.Amount, entryDate,
            request.Reference, request.Notes,
            approval.ApprovalRequestId, approval.ApprovedByUserId, approval.ApprovedByDeviceId, approval.ApprovedAt,
            _scope.UserId, deviceId, operationId, now);

        fromAccount.Touch(now);
        toAccount.Touch(now);
        await _db.Set<CustomerSavingsLedgerEntry>().AddRangeAsync(new[] { outEntry, inEntry }, ct);

        await _audit.WriteAsync(
            branchId,
            "savings.c2c_transfer",
            "CustomerSavingsLedgerEntry",
            outEntry.TransferGroupId!.Value.ToString(),
            new
            {
                transferGroupId = outEntry.TransferGroupId,
                fromCustomerId = request.FromCustomerId,
                toCustomerId = request.ToCustomerId,
                fromAccountId = fromAccount.Id,
                toAccountId = toAccount.Id,
                amount = request.Amount,
                entryDate,
                approval.ApprovalRequestId,
                approval.ApprovedByUserId,
                outEntryId = outEntry.Id,
                inEntryId = inEntry.Id
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var fromDto = await SavingsHelper.MapAccountDtoAsync(_db, _scope.TenantId, fromAccount, ct);
        var toDto = await SavingsHelper.MapAccountDtoAsync(_db, _scope.TenantId, toAccount, ct);
        var entryDtos = await SavingsHelper.MapLedgerDtosAsync(_db, _scope.TenantId, new[] { outEntry, inEntry }, includeRunningBalance: false, ct);
        return new SavingsTransferResult(outEntry.TransferGroupId!.Value, fromDto, toDto, entryDtos);
    }
}
