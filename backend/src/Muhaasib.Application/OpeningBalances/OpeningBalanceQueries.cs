using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.OpeningBalances;

namespace Muhaasib.Application.OpeningBalances;

public record GetOpeningBalanceStatusQuery() : IRequest<OpeningBalanceStatusDto>, IRequiresOwner, IReportingRequest;

public class GetOpeningBalanceStatusHandler : IRequestHandler<GetOpeningBalanceStatusQuery, OpeningBalanceStatusDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetOpeningBalanceStatusHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<OpeningBalanceStatusDto> Handle(GetOpeningBalanceStatusQuery request, CancellationToken ct)
    {
        var session = await _db.Set<OpeningBalanceMigrationSession>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId, ct);

        var readiness = await OpeningBalanceHelper.LoadReadinessAsync(_db, _scope.TenantId, ct);

        var batchCounts = await _db.Set<OpeningBalanceBatch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId)
            .GroupBy(b => b.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, StringComparer.OrdinalIgnoreCase, ct);

        return new OpeningBalanceStatusDto(
            session is null ? null : OpeningBalanceHelper.MapSessionDto(session),
            readiness,
            batchCounts.GetValueOrDefault(OpeningBalanceBatchStatus.Staged, 0),
            batchCounts.GetValueOrDefault(OpeningBalanceBatchStatus.Posted, 0),
            batchCounts.GetValueOrDefault(OpeningBalanceBatchStatus.Discarded, 0),
            session?.IsCompleted == true);
    }
}

public record GetOpeningBalanceBatchesQuery(string? Category = null, string? Status = null)
    : IRequest<IReadOnlyList<OpeningBalanceBatchSummaryDto>>, IRequiresOwner, IReportingRequest;

public class GetOpeningBalanceBatchesHandler
    : IRequestHandler<GetOpeningBalanceBatchesQuery, IReadOnlyList<OpeningBalanceBatchSummaryDto>>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetOpeningBalanceBatchesHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<OpeningBalanceBatchSummaryDto>> Handle(GetOpeningBalanceBatchesQuery request, CancellationToken ct)
    {
        var query = _db.Set<OpeningBalanceBatch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId);

        if (!string.IsNullOrWhiteSpace(request.Category))
        {
            var canonicalCat = OpeningBalanceCategory.NormalizeOrThrow(request.Category);
            query = query.Where(b => b.Category == canonicalCat);
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!OpeningBalanceBatchStatus.TryNormalize(request.Status, out var canonicalStatus))
                throw new DomainValidationException("invalid_opening_balance_batch", $"Invalid status filter '{request.Status}'.");
            query = query.Where(b => b.Status == canonicalStatus);
        }

        var batches = await query
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(ct);

        return batches.Select(b => OpeningBalanceHelper.MapBatchSummary(b)).ToList();
    }
}

public record GetOpeningBalanceBatchByIdQuery(Guid BatchId) : IRequest<OpeningBalanceBatchDetailDto>, IRequiresOwner, IReportingRequest;

public class GetOpeningBalanceBatchByIdHandler
    : IRequestHandler<GetOpeningBalanceBatchByIdQuery, OpeningBalanceBatchDetailDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetOpeningBalanceBatchByIdHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<OpeningBalanceBatchDetailDto> Handle(GetOpeningBalanceBatchByIdQuery request, CancellationToken ct)
    {
        var batch = await _db.Set<OpeningBalanceBatch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.Id == request.BatchId, ct)
            ?? throw new DomainValidationException("opening_balance_batch_not_found", $"Opening-balance batch '{request.BatchId}' was not found.");

        var lines = await _db.Set<OpeningBalanceStagedLine>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(l => l.TenantId == _scope.TenantId && l.BatchId == batch.Id)
            .OrderBy(l => l.LineNumber)
            .ToListAsync(ct);

        return new OpeningBalanceBatchDetailDto(
            OpeningBalanceHelper.MapBatchSummary(batch),
            lines.Select(OpeningBalanceHelper.MapLineDto).ToList());
    }
}

public record GetOpeningBalanceReconciliationQuery() : IRequest<OpeningBalanceReconciliationReportDto>, IRequiresOwner, IReportingRequest;

public class GetOpeningBalanceReconciliationHandler
    : IRequestHandler<GetOpeningBalanceReconciliationQuery, OpeningBalanceReconciliationReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetOpeningBalanceReconciliationHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public Task<OpeningBalanceReconciliationReportDto> Handle(GetOpeningBalanceReconciliationQuery request, CancellationToken ct)
        => OpeningBalanceHelper.BuildReconciliationReportAsync(_db, _scope.TenantId, ct);
}

public record GetOpeningBalanceJournalQuery(string? Category = null, Guid? BatchId = null)
    : IRequest<IReadOnlyList<OpeningBalanceJournalEntryDto>>, IRequiresOwner, IReportingRequest;

public class GetOpeningBalanceJournalHandler
    : IRequestHandler<GetOpeningBalanceJournalQuery, IReadOnlyList<OpeningBalanceJournalEntryDto>>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetOpeningBalanceJournalHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<OpeningBalanceJournalEntryDto>> Handle(GetOpeningBalanceJournalQuery request, CancellationToken ct)
    {
        var query = _db.Set<OpeningBalanceJournalEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId);

        if (!string.IsNullOrWhiteSpace(request.Category))
        {
            var canonical = OpeningBalanceCategory.NormalizeOrThrow(request.Category);
            query = query.Where(e => e.Category == canonical);
        }

        if (request.BatchId.HasValue)
        {
            query = query.Where(e => e.BatchId == request.BatchId.Value);
        }

        var entries = await query
            .OrderBy(e => e.Id)
            .ToListAsync(ct);

        return entries.Select(e => new OpeningBalanceJournalEntryDto(
            e.Id, e.SessionId, e.BatchId, e.Category, e.AccountCode, e.AccountName, e.AccountSide,
            e.Debit, e.Credit, e.EntryDate, e.SubLedgerType, e.SubLedgerRefId, e.EntityId,
            e.BranchId, e.Notes, e.RecordedByUserId, e.DeviceId, e.OperationId, e.CreatedAt)).ToList();
    }
}
