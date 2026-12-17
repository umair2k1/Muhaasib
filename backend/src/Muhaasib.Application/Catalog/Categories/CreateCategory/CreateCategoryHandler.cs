using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Categories.CreateCategory;

public class CreateCategoryHandler : IRequestHandler<CreateCategoryCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly TimeProvider _clock;

    public CreateCategoryHandler(IAppDbContext db, IAccessScope scope, TimeProvider clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<Guid> Handle(CreateCategoryCommand request, CancellationToken ct)
    {
        var normalizedName = request.Name.Trim();
        var exists = await _db.Set<ProductCategory>()
            .AnyAsync(c => c.TenantId == _scope.TenantId && c.Name.ToLower() == normalizedName.ToLower(), ct);
        if (exists)
        {
            throw new DomainException("category_name_taken", $"Category '{normalizedName}' already exists.");
        }

        var now = _clock.GetUtcNow();
        var category = ProductCategory.Create(_scope.TenantId, normalizedName, request.Description, now);
        if (request.Attributes is { Count: > 0 })
        {
            var specs = request.Attributes.Select((a, idx) => new CategoryAttributeSpec(
                a.Key ?? string.Empty,
                a.Name,
                a.DataType,
                a.IsRequired,
                a.Unit,
                a.AllowedValues,
                a.SortOrder == 0 ? idx : a.SortOrder));
            category.ReplaceAttributes(specs, now);
        }

        await _db.Set<ProductCategory>().AddAsync(category, ct);
        await _db.SaveChangesAsync(ct);
        return category.Id;
    }
}
