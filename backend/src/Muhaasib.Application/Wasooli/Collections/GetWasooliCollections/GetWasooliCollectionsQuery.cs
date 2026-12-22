using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Collections.GetWasooliCollections;

public record GetWasooliCollectionsQuery(
    Guid? WorkerUserId = null,
    Guid? CustomerId = null,
    Guid? BranchId = null,
    string? Source = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<WasooliCollectionDto>>, IReadOnlyRequest, IRequiresAnyPermission
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
}

public class GetWasooliCollectionsHandler
    : IRequestHandler<GetWasooliCollectionsQuery, PagedResult<WasooliCollectionDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetWasooliCollectionsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<WasooliCollectionDto>> Handle(
        GetWasooliCollectionsQuery request,
        CancellationToken ct)
    {
        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);

        Guid? effectiveWorkerId = request.WorkerUserId;
        if (!isManager)
        {
            if (request.WorkerUserId.HasValue && request.WorkerUserId.Value != _scope.UserId)
                throw new DomainException("forbidden", "Workers can only view their own collections.");
            effectiveWorkerId = _scope.UserId;
        }

        var query = _db.Set<WasooliCollection>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == _scope.TenantId);

        if (effectiveWorkerId.HasValue)
            query = query.Where(c => c.WorkerUserId == effectiveWorkerId.Value);
        if (request.CustomerId.HasValue)
            query = query.Where(c => c.CustomerId == request.CustomerId.Value);
        if (request.BranchId.HasValue)
            query = query.Where(c => c.BranchId == request.BranchId.Value);
        if (request.FromDate.HasValue)
            query = query.Where(c => c.CollectionDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            query = query.Where(c => c.CollectionDate <= request.ToDate.Value);
        if (!string.IsNullOrWhiteSpace(request.Source))
        {
            if (!WasooliCollectionSource.TryNormalize(request.Source, out var canonicalSource))
                throw new DomainValidationException("invalid_wasooli_source", $"Unknown collection source '{request.Source}'.");
            query = query.Where(c => c.Source == canonicalSource);
        }

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(c => c.CollectionDate)
            .ThenByDescending(c => c.CreatedAt)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue))
            .Take(pageSize)
            .ToListAsync(ct);

        if (rows.Count == 0)
            return new PagedResult<WasooliCollectionDto>(Array.Empty<WasooliCollectionDto>(), total, page, pageSize);

        var userNames = await WasooliHelper.LoadUserNamesAsync(
            _db, _scope.TenantId, rows.SelectMany(r => new[] { r.WorkerUserId, r.EnteredByUserId }), ct);
        var branchNames = await WasooliHelper.LoadBranchNamesAsync(
            _db, _scope.TenantId, rows.Select(r => r.BranchId), ct);
        var customers = await WasooliHelper.LoadCustomersMapAsync(
            _db, _scope.TenantId, rows.Select(r => r.CustomerId), ct);

        var workerIds = rows.Select(r => r.WorkerUserId).Distinct().ToList();
        var cashByWorker = await _db.Set<WorkerCashLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && workerIds.Contains(e.WorkerUserId))
            .GroupBy(e => e.WorkerUserId)
            .Select(g => new { WorkerUserId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
            .ToDictionaryAsync(x => x.WorkerUserId, x => x.Balance, ct);

        var customerIds = rows.Select(r => r.CustomerId).Distinct().ToList();
        var balanceByCustomer = await _db.Set<Domain.Customers.CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && customerIds.Contains(e.CustomerId))
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
            .ToDictionaryAsync(x => x.CustomerId, x => Math.Max(0m, x.Balance), ct);

        var items = rows.Select(c => new WasooliCollectionDto(
            c.Id,
            c.CustomerAccountPaymentId,
            c.AssignmentId,
            c.CustomerId,
            customers.TryGetValue(c.CustomerId, out var cust) ? cust.Name : string.Empty,
            c.BranchId,
            branchNames.GetValueOrDefault(c.BranchId, string.Empty),
            c.WorkerUserId,
            userNames.GetValueOrDefault(c.WorkerUserId, string.Empty),
            c.EnteredByUserId,
            userNames.GetValueOrDefault(c.EnteredByUserId, string.Empty),
            c.Source,
            c.Amount,
            c.PaymentMode,
            c.IsCash,
            c.CollectionDate,
            c.Reference,
            c.Notes,
            c.DeviceId,
            c.OperationId,
            c.CreatedAt,
            cashByWorker.GetValueOrDefault(c.WorkerUserId, 0m),
            balanceByCustomer.GetValueOrDefault(c.CustomerId, 0m))).ToList();

        return new PagedResult<WasooliCollectionDto>(items, total, page, pageSize);
    }
}
