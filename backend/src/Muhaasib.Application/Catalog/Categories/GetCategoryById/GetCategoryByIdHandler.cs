using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Categories.GetCategoryById;

public class GetCategoryByIdHandler : IRequestHandler<GetCategoryByIdQuery, CategoryDto>
{
    private readonly IAppDbContext _db;

    public GetCategoryByIdHandler(IAppDbContext db) => _db = db;

    public async Task<CategoryDto> Handle(GetCategoryByIdQuery request, CancellationToken ct)
    {
        var dto = await _db.Set<ProductCategory>()
            .AsNoTracking()
            .Where(c => c.Id == request.Id)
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
            .FirstOrDefaultAsync(ct);

        if (dto == null)
        {
            throw new DomainException("category_not_found", $"Category '{request.Id}' was not found.");
        }

        return dto;
    }
}
