using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Reporting.DayEndClosing;

public record GetDayEndClosingReportQuery(Guid BranchId, DateOnly Date)
    : IRequest<DayEndClosingReportDto>, IReportingRequest;

public class GetDayEndClosingReportHandler
    : IRequestHandler<GetDayEndClosingReportQuery, DayEndClosingReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetDayEndClosingReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<DayEndClosingReportDto> Handle(GetDayEndClosingReportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (!_scope.AllBranches && !_scope.BranchIds.Contains(request.BranchId))
            throw new DomainException("forbidden", "You do not have access to this branch.");

        var branch = await _db.Set<Branch>()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.Id == request.BranchId, ct)
            ?? throw new DomainValidationException("branch_not_found", $"Branch '{request.BranchId}' was not found.");

        var canManageWasooli = await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.WasooliManage, ct);
        var canCollectWasooli = canManageWasooli || await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.WasooliCollect, ct);
        var canViewLiabilities = await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.LiabilitiesManage, ct);

        return await DayEndCashCalculator.BuildFullReportAsync(
            _db,
            _scope.TenantId,
            branch,
            request.Date,
            ct,
            canManageWasooli: canManageWasooli,
            restrictedWorkerUserId: !canManageWasooli && canCollectWasooli ? _scope.UserId : null,
            canViewLiabilities: canViewLiabilities);
    }
}
