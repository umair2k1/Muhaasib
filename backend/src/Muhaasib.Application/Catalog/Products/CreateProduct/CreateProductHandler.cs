using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Application.Catalog.Products.CreateProduct;

public class CreateProductHandler : IRequestHandler<CreateProductCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public CreateProductHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<Guid> Handle(CreateProductCommand request, CancellationToken ct)
    {
        var product = Product.Create(
            _scope.TenantId,
            request.Name,
            request.Category,
            request.SellPrice,
            request.PurchasePrice,
            request.GstRate,
            request.HsnCode);

        if (request.Description != null)
        {
            product.UpdateDescription(request.Description);
        }

        if (request.IsTaxable.HasValue)
        {
            product.SetTaxable(request.IsTaxable.Value);
        }

        await _db.Set<Product>().AddAsync(product, ct);
        await _db.SaveChangesAsync(ct);
        return product.Id;
    }
}
