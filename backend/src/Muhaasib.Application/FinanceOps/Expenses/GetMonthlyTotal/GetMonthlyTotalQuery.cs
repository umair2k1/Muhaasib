using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.FinanceOps.Expenses.GetMonthlyTotal;

public record GetMonthlyTotalQuery(
    int? Year = null,
    int? Month = null,
    Guid? BranchId = null) : IRequest<MonthlyExpenseTotalDto>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => "expenses:manage";
}
