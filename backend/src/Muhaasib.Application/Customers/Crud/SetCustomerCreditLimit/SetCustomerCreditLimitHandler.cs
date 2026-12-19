using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Customers.Crud.SetCustomerCreditLimit;

public class SetCustomerCreditLimitHandler : IRequestHandler<SetCustomerCreditLimitCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;

    public SetCustomerCreditLimitHandler(IAppDbContext db, IAccessScope scope, IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
    }

    public async Task Handle(SetCustomerCreditLimitCommand request, CancellationToken ct)
    {
        var customer = await _db.Set<Customer>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == request.Id, ct);

        if (customer == null)
        {
            throw new DomainValidationException("customer_not_found", $"Customer '{request.Id}' was not found.");
        }

        var previousLimit = customer.CreditLimit;
        var previousMode = customer.CreditLimitBreachMode;

        customer.SetCreditLimit(request.CreditLimit);
        // null/omitted preserves existing override; empty/whitespace clears back to global default.
        if (request.CreditLimitBreachMode is not null)
        {
            customer.SetCreditLimitBreachMode(request.CreditLimitBreachMode);
        }

        await _audit.WriteAsync(
            branchId: null,
            action: "customer.credit_limit_updated",
            entityType: "customer",
            entityId: customer.Id.ToString(),
            changes: new
            {
                previousCreditLimit = previousLimit,
                creditLimit = customer.CreditLimit,
                previousCreditLimitBreachMode = previousMode,
                creditLimitBreachMode = customer.CreditLimitBreachMode
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
    }
}
