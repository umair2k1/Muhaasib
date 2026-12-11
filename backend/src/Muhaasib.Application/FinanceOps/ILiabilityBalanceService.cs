namespace Muhaasib.Application.FinanceOps;

public interface ILiabilityBalanceService
{
    Task<decimal> GetCurrentBalanceAsync(Guid liabilityId, CancellationToken ct);
}
