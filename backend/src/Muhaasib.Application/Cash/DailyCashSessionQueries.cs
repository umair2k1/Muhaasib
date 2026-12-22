using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Cash;

public record GetDailyCashSessionsQuery(
    Guid? BranchId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    string? Status = null)
    : IRequest<IReadOnlyList<DailyCashSessionDto>>, IReportingRequest;

public class GetDailyCashSessionsHandler
    : IRequestHandler<GetDailyCashSessionsQuery, IReadOnlyList<DailyCashSessionDto>>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetDailyCashSessionsHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<DailyCashSessionDto>> Handle(
        GetDailyCashSessionsQuery request,
        CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var query = _db.Set<DailyCashSession>()
            .AsNoTracking()
            .Where(s => s.TenantId == _scope.TenantId);

        if (!_scope.AllBranches)
            query = query.Where(s => _scope.BranchIds.Contains(s.BranchId));
        if (request.BranchId.HasValue)
            query = query.Where(s => s.BranchId == request.BranchId.Value);
        if (request.FromDate.HasValue)
            query = query.Where(s => s.BusinessDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            query = query.Where(s => s.BusinessDate <= request.ToDate.Value);
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!DailyCashSessionStatus.TryNormalize(request.Status, out var canonical))
                throw new DomainValidationException("invalid_cash_session_status", $"Unknown session status '{request.Status}'.");
            query = query.Where(s => s.Status == canonical);
        }

        var rows = await query
            .OrderByDescending(s => s.BusinessDate)
            .ThenBy(s => s.BranchId)
            .ToListAsync(ct);

        var branchIds = rows.Select(r => r.BranchId).Distinct().ToList();
        var branchNames = branchIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<Branch>()
                .AsNoTracking()
                .Where(b => b.TenantId == _scope.TenantId && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        return rows.Select(r => CashHelper.MapSessionDto(
            r,
            branchNames.TryGetValue(r.BranchId, out var bn) ? bn : string.Empty)).ToList();
    }
}

public record GetDailyCashSessionByIdQuery(Guid SessionId)
    : IRequest<DailyCashSessionDetailDto>, IReportingRequest;

public class GetDailyCashSessionByIdHandler
    : IRequestHandler<GetDailyCashSessionByIdQuery, DailyCashSessionDetailDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetDailyCashSessionByIdHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<DailyCashSessionDetailDto> Handle(GetDailyCashSessionByIdQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var session = await _db.Set<DailyCashSession>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("cash_session_not_found", $"Daily cash session '{request.SessionId}' was not found.");

        if (!_scope.AllBranches && !_scope.BranchIds.Contains(session.BranchId))
            throw new DomainException("forbidden", "You do not have access to this branch.");

        var branchName = await _db.Set<Branch>()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId && b.Id == session.BranchId)
            .Select(b => b.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var liveCalc = await DayEndCashCalculator.ComputeCashSummaryAsync(
            _db, _scope.TenantId, session.BranchId, session.BusinessDate, session.OpeningCash, ct);

        var events = await _db.Set<DailyCashSessionEvent>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.SessionId == session.Id)
            .OrderBy(e => e.Id)
            .Select(e => new DailyCashSessionEventDto(
                e.Id,
                e.EventType,
                e.OpeningCash,
                e.ExpectedClosingCash,
                e.CountedClosingCash,
                e.DiscrepancyAmount,
                e.Reason,
                e.ActorUserId,
                e.DeviceId,
                e.OperationId,
                e.CreatedAt))
            .ToListAsync(ct);

        return new DailyCashSessionDetailDto(
            CashHelper.MapSessionDto(session, branchName),
            liveCalc,
            events);
    }
}
