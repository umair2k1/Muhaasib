using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Catalog.Products.SetBranchSellPrice;

public class SetBranchSellPriceHandler : IRequestHandler<SetBranchSellPriceCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public SetBranchSellPriceHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task Handle(SetBranchSellPriceCommand request, CancellationToken ct)
    {
        var productExists = await _db.Set<Product>()
            .AnyAsync(p => p.Id == request.ProductId && p.TenantId == _scope.TenantId, ct);
        if (!productExists)
        {
            throw new DomainException("product_not_found", $"Product '{request.ProductId}' was not found.");
        }

        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(
            _db, _scope.TenantId, request.BranchId, ct);
        if (!branchCaps.Branch.IsActive)
        {
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        }
        if (!branchCaps.HoldsInventory)
        {
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");
        }

        var branchInventory = await _db.Set<BranchInventory>()
            .FirstOrDefaultAsync(
                bi => bi.TenantId == _scope.TenantId
                      && bi.BranchId == request.BranchId
                      && bi.ProductId == request.ProductId,
                ct);

        if (branchInventory == null)
        {
            if (!request.SellPriceOverride.HasValue)
            {
                return;
            }
            branchInventory = BranchInventory.Create(_scope.TenantId, request.BranchId, request.ProductId);
            branchInventory.SetSellPriceOverride(request.SellPriceOverride);
            await _db.Set<BranchInventory>().AddAsync(branchInventory, ct);
        }
        else
        {
            branchInventory.SetSellPriceOverride(request.SellPriceOverride);
        }

        await _db.SaveChangesAsync(ct);
    }
}
