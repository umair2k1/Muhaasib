using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.Checkout;

public record CreditLimitWarningDto(
    string BreachMode,
    decimal CreditLimit,
    decimal ExistingBalance,
    decimal NewCreditAmount,
    decimal ProjectedBalance,
    decimal Deviation,
    bool AlreadyOverLimit,
    string Message);

public sealed record CreditLimitCheckResult(
    bool Breached,
    string? EffectiveMode,
    Guid? CustomerId,
    string? CustomerName,
    decimal? CreditLimit,
    decimal ExistingBalance,
    decimal NewCreditAmount,
    decimal ProjectedBalance,
    decimal Deviation,
    bool AlreadyOverLimit,
    bool OwnerDirectOverride,
    Guid? ApprovalRequestId,
    Guid? RequesterUserId,
    string? RequesterDeviceId,
    Guid? ApproverUserId,
    string? ApproverDeviceId,
    DateTimeOffset? ApprovalDecidedAt,
    decimal? ApprovedProjectedBalance,
    CreditLimitWarningDto? Warning)
{
    public static readonly CreditLimitCheckResult None = new(
        Breached: false,
        EffectiveMode: null,
        CustomerId: null,
        CustomerName: null,
        CreditLimit: null,
        ExistingBalance: 0m,
        NewCreditAmount: 0m,
        ProjectedBalance: 0m,
        Deviation: 0m,
        AlreadyOverLimit: false,
        OwnerDirectOverride: false,
        ApprovalRequestId: null,
        RequesterUserId: null,
        RequesterDeviceId: null,
        ApproverUserId: null,
        ApproverDeviceId: null,
        ApprovalDecidedAt: null,
        ApprovedProjectedBalance: null,
        Warning: null);
}

public class CreditLimitChecker
{
    private readonly IAppDbContext _db;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _auditWriter;

    public CreditLimitChecker(
        IAppDbContext db,
        ICustomerLedgerService ledgerService,
        IAccessScope scope,
        IAuditWriter auditWriter)
    {
        _db = db;
        _ledgerService = ledgerService;
        _scope = scope;
        _auditWriter = auditWriter;
    }

    public async Task<CreditLimitCheckResult> CheckAsync(
        Guid customerId,
        decimal newCreditAmount,
        CancellationToken ct)
        => await CheckAsync(customerId, newCreditAmount, creditLimitApprovalRequestId: null, ct);

    public async Task<CreditLimitCheckResult> CheckAsync(
        Guid customerId,
        decimal newCreditAmount,
        Guid? creditLimitApprovalRequestId,
        CancellationToken ct)
    {
        if (newCreditAmount <= 0) return CreditLimitCheckResult.None; // fully paid sale never needs a credit check

        var customer = await _db.Set<Customer>().IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == customerId, ct)
            ?? throw new DomainValidationException("customer_not_found", "Customer not found.");

        if (customer.CreditLimit is null) return CreditLimitCheckResult.None; // unlimited credit

        var existingBalance = await _ledgerService.GetConsolidatedBalanceAsync(customerId, ct);
        var projectedBalance = Money.Round2(existingBalance + newCreditAmount);
        var limit = customer.CreditLimit.Value;

        if (projectedBalance <= limit) return CreditLimitCheckResult.None;

        var globalDefault = await CreditLimitPolicySupport.LoadDefaultModeAsync(_db, _scope.TenantId, ct);
        var effectiveMode = CreditLimitBreachMode.ResolveEffective(customer.CreditLimitBreachMode, globalDefault);
        var alreadyOverLimit = existingBalance > limit;
        var deviation = Money.Round2(projectedBalance - limit);

        var alreadyOverClause = alreadyOverLimit
            ? $" (already over limit at {existingBalance:F2})"
            : string.Empty;

        if (effectiveMode == CreditLimitBreachMode.WarnOnly)
        {
            var warningMessage =
                $"Credit limit warning (WARN_ONLY): this sale would bring the customer's balance to {projectedBalance:F2}{alreadyOverClause}, exceeding their credit limit of {limit:F2} by {deviation:F2}.";

            return new CreditLimitCheckResult(
                Breached: true,
                EffectiveMode: effectiveMode,
                CustomerId: customer.Id,
                CustomerName: customer.Name,
                CreditLimit: limit,
                ExistingBalance: existingBalance,
                NewCreditAmount: newCreditAmount,
                ProjectedBalance: projectedBalance,
                Deviation: deviation,
                AlreadyOverLimit: alreadyOverLimit,
                OwnerDirectOverride: false,
                ApprovalRequestId: null,
                RequesterUserId: null,
                RequesterDeviceId: null,
                ApproverUserId: null,
                ApproverDeviceId: null,
                ApprovalDecidedAt: null,
                ApprovedProjectedBalance: null,
                Warning: new CreditLimitWarningDto(
                    BreachMode: effectiveMode,
                    CreditLimit: limit,
                    ExistingBalance: existingBalance,
                    NewCreditAmount: newCreditAmount,
                    ProjectedBalance: projectedBalance,
                    Deviation: deviation,
                    AlreadyOverLimit: alreadyOverLimit,
                    Message: warningMessage));
        }

