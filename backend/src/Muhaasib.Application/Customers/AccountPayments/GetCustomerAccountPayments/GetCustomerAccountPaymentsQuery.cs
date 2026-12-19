using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.AccountPayments.GetCustomerAccountPayments;

public record GetCustomerAccountPaymentsQuery(
    Guid CustomerId,
    Guid? BranchId = null,
    bool UnallocatedOnly = false,
    int Page = 1,
    int PageSize = 50) : IRequest<CustomerPaymentsOverviewDto>, IReadOnlyRequest;

public record CustomerAccountPaymentDto(
    Guid Id,
    Guid CustomerId,
    Guid BranchId,
    string BranchName,
    decimal Amount,
    decimal AllocatedAmount,
    decimal UnallocatedAmount,
    string PaymentMode,
    DateOnly PaymentDate,
    string? Reference,
    string? Notes,
    Guid ReceivedBy,
    DateTimeOffset CreatedAt,
    IReadOnlyList<CustomerPaymentAllocationDto> Allocations);

public record CustomerPaymentsOverviewDto(
    Guid CustomerId,
    decimal TotalAccountPayments,
    decimal TotalAllocated,
    decimal TotalUnallocated,
    PagedResult<CustomerAccountPaymentDto> Payments);
