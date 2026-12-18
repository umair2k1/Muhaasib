using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

public record GetStockCountByIdQuery(Guid SessionId)
    : IRequest<StockCountSessionDto>, IRequiresPermission
{
    public string RequiredPermission => "inventory:read";
}

public class GetStockCountByIdHandler : IRequestHandler<GetStockCountByIdQuery, StockCountSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetStockCountByIdHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<StockCountSessionDto> Handle(GetStockCountByIdQuery request, CancellationToken ct)
    {
        var session = await _db.Set<StockCountSession>()
            .AsNoTracking()
            .Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("stock_count_not_found", "Stock count session not found.");

        return await StockCountLoader.BuildSessionDtoAsync(_db, _scope.TenantId, session, ct);
    }
}
