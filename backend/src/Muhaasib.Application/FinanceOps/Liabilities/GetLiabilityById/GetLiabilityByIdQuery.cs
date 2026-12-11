using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.FinanceOps.Liabilities.GetLiabilityById;

public record GetLiabilityByIdQuery(Guid Id) : IRequest<LiabilityDto>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => "liabilities:manage";
}