        if (effectiveMode == CreditLimitBreachMode.HardBlock)
        {
            throw new DomainValidationException(
                "credit_limit_hard_blocked",
                $"Credit sale blocked (HARD_BLOCK): this sale would bring the customer's balance to {projectedBalance:F2}{alreadyOverClause}, exceeding their credit limit of {limit:F2} by {deviation:F2}. Collect payment in full or ask an owner to raise the credit limit.");
        }

        // REQUIRE_OWNER_APPROVAL (spec default)
        var access = await UserAccessLoader.LoadAsync(_db, _scope.UserId, _scope.TenantId, ct);
        var hasLiveRoles = access.AllBranches || access.Permissions.Count > 0;
        var isOwner = hasLiveRoles ? access.IsOwner : _scope.IsOwner;

        if (isOwner)
        {
            return new CreditLimitCheckResult(
                Breached: true,
                EffectiveMode: effectiveMode,
                CustomerId: customer.Id,
                CustomerName: customer.Name,
                CreditLimit: limit,
                ExistingBalance: existingBalance,
                NewCreditAmount: newCreditAmount,
                ProjectedBalance: projectedBalance,
                Deviation: deviation,
                AlreadyOverLimit: alreadyOverLimit,
                OwnerDirectOverride: true,
                ApprovalRequestId: null,
                RequesterUserId: _scope.UserId,
                RequesterDeviceId: null,
                ApproverUserId: _scope.UserId,
                ApproverDeviceId: null,
                ApprovalDecidedAt: null,
                ApprovedProjectedBalance: null,
                Warning: null);
        }

        if (!creditLimitApprovalRequestId.HasValue)
        {
            throw new DomainValidationException(
                "credit_limit_approval_required",
                $"Owner approval required (REQUIRE_OWNER_APPROVAL): this sale would bring the customer's balance to {projectedBalance:F2}{alreadyOverClause}, exceeding their credit limit of {limit:F2} by {deviation:F2}. Request a {ApprovalOperationTypes.CreditLimitBreach} approval from an owner to proceed.");
        }

        var approval = await VerifyCreditLimitApprovalAsync(
            creditLimitApprovalRequestId.Value,
            customerId,
            projectedBalance,
            ct);

