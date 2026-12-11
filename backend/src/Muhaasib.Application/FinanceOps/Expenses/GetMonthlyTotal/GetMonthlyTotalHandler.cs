using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.Expenses.GetMonthlyTotal;

public class GetMonthlyTotalHandler : IRequestHandler<GetMonthlyTotalQuery, MonthlyExpenseTotalDto>
{
    private readonly IAppDbContext _db;
    private readonly IBusinessClock _clock;

    public GetMonthlyTotalHandler(IAppDbContext db, IBusinessClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<MonthlyExpenseTotalDto> Handle(GetMonthlyTotalQuery request, CancellationToken ct)
    {
        var today = _clock.BusinessDate;
        var year = request.Year ?? today.Year;
        var month = request.Month ?? today.Month;

        var firstDay = new DateOnly(year, month, 1);
        var lastDay = firstDay.AddMonths(1).AddDays(-1);

        var query = _db.Set<Expense>().AsNoTracking()
            .Where(e => e.ExpenseDate >= firstDay && e.ExpenseDate <= lastDay);

        if (request.BranchId.HasValue)
        {
            query = query.Where(e => e.BranchId == request.BranchId.Value);
        }

        var total = await query.SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        return new MonthlyExpenseTotalDto(year, month, total);
    }
}
