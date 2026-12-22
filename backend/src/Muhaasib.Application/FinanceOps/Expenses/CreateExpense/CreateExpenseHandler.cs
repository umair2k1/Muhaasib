using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.FinanceOps.ExpenseCategories;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.Expenses.CreateExpense;

public class CreateExpenseHandler : IRequestHandler<CreateExpenseCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateExpenseHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<Guid> Handle(CreateExpenseCommand request, CancellationToken ct)
    {
        var category = await ExpenseCategoryResolver.ResolveActiveAsync(
            _db,
            _scope.TenantId,
            request.CategoryId,
            request.Category,
            ct);

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;
        if (branchId.HasValue)
        {
            await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId.Value, request.ExpenseDate, ct);
        }
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, request.PaymentMode, branchId, ct);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var normalizedAmount = Money.Round2(request.Amount);

        var approvedCheck = await ApprovalThresholdHelper.EnsureThresholdSatisfiedAsync(
            _db,
            _scope,
            ApprovalOperationTypes.ExpenseThreshold,
            normalizedAmount,
            branchId,
            expectedEntityType: "Expense",
            expectedEntityId: null,
            request.ApprovalRequestId,
            isAlreadyUsedAsync: approvalId => _db.Set<Expense>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(e => e.TenantId == _scope.TenantId && e.ApprovalRequestId == approvalId, ct),
            requiredErrorCode: "expense_approval_required",
            alreadyUsedErrorCode: "expense_approval_already_used",
            ct);

        var expense = Expense.Create(
            _scope.TenantId,
            branchId,
            request.Description,
            normalizedAmount,
            category.Name,
            request.ExpenseDate,
            request.Notes,
            _scope.UserId,
            createdAt: _clock.UtcNow,
            deviceId: deviceId,
            operationId: operationId,
            categoryId: category.Id,
            paymentMode: request.PaymentMode,
            paymentAccountId: request.PaymentAccountId,
            approvalRequestId: approvedCheck?.Approval.Id);

        await _db.Set<Expense>().AddAsync(expense, ct);
        await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
            _db, _scope.TenantId, expense.PaymentAccountId, branchId,
            isInflow: false, expense.Amount, expense.ExpenseDate,
            "Expense", expense.Id.ToString(), expense.Description,
            _scope.UserId, deviceId, operationId, expense.CreatedAt, ct);

        if (approvedCheck is not null)
        {
            await _audit.WriteAsync(
                branchId: branchId,
                action: "expense.threshold_approval_used",
                entityType: "Expense",
                entityId: expense.Id.ToString(),
                changes: ApprovalThresholdHelper.BuildApprovalAuditPayload("Expense", expense.Id, expense.Amount, approvedCheck),
                ct: ct);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_expenses_approval_request_id"))
        {
            throw new DomainValidationException(
                "expense_approval_already_used",
                "This ExpenseThreshold approval request has already been used.");
        }

        return expense.Id;
    }
}