        return new CreditLimitCheckResult(
            Breached: true,
            EffectiveMode: effectiveMode,
            CustomerId: customer.Id,
            CustomerName: customer.Name,
            CreditLimit: limit,
            ExistingBalance: existingBalance,
            NewCreditAmount: newCreditAmount,
            ProjectedBalance: projectedBalance,
            Deviation: deviation,
            AlreadyOverLimit: alreadyOverLimit,
            OwnerDirectOverride: false,
            ApprovalRequestId: approval.Id,
            RequesterUserId: approval.RequesterUserId,
            RequesterDeviceId: approval.RequesterDeviceId,
            ApproverUserId: approval.ApproverUserId,
            ApproverDeviceId: approval.ApproverDeviceId,
            ApprovalDecidedAt: approval.DecidedAt,
            ApprovedProjectedBalance: approval.RequestedValue,
            Warning: null);
    }

    public async Task RecordAuditAsync(
        Guid? branchId,
        Guid saleId,
        string invoiceNumber,
        CreditLimitCheckResult check,
        CancellationToken ct)
    {
        if (!check.Breached || check.CustomerId is null) return;

        if (check.EffectiveMode == CreditLimitBreachMode.WarnOnly)
        {
            await _auditWriter.WriteAsync(
                branchId: branchId,
                action: "sales.credit_limit_warned",
                entityType: "customer",
                entityId: check.CustomerId.Value.ToString(),
                changes: new
                {
                    SaleId = saleId,
                    InvoiceNumber = invoiceNumber,
                    CustomerName = check.CustomerName,
                    BreachMode = check.EffectiveMode,
                    CreditLimit = check.CreditLimit,
                    ExistingBalance = check.ExistingBalance,
                    NewCreditAmount = check.NewCreditAmount,
                    ProjectedBalance = check.ProjectedBalance,
                    Deviation = check.Deviation,
                    AlreadyOverLimit = check.AlreadyOverLimit
                },
                ct: ct);
            return;
        }

        if (check.OwnerDirectOverride)
        {
            await _auditWriter.WriteAsync(
                branchId: branchId,
                action: "sales.credit_limit_overridden",
                entityType: "customer",
                entityId: check.CustomerId.Value.ToString(),
                changes: new
                {
                    SaleId = saleId,
                    InvoiceNumber = invoiceNumber,
                    CustomerName = check.CustomerName,
                    BreachMode = check.EffectiveMode,
                    CreditLimit = check.CreditLimit,
                    ExistingBalance = check.ExistingBalance,
                    NewCreditAmount = check.NewCreditAmount,
                    ProjectedBalance = check.ProjectedBalance,
                    Deviation = check.Deviation,
                    AlreadyOverLimit = check.AlreadyOverLimit,
                    OwnerDirectOverride = true,
                    ApproverUserId = check.ApproverUserId
                },
                ct: ct);
            return;
        }

        if (check.ApprovalRequestId.HasValue)
        {
            await _auditWriter.WriteAsync(
                branchId: branchId,
                action: "sales.credit_limit_approval_used",
                entityType: "customer",
                entityId: check.CustomerId.Value.ToString(),
                changes: new
                {
                    SaleId = saleId,
                    InvoiceNumber = invoiceNumber,
                    CustomerName = check.CustomerName,
                    BreachMode = check.EffectiveMode,
                    ApprovalRequestId = check.ApprovalRequestId.Value,
                    RequesterUserId = check.RequesterUserId,
                    RequesterDeviceId = check.RequesterDeviceId,
                    ApproverUserId = check.ApproverUserId,
                    ApproverDeviceId = check.ApproverDeviceId,
                    ApprovalDecidedAt = check.ApprovalDecidedAt,
                    ApprovedProjectedBalance = check.ApprovedProjectedBalance,
                    CreditLimit = check.CreditLimit,
                    ExistingBalance = check.ExistingBalance,
                    NewCreditAmount = check.NewCreditAmount,
                    ProjectedBalance = check.ProjectedBalance,
                    Deviation = check.Deviation,
                    AlreadyOverLimit = check.AlreadyOverLimit
                },
                ct: ct);
        }
    }

    private async Task<ApprovalRequest> VerifyCreditLimitApprovalAsync(
        Guid approvalRequestId,
        Guid customerId,
        decimal projectedBalance,
        CancellationToken ct)
    {
        var approval = await _db.Set<ApprovalRequest>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == approvalRequestId && a.TenantId == _scope.TenantId, ct);

        if (approval is null
            || approval.OperationType != ApprovalOperationTypes.CreditLimitBreach
            || approval.Decision != ApprovalDecision.Approved
            || approval.RequesterUserId != _scope.UserId
            || !approval.ApproverUserId.HasValue
            || approval.ApproverUserId.Value == approval.RequesterUserId
            || !await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, approval.ApproverUserId.Value, ct))
        {
            throw new DomainValidationException(
                "credit_limit_approval_required",
                $"A valid owner-approved {ApprovalOperationTypes.CreditLimitBreach} request for the current user is required (REQUIRE_OWNER_APPROVAL).");
        }

        if (!approval.EntityType.Equals("Customer", StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParse(approval.EntityId, out var approvedCustomerId)
            || approvedCustomerId != customerId)
        {
            throw new DomainValidationException(
                "credit_limit_approval_required",
                "The credit-limit approval request does not match this customer (REQUIRE_OWNER_APPROVAL).");
        }

        var alreadyUsed = await _db.Set<Sale>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(s => s.TenantId == _scope.TenantId
                && s.Status != SaleStatus.Voided
                && s.CreditLimitApprovalRequestId == approvalRequestId, ct);

        if (alreadyUsed)
        {
            throw new DomainValidationException(
                "credit_limit_approval_already_used",
                "This credit-limit approval request has already been used on a completed sale.");
        }

        if (!approval.RequestedValue.HasValue || projectedBalance > approval.RequestedValue.Value)
        {
            throw new DomainValidationException(
                "credit_limit_approval_required",
                $"Approved credit balance ceiling ({(approval.RequestedValue.HasValue ? approval.RequestedValue.Value.ToString("F2") : "missing")}) does not cover the projected balance of {projectedBalance:F2} (REQUIRE_OWNER_APPROVAL).");
        }

        return approval;
    }
}
