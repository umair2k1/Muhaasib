using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.Anonymize;

public record AnonymizeCustomerCommand(Guid CustomerId) : IRequest, IHighImpactOperation
{
    public string RequiredPermission => "settings:manage";
}
