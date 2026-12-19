using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;

namespace Muhaasib.Application.Settings.GetCreditLimitPolicy;

public record GetCreditLimitPolicyQuery : IRequest<CreditLimitPolicyDto>, IReadOnlyRequest;
