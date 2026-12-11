using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.FinanceOps.Liabilities.RecordRepayment;

public record RecordRepaymentCommand(
    Guid LiabilityId,
    decimal Amount,
    string PaymentMode,
    DateOnly PaymentDate,
    string? Notes = null) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "liabilities:manage";
}
