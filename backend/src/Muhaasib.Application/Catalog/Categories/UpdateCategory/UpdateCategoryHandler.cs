using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Categories.UpdateCategory;

public class UpdateCategoryHandler : IRequestHandler<UpdateCategoryCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly TimeProvider _clock;

    public UpdateCategoryHandler(IAppDbContext db, IAccessScope scope, TimeProvider clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task Handle(UpdateCategoryCommand request, CancellationToken ct)
    {
        var category = await _db.Set<ProductCategory>()
            .Include(c => c.Attributes)
            .FirstOrDefaultAsync(c => c.Id == request.Id && c.TenantId == _scope.TenantId, ct);

        if (category == null)
        {
            throw new DomainException("category_not_found", $"Category '{request.Id}' was not found.");
        }

        if (request.Name != null)
        {
            var normalizedName = request.Name.Trim();
            var nameTaken = await _db.Set<ProductCategory>()
                .AnyAsync(c => c.TenantId == _scope.TenantId && c.Id != category.Id && c.Name.ToLower() == normalizedName.ToLower(), ct);
            if (nameTaken)
            {
                throw new DomainException("category_name_taken", $"Category '{normalizedName}' already exists.");
            }

            category.Rename(normalizedName);
            var linkedProducts = await _db.Set<Product>()
                .Where(p => p.TenantId == _scope.TenantId && p.CategoryId == category.Id)
                .ToListAsync(ct);
            foreach (var p in linkedProducts)
            {
                p.SetCategory(category.Name, category.Id);
            }
        }

        if (request.Description != null)
        {
            category.UpdateDescription(request.Description);
        }

        if (request.IsActive.HasValue)
        {
            if (request.IsActive.Value) category.Activate();
            else category.Deactivate();
        }

        if (request.Attributes != null)
        {
            var existingAttrs = await _db.Set<CategoryAttribute>()
                .Where(a => a.CategoryId == category.Id)
                .ToListAsync(ct);
            if (existingAttrs.Count > 0)
            {
                _db.Set<CategoryAttribute>().RemoveRange(existingAttrs);
            }

            var now = _clock.GetUtcNow();
            var specs = request.Attributes.Select((a, idx) => new CategoryAttributeSpec(
                a.Key ?? string.Empty,
                a.Name,
                a.DataType,
                a.IsRequired,
                a.Unit,
                a.AllowedValues,
                a.SortOrder == 0 ? idx : a.SortOrder));
            category.ReplaceAttributes(specs, now);
            foreach (var attr in category.Attributes)
            {
                await _db.Set<CategoryAttribute>().AddAsync(attr, ct);
            }
        }

        await _db.SaveChangesAsync(ct);
    }
}
