using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.Crud.GetCustomerById;

public record GetCustomerByIdQuery(Guid Id) : IRequest<CustomerDetailDto>, IReadOnlyRequest;

public record CustomerDetailDto(
    Guid Id,
    string Name,
    string? Phone,
    string? Gstin,
    decimal TotalPurchases,
    decimal? CreditLimit,
    decimal CurrentCreditBalance,
    DateTimeOffset CreatedAt,
    string? Address = null,
    IReadOnlyList<string>? Labels = null,
    string? CreditLimitBreachMode = null,
    string EffectiveCreditLimitBreachMode = Muhaasib.Domain.Customers.CreditLimitBreachMode.Default);
