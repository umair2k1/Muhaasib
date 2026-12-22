using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.ExpenseCategories.GetExpenseCategories;

public record GetExpenseCategoriesQuery(bool IncludeInactive = false)
    : IRequest<IReadOnlyList<ExpenseCategoryDto>>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => "expenses:manage";
}

public class GetExpenseCategoriesHandler : IRequestHandler<GetExpenseCategoriesQuery, IReadOnlyList<ExpenseCategoryDto>>
{
    private readonly IAppDbContext _db;

    public GetExpenseCategoriesHandler(IAppDbContext db) => _db = db;

    public async Task<IReadOnlyList<ExpenseCategoryDto>> Handle(GetExpenseCategoriesQuery request, CancellationToken ct)
    {
        var query = _db.Set<ExpenseCategory>().AsNoTracking();
        if (!request.IncludeInactive)
        {
            query = query.Where(c => c.IsActive);
        }

        return await query
            .OrderBy(c => c.Name)
            .Select(c => new ExpenseCategoryDto(c.Id, c.Name, c.IsActive, c.CreatedAt, c.UpdatedAt))
            .ToListAsync(ct);
    }
}
