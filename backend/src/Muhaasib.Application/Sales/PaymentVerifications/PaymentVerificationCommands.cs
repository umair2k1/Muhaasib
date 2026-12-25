using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.PaymentVerifications;

public record VerifyPaymentVerificationCommand(
    Guid VerificationId,
    Guid SettlementAccountId,
    string Evidence,
    string? PaymentReference = null,
    DateOnly? SettlementDate = null)
    : IRequest<PaymentVerificationDto>, IRequiresOwner, IOnlineOnlyOperation, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"payment_verification.verify:{VerificationId}";
    public bool IdempotencyRequired => true;
}

public class VerifyPaymentVerificationValidator : AbstractValidator<VerifyPaymentVerificationCommand>
{
    public VerifyPaymentVerificationValidator()
    {
        RuleFor(x => x.VerificationId).NotEmpty();
        RuleFor(x => x.SettlementAccountId).NotEmpty();
        RuleFor(x => x.Evidence).NotEmpty().MaximumLength(PaymentVerification.MaxEvidenceLength);
        RuleFor(x => x.PaymentReference).MaximumLength(PaymentVerification.MaxReferenceLength)
            .When(x => x.PaymentReference is not null);
    }
}

public class VerifyPaymentVerificationHandler
    : IRequestHandler<VerifyPaymentVerificationCommand, PaymentVerificationDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public VerifyPaymentVerificationHandler(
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

    public async Task<PaymentVerificationDto> Handle(VerifyPaymentVerificationCommand request, CancellationToken ct)
    {
        var verification = await _db.Set<PaymentVerification>()
            .FirstOrDefaultAsync(v => v.TenantId == _scope.TenantId && v.Id == request.VerificationId, ct)
            ?? throw new DomainValidationException("payment_verification_not_found", "Payment verification record not found.");

        if (verification.Status != PaymentVerificationStatus.PendingVerification
            && verification.Status != PaymentVerificationStatus.Mismatch)
            throw new DomainValidationException(
                "payment_verification_not_pending",
                $"Payment verification is in status '{verification.Status}' and cannot be verified.");
        if (verification.SettlementTransferId.HasValue)
            throw new DomainValidationException(
                "payment_verification_not_pending",
                "Payment verification already has a linked settlement transfer.");

        var clearingAccount = await _db.Set<FinancialAccount>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == verification.ClearingAccountId, ct)
            ?? throw new DomainValidationException("financial_account_not_found", "Pending verification clearing account not found.");

        var settlementAccount = await _db.Set<FinancialAccount>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.SettlementAccountId, ct)
            ?? throw new DomainValidationException("financial_account_not_found", "Settlement account not found.");

        if (!settlementAccount.IsActive)
            throw new DomainValidationException("financial_account_inactive", $"Financial account '{settlementAccount.Name}' is inactive.");

        if (settlementAccount.Id == clearingAccount.Id || settlementAccount.AccountType == FinancialAccountType.PendingVerificationClearing)
            throw new DomainValidationException(
                "invalid_settlement_account",
                "Settlement account must be a confirmed Bank, UPI, or Card clearing account, not PendingVerificationClearing.");

        if (settlementAccount.AccountType is not (FinancialAccountType.Bank or FinancialAccountType.Upi or FinancialAccountType.CardClearing))
            throw new DomainValidationException(
                "invalid_settlement_account",
                $"Account type '{settlementAccount.AccountType}' cannot settle an electronic UPI/card payment.");

        var settlementDate = request.SettlementDate ?? _clock.BusinessDate;
        await DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, verification.BranchId, settlementDate, ct);
        if (settlementAccount.BranchId.HasValue && settlementAccount.BranchId.Value != verification.BranchId)
            await DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, settlementAccount.BranchId.Value, settlementDate, ct);

        var now = _clock.UtcNow;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);
        var idempotencyKey = RequestAttribution.Normalize(request.IdempotencyKey);

        var normalizedPaymentRef = PaymentVerification.ValidateAndNormalizeReference(request.PaymentReference);
        var rawTransferRef = normalizedPaymentRef ?? verification.PaymentReference;
        var effectiveTransferRef = rawTransferRef is not null && rawTransferRef.Length > CashLimits.MaxReferenceLength
            ? rawTransferRef[..CashLimits.MaxReferenceLength]
            : rawTransferRef;

        var transferNumber = CashHelper.GenerateTransferNumber(settlementDate, Guid.NewGuid());
        var transfer = InternalTransfer.Create(
            _scope.TenantId,
            transferNumber,
            fromAccountId: clearingAccount.Id,
            fromBranchId: verification.BranchId,
            toAccountId: settlementAccount.Id,
            toBranchId: settlementAccount.BranchId,
            amount: verification.Amount,
            transferDate: settlementDate,
            recordedByUserId: _scope.UserId,
            createdAt: now,
            reference: effectiveTransferRef,
            notes: $"Settlement of verified {verification.PaymentMode} payment ({verification.Id})",
            deviceId: deviceId,
            operationId: operationId,
            idempotencyKey: idempotencyKey);

        var (outEntry, inEntry) = FinancialAccountLedgerEntry.CreateInternalTransferPair(
            _scope.TenantId,
            transfer.Id,
            clearingAccount.Id,
            verification.BranchId,
            settlementAccount.Id,
            settlementAccount.BranchId,
            verification.Amount,
            settlementDate,
            transfer.Notes,
            _scope.UserId,
            deviceId,
            operationId,
            now);

        verification.Verify(
            _scope.UserId,
            settlementAccount.Id,
            transfer.Id,
            request.Evidence,
            now,
            normalizedPaymentRef);

        await _db.Set<InternalTransfer>().AddAsync(transfer, ct);
        await _db.Set<FinancialAccountLedgerEntry>().AddRangeAsync(new[] { outEntry, inEntry }, ct);

        await _audit.WriteAsync(
            verification.BranchId,
            "payment_verification.verified",
            "PaymentVerification",
            verification.Id.ToString(),
            new
            {
                verification.SaleId,
                verification.CustomerPaymentId,
                verification.Amount,
                verification.PaymentMode,
                verification.PaymentReference,
                settlementAccountId = settlementAccount.Id,
                settlementTransferId = transfer.Id,
                verification.VerificationEvidence
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await PaymentVerificationMapper.MapAsync(_db, _scope.TenantId, new[] { verification }, ct);
        return dtos[0];
    }
}

