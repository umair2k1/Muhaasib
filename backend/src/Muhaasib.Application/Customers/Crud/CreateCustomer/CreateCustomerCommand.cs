using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.Crud.CreateCustomer;

public record CreateCustomerCommand(
    string Name,
    string? Phone = null,
    string? Gstin = null,
    string? Address = null,
    IReadOnlyList<string>? Labels = null) : IRequest<Guid>, IRequiresPermission, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "customers.create";
    public bool IdempotencyRequired => false;
}
