using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Customers.Crud.GetCustomerById;

public class GetCustomerByIdHandler : IRequestHandler<GetCustomerByIdQuery, CustomerDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAccessScope _scope;

    public GetCustomerByIdHandler(
        IAppDbContext db,
        ICustomerLedgerService ledgerService,
        IAccessScope scope)
    {
        _db = db;
        _ledgerService = ledgerService;
        _scope = scope;
    }

    public async Task<CustomerDetailDto> Handle(GetCustomerByIdQuery request, CancellationToken ct)
    {
        var customer = await _db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == request.Id, ct);

        if (customer == null)
        {
            throw new DomainValidationException("customer_not_found", $"Customer '{request.Id}' was not found.");
        }

        var balance = await _ledgerService.GetConsolidatedBalanceAsync(customer.Id, ct);
        var globalDefault = await CreditLimitPolicySupport.LoadDefaultModeAsync(_db, _scope.TenantId, ct);
        var effectiveMode = CreditLimitBreachMode.ResolveEffective(customer.CreditLimitBreachMode, globalDefault);

        return new CustomerDetailDto(
            customer.Id,
            customer.Name,
            customer.Phone,
            customer.Gstin,
            customer.TotalPurchases,
            customer.CreditLimit,
            balance,
            customer.CreatedAt,
            customer.Address,
            customer.Labels.ToArray(),
            customer.CreditLimitBreachMode,
            effectiveMode);
    }
}
