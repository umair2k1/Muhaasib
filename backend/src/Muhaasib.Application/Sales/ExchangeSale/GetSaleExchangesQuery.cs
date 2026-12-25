using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.ExchangeSale;

public record GetSaleExchangesQuery(Guid SaleId) : IRequest<IReadOnlyList<SaleExchangeDto>>, IRepeatableReadRequest;

public record SaleExchangeItemDto(
    Guid Id,
    Guid OriginalSaleItemId,
    Guid? ProductId,
    decimal Qty,
    decimal ReturnAmount,
    bool IsDamaged);

public record SaleExchangeDto(
    Guid Id,
    Guid OriginalSaleId,
    Guid ReplacementSaleId,
    Guid ReturnBranchId,
    decimal ReturnAmount,
    decimal ReplacementAmount,
    decimal NetDifference,
    string Direction,
    decimal SettlementAmount,
    string? SettlementPaymentMode,
    string Reason,
    DateTimeOffset CreatedAt,
    IReadOnlyList<SaleExchangeItemDto> Items);

public class GetSaleExchangesHandler : IRequestHandler<GetSaleExchangesQuery, IReadOnlyList<SaleExchangeDto>>
{
    private readonly IAppDbContext _db;

    public GetSaleExchangesHandler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<SaleExchangeDto>> Handle(GetSaleExchangesQuery request, CancellationToken ct)
    {
        var exchanges = await _db.Set<SaleExchange>()
            .AsNoTracking()
            .Include(e => e.Items)
            .Where(e => e.OriginalSaleId == request.SaleId || e.ReplacementSaleId == request.SaleId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);

        return exchanges.Select(e => new SaleExchangeDto(
            e.Id,
            e.OriginalSaleId,
            e.ReplacementSaleId,
            e.ReturnBranchId,
            e.ReturnAmount,
            e.ReplacementAmount,
            e.NetDifference,
            e.Direction,
            e.SettlementAmount,
            e.SettlementPaymentMode,
            e.Reason,
            e.CreatedAt,
            e.Items.Select(i => new SaleExchangeItemDto(
                i.Id,
                i.OriginalSaleItemId,
                i.ProductId,
                i.Qty,
                i.ReturnAmount,
                i.IsDamaged)).ToList()
        )).ToList();
    }
}
