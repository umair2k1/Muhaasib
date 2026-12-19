using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.Crud.SetCustomerCreditLimit;

public record SetCustomerCreditLimitCommand(
    Guid Id,
    decimal? CreditLimit,
    string? CreditLimitBreachMode = null) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "settings:manage";
}
