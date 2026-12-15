using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.FinanceOps.Liabilities.CreateLiability;

public record CreateLiabilityCommand(
    string Title,
    string Type,
    string? LenderName,
    decimal TotalPrincipal,
    DateOnly? DueDate,
    string? Notes) : IRequest<Guid>, IRequiresPermission, IIdempotentRequest
{
    public string RequiredPermission => "liabilities:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "liabilities.create";
    public bool IdempotencyRequired => false;
}
