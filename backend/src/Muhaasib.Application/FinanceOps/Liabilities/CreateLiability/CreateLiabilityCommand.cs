using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.FinanceOps.Liabilities.CreateLiability;

public record CreateLiabilityCommand(
    string Title,
    string Type,
    string? LenderName,
    decimal TotalPrincipal,
    DateOnly? DueDate,
    string? Notes) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "liabilities:manage";
}
