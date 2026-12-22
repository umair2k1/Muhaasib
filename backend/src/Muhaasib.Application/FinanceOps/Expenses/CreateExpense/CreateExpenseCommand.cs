using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.FinanceOps.Expenses.CreateExpense;

public record CreateExpenseCommand(
    string Description,
    decimal Amount,
    string? Category,
    DateOnly ExpenseDate,
    Guid? BranchId = null,
    string? Notes = null,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    Guid? CategoryId = null,
    Guid? ApprovalRequestId = null) : IRequest<Guid>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "expenses:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "expenses.create";
    public bool IdempotencyRequired => false;
}
