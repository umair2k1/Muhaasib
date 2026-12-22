using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.FinanceOps.ExpenseCategories;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.Expenses.CreateExpense;

public class CreateExpenseHandler : IRequestHandler<CreateExpenseCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateExpenseHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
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
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        var expense = Expense.Create(
            _scope.TenantId,
            branchId,
            request.Description,
            request.Amount,
            category.Name,
            request.ExpenseDate,
            request.Notes,
            _scope.UserId,
            createdAt: _clock.UtcNow,
            deviceId: deviceId,
            operationId: operationId,
            categoryId: category.Id,
            paymentMode: request.PaymentMode,
            paymentAccountId: request.PaymentAccountId);

        await _db.Set<Expense>().AddAsync(expense, ct);
        await _db.SaveChangesAsync(ct);

        return expense.Id;
    }
}
