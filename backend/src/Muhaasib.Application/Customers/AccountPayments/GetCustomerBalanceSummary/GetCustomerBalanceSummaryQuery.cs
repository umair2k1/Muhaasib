using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;

public record GetCustomerBalanceSummaryQuery(Guid CustomerId) : IRequest<CustomerBalanceSummaryDto>, IRepeatableReadRequest;

public record CustomerBranchBalanceDto(
    Guid BranchId,
    string BranchName,
    decimal TotalDebits,
    decimal TotalCredits,
    decimal NetBalance,
    decimal OutstandingBalance,
    decimal UnpaidBillsBalance,
    decimal UnallocatedPayments,
    decimal UnpaidUdhaariBalance = 0m);

public record CustomerBalanceSummaryDto(
    Guid CustomerId,
    decimal TotalDebits,
    decimal TotalCredits,
    decimal NetBalance,
    decimal OutstandingBalance,
    decimal UnpaidBillsBalance,
    decimal UnallocatedPayments,
    decimal? CreditLimit,
    decimal? AvailableCredit,
    bool IsOverLimit,
    bool IsReconciled,
    IReadOnlyList<CustomerBranchBalanceDto> BranchBalances,
    string? CreditLimitBreachMode = null,
    string EffectiveCreditLimitBreachMode = Muhaasib.Domain.Customers.CreditLimitBreachMode.Default,
    decimal SavingsSettledAmount = 0m,
    decimal UnpaidUdhaariBalance = 0m);
