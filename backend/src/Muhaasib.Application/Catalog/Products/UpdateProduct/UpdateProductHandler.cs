using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.UpdateProduct;

public class UpdateProductHandler : IRequestHandler<UpdateProductCommand>
{
    private readonly IAppDbContext _db;

    public UpdateProductHandler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task Handle(UpdateProductCommand request, CancellationToken ct)
    {
        var product = await _db.Set<Product>().FirstOrDefaultAsync(p => p.Id == request.Id, ct);
        if (product == null)
        {
            throw new DomainException("product_not_found", $"Product '{request.Id}' was not found.");
        }

        if (request.Name != null)
        {
            product.Rename(request.Name);
        }

        if (request.Category != null)
        {
            product.SetCategory(request.Category);
        }

        if (request.HsnCode != null)
        {
            product.SetHsnCode(string.IsNullOrWhiteSpace(request.HsnCode) ? null : request.HsnCode.Trim());
        }

        if (request.IsTaxable.HasValue)
        {
            product.SetTaxable(request.IsTaxable.Value);
        }

        if (request.SellPrice.HasValue || request.PurchasePrice.HasValue || request.GstRate.HasValue)
        {
            product.UpdatePricing(
                request.SellPrice ?? product.SellPrice,
                request.PurchasePrice ?? product.PurchasePrice,
                request.GstRate ?? product.GstRate);
        }

        if (request.Description != null)
        {
            product.UpdateDescription(request.Description);
        }

        if (request.IsActive.HasValue)
        {
            if (request.IsActive.Value)
            {
                product.Activate();
            }
            else
            {
                product.Deactivate();
            }
        }

        await _db.SaveChangesAsync(ct);
    }
}
