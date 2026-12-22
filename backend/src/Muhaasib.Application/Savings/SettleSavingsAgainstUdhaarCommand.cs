using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Application.Savings;

public record SettleSavingsAgainstUdhaarCommand(
    Guid CustomerId,
    decimal Amount,
    Guid? ApprovalRequestId = null,
    DateOnly? EntryDate = null,
    Guid? BranchId = null,
    string? Reference = null,
    string? Notes = null)
    : IRequest<SavingsUdhaarSettlementResult>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.settle-udhaar";
    public bool IdempotencyRequired { get; init; } = true;
}

public class SettleSavingsAgainstUdhaarValidator : AbstractValidator<SettleSavingsAgainstUdhaarCommand>
{
    public SettleSavingsAgainstUdhaarValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("Amount must be positive with at most 2 decimal places.");
        RuleFor(x => x.Reference).MaximumLength(SavingsLimits.MaxReferenceLength).When(x => x.Reference is not null);
        RuleFor(x => x.Notes).MaximumLength(SavingsLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class SettleSavingsAgainstUdhaarHandler : IRequestHandler<SettleSavingsAgainstUdhaarCommand, SavingsUdhaarSettlementResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext? _operationContext;
    private readonly IAuditWriter _audit;

    public SettleSavingsAgainstUdhaarHandler(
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

    public async Task<SavingsUdhaarSettlementResult> Handle(SettleSavingsAgainstUdhaarCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        SavingsHelper.EnsureOnlineOnly(_clientContext, "Savings-to-udhaar settlement");
        var deviceId = SavingsHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;
        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;

        await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.CustomerId, ct);
        if (branchId.HasValue)
            await SavingsHelper.LoadBranchOrThrowAsync(_db, _scope.TenantId, branchId.Value, requireActive: false, requireCashBalance: false, ct);

        var account = await _db.Set<CustomerSavingsAccount>()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.CustomerId == request.CustomerId, ct)
            ?? throw new DomainValidationException("savings_account_not_found", $"Customer '{request.CustomerId}' does not have a savings account.");

        var now = _clock.UtcNow;
        var entryDate = request.EntryDate ?? _clock.BusinessDate;

        var approval = await SavingsHelper.ValidateOwnerOrApprovalAsync(
            _db, _scope, ApprovalOperationTypes.SavingsUdhaarSettlement, account.Id, request.Amount,
            request.ApprovalRequestId, deviceId, now,
            metadataValidator: ar => !ar.BranchId.HasValue || (branchId.HasValue && ar.BranchId.Value == branchId.Value),
            mismatchMessage: "Approved savings-to-udhaar settlement request does not match the customer account, amount, or shop.",
            ct);

        var breakdown = await SavingsHelper.ComputeBreakdownAsync(_db, _scope.TenantId, account.Id, ct);
        if (request.Amount > breakdown.Balance)
        {
            throw new DomainValidationException(
                "insufficient_savings_balance",
                $"Settlement amount ({request.Amount:F2}) exceeds available savings balance ({breakdown.Balance:F2}).");
        }

        var udhaarBefore = await SavingsHelper.GetCustomerUdhaarBalanceAsync(
            _db, _scope.TenantId, request.CustomerId, request.BranchId, ct);
        if (udhaarBefore <= 0m)
        {
            throw new DomainValidationException(
                "no_udhaar_balance_to_settle",
                "Customer has no outstanding udhaar balance to settle.");
        }
        if (request.Amount > udhaarBefore)
        {
            throw new DomainValidationException(
                "settlement_exceeds_udhaar_balance",
                $"Settlement amount ({request.Amount:F2}) exceeds outstanding udhaar balance ({udhaarBefore:F2}).");
        }

        var savingsEntry = CustomerSavingsLedgerEntry.CreateUdhaarSettlement(
            _scope.TenantId, account.Id, request.CustomerId, branchId,
            request.Amount, entryDate, request.Reference, request.Notes,
            approval.ApprovalRequestId, approval.ApprovedByUserId, approval.ApprovedByDeviceId, approval.ApprovedAt,
            _scope.UserId, deviceId, operationId, now);

        var udhaarCreditEntry = CustomerLedgerEntry.CreateCredit(
            _scope.TenantId, request.CustomerId, saleId: null,
            CustomerLedgerEntryType.SavingsSettlement, request.Amount,
            branchId, entryDate, savingsEntry.Id.ToString(), now);

        account.Touch(now);
        await _db.Set<CustomerSavingsLedgerEntry>().AddAsync(savingsEntry, ct);
        await _db.Set<CustomerLedgerEntry>().AddAsync(udhaarCreditEntry, ct);

        var udhaarAfter = Money.Round2(udhaarBefore - request.Amount);
        await _audit.WriteAsync(
            branchId,
            "savings.udhaar_settled",
            "CustomerSavingsLedgerEntry",
            savingsEntry.Id.ToString(),
            new
            {
                accountId = account.Id,
                customerId = request.CustomerId,
                amount = request.Amount,
                entryDate,
                approval.ApprovalRequestId,
                approval.ApprovedByUserId,
                savingsBalanceBefore = breakdown.Balance,
                savingsBalanceAfter = Money.Round2(breakdown.Balance - request.Amount),
                udhaarBalanceBefore = udhaarBefore,
                udhaarBalanceAfter = udhaarAfter,
                note = "Explicit liability-to-receivable settlement; no cash movement."
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var accountDto = await SavingsHelper.MapAccountDtoAsync(_db, _scope.TenantId, account, ct);
        var entryDtos = await SavingsHelper.MapLedgerDtosAsync(_db, _scope.TenantId, new[] { savingsEntry }, includeRunningBalance: false, ct);
        return new SavingsUdhaarSettlementResult(accountDto, entryDtos[0], udhaarBefore, udhaarAfter);
    }
}
