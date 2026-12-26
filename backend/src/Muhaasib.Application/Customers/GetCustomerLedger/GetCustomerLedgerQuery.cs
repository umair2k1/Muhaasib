using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.GetCustomerLedger;

public record GetCustomerLedgerQuery(
    Guid CustomerId,
    int Page = 1,
    int PageSize = 50,
    Guid? BranchId = null) : IRequest<PagedResult<CustomerLedgerEntryDto>>, IReadOnlyRequest;

public record CustomerLedgerEntryDto(
    long Id,
    string EntryType,
    decimal Debit,
    decimal Credit,
    Guid? BranchId,
    string? BranchName,
    DateOnly EntryDate,
    string? RefId,
    Guid? SaleId = null,
    DateTimeOffset? CreatedAt = null,
    Guid? CustomerUdhaariId = null,
    string? UdhaariType = null,
    string? UdhaariNumber = null,
    bool IsUdhaariReversed = false);
