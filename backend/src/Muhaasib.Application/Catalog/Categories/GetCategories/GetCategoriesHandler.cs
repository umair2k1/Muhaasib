using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Application.Catalog.Categories.GetCategories;

public class GetCategoriesHandler : IRequestHandler<GetCategoriesQuery, IReadOnlyList<CategoryDto>>
{
    private readonly IAppDbContext _db;

    public GetCategoriesHandler(IAppDbContext db) => _db = db;

    public async Task<IReadOnlyList<CategoryDto>> Handle(GetCategoriesQuery request, CancellationToken ct)
    {
        var query = _db.Set<ProductCategory>().AsNoTracking();

        if (request.IsActive.HasValue)
        {
            query = query.Where(c => c.IsActive == request.IsActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = $"%{request.Search.Trim().ToLowerInvariant()}%";
            query = query.Where(c => EF.Functions.Like(c.Name.ToLower(), search));
        }

        return await query
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(
                c.Id,
                c.Name,
                c.Description,
                c.IsActive,
                c.Attributes
                    .OrderBy(a => a.SortOrder)
                    .ThenBy(a => a.Name)
                    .Select(a => new CategoryAttributeDto(
                        a.Id,
                        a.Key,
                        a.Name,
                        a.DataType,
                        a.IsRequired,
                        a.Unit,
                        a.AllowedValues,
                        a.SortOrder))
                    .ToList()))
            .ToListAsync(ct);
    }
}