public record FlagPaymentVerificationExceptionCommand(
    Guid VerificationId,
    string ExceptionStatus,
    string Reason,
    string Evidence,
    decimal? ActualSettledAmount = null)
    : IRequest<PaymentVerificationDto>, IRequiresPermission, IOnlineOnlyOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"payment_verification.flag:{VerificationId}";
    public bool IdempotencyRequired => true;
}

public class FlagPaymentVerificationExceptionValidator : AbstractValidator<FlagPaymentVerificationExceptionCommand>
{
    public FlagPaymentVerificationExceptionValidator()
    {
        RuleFor(x => x.VerificationId).NotEmpty();
        RuleFor(x => x.ExceptionStatus).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(PaymentVerification.MaxReasonLength);
        RuleFor(x => x.Evidence).NotEmpty().MaximumLength(PaymentVerification.MaxEvidenceLength);
        RuleFor(x => x.ActualSettledAmount).GreaterThanOrEqualTo(0m)
            .When(x => x.ActualSettledAmount.HasValue);
    }
}

public class FlagPaymentVerificationExceptionHandler
    : IRequestHandler<FlagPaymentVerificationExceptionCommand, PaymentVerificationDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public FlagPaymentVerificationExceptionHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<PaymentVerificationDto> Handle(FlagPaymentVerificationExceptionCommand request, CancellationToken ct)
    {
        var verification = await _db.Set<PaymentVerification>()
            .FirstOrDefaultAsync(v => v.TenantId == _scope.TenantId && v.Id == request.VerificationId, ct)
            ?? throw new DomainValidationException("payment_verification_not_found", "Payment verification record not found.");

        var now = _clock.UtcNow;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext) ?? "server-unknown";

        var approvalReason = request.Reason.Trim();
        if (approvalReason.Length > 500)
            approvalReason = approvalReason[..497] + "...";

        var approval = ApprovalRequest.Create(
            tenantId: _scope.TenantId,
            branchId: verification.BranchId,
            operationType: ApprovalOperationTypes.PaymentVerificationException,
            entityType: "PaymentVerification",
            entityId: verification.Id.ToString(),
            requesterUserId: _scope.UserId,
            requesterDeviceId: deviceId,
            requestedAt: now,
            requestedValue: request.ActualSettledAmount ?? 0m,
            baselineValue: verification.Amount,
            requestReason: approvalReason);

        verification.FlagException(
            _scope.UserId,
            request.ExceptionStatus,
            request.Reason,
            request.Evidence,
            request.ActualSettledAmount,
            approval.Id,
            now);

        await _db.Set<ApprovalRequest>().AddAsync(approval, ct);

        await _audit.WriteAsync(
            verification.BranchId,
            "payment_verification.exception_flagged",
            "PaymentVerification",
            verification.Id.ToString(),
            new
            {
                verification.Status,
                verification.Amount,
                verification.VerifiedAmount,
                verification.MismatchReason,
                exceptionApprovalRequestId = approval.Id
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await PaymentVerificationMapper.MapAsync(_db, _scope.TenantId, new[] { verification }, ct);
        return dtos[0];
    }
}
