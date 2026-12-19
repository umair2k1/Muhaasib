using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Customers.Crud.UpdateCustomerProfile;

public class UpdateCustomerProfileHandler : IRequestHandler<UpdateCustomerProfileCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public UpdateCustomerProfileHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task Handle(UpdateCustomerProfileCommand request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new DomainValidationException("customer_name_required", "Customer name is required.");
        }

        var customer = await _db.Set<Customer>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == request.Id, ct);

        if (customer == null)
        {
            throw new DomainValidationException("customer_not_found", $"Customer '{request.Id}' was not found.");
        }

        customer.UpdateProfile(request.Name, request.Phone?.Trim(), request.Gstin?.Trim());
        if (request.Address is not null)
        {
            customer.SetAddress(request.Address);
        }
        if (request.Labels is not null)
        {
            customer.SetLabels(request.Labels);
        }
        await _db.SaveChangesAsync(ct);
    }
}
