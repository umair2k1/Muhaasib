using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Cash;

public record GetInternalTransfersQuery(
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    Guid? AccountId = null,
    Guid? BranchId = null)
    : IRequest<IReadOnlyList<InternalTransferDto>>, IReportingRequest;

public class GetInternalTransfersHandler
    : IRequestHandler<GetInternalTransfersQuery, IReadOnlyList<InternalTransferDto>>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetInternalTransfersHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<InternalTransferDto>> Handle(
        GetInternalTransfersQuery request,
        CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var query = _db.Set<InternalTransfer>()
            .AsNoTracking()
            .Where(t => t.TenantId == _scope.TenantId);

        if (request.FromDate.HasValue)
            query = query.Where(t => t.TransferDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            query = query.Where(t => t.TransferDate <= request.ToDate.Value);
        if (request.AccountId.HasValue)
            query = query.Where(t => t.FromAccountId == request.AccountId.Value || t.ToAccountId == request.AccountId.Value);

        if (!_scope.AllBranches)
        {
            query = query.Where(t =>
                (t.FromBranchId.HasValue && _scope.BranchIds.Contains(t.FromBranchId.Value))
                || (t.ToBranchId.HasValue && _scope.BranchIds.Contains(t.ToBranchId.Value))
                || (!t.FromBranchId.HasValue && !t.ToBranchId.HasValue));
        }

        if (request.BranchId.HasValue)
        {
            query = query.Where(t => t.FromBranchId == request.BranchId.Value || t.ToBranchId == request.BranchId.Value);
        }

        var rows = await query
            .OrderByDescending(t => t.TransferDate)
            .ThenByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        return await CashHelper.MapTransferDtosAsync(_db, _scope.TenantId, rows, ct);
    }
}

public record GetInternalTransferByIdQuery(Guid TransferId)
    : IRequest<InternalTransferDto>, IReportingRequest;

public class GetInternalTransferByIdHandler
    : IRequestHandler<GetInternalTransferByIdQuery, InternalTransferDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetInternalTransferByIdHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<InternalTransferDto> Handle(GetInternalTransferByIdQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var transfer = await _db.Set<InternalTransfer>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TenantId == _scope.TenantId && t.Id == request.TransferId, ct)
            ?? throw new DomainValidationException("internal_transfer_not_found", $"Internal transfer '{request.TransferId}' was not found.");

        if (!_scope.AllBranches)
        {
            var canSee = (transfer.FromBranchId.HasValue && _scope.BranchIds.Contains(transfer.FromBranchId.Value))
                || (transfer.ToBranchId.HasValue && _scope.BranchIds.Contains(transfer.ToBranchId.Value))
                || (!transfer.FromBranchId.HasValue && !transfer.ToBranchId.HasValue);
            if (!canSee)
                throw new DomainException("forbidden", "You do not have access to this internal transfer.");
        }

        var dtos = await CashHelper.MapTransferDtosAsync(_db, _scope.TenantId, new[] { transfer }, ct);
        return dtos[0];
    }
}
