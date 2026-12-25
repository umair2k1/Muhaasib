using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Suppliers.CreateSupplier;

public class CreateSupplierHandler : IRequestHandler<CreateSupplierCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public CreateSupplierHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<Guid> Handle(CreateSupplierCommand request, CancellationToken ct)
    {
        var supplier = Supplier.Create(
            _scope.TenantId,
            request.Name,
            request.Phone,
            request.Address,
            request.BrandOrCategory,
            request.Notes,
            gstin: request.Gstin);

        await _db.Set<Supplier>().AddAsync(supplier, ct);
        await _db.SaveChangesAsync(ct);
        return supplier.Id;
    }
}
