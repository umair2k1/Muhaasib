using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.Expenses.CreateExpense;

public class CreateExpenseHandler : IRequestHandler<CreateExpenseCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateExpenseHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<Guid> Handle(CreateExpenseCommand request, CancellationToken ct)
    {
        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        var expense = Expense.Create(
            _scope.TenantId,
            branchId,
            request.Description,
            request.Amount,
            request.Category,
            request.ExpenseDate,
            request.Notes,
            _scope.UserId,
            deviceId: deviceId,
            operationId: operationId);

        await _db.Set<Expense>().AddAsync(expense, ct);
        await _db.SaveChangesAsync(ct);

        return expense.Id;
    }
}
