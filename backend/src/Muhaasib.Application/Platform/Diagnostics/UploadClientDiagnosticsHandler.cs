using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Platform.Diagnostics;

public sealed class UploadClientDiagnosticsHandler
    : IRequestHandler<UploadClientDiagnosticsCommand, UploadClientDiagnosticsResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly ICorrelationContextAccessor _correlation;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext _operationContext;
    private readonly ILogger<UploadClientDiagnosticsHandler> _logger;

    public UploadClientDiagnosticsHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        ICorrelationContextAccessor correlation,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IOperationContext operationContext,
        ILogger<UploadClientDiagnosticsHandler> logger)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _correlation = correlation;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
        _logger = logger;
    }

    public async Task<UploadClientDiagnosticsResult> Handle(
        UploadClientDiagnosticsCommand request,
        CancellationToken ct)
    {
        var uploadedAt = _clock.UtcNow;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var requestOperationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var defaultBranchId = _branchContext.CurrentBranchId;
        var userId = _scope.UserId == Guid.Empty ? (Guid?)null : _scope.UserId;
        var reportIds = new List<Guid>(request.Reports.Count);

        var needsBranchLookup = defaultBranchId.HasValue || request.Reports.Any(r => r.BranchId.HasValue);
        var validBranchIds = needsBranchLookup
            ? await _db.Set<Branch>().IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == _scope.TenantId)
                .Select(b => b.Id)
                .ToHashSetAsync(ct)
            : null;

        if (defaultBranchId.HasValue
            && (!_scope.HasBranchAccess(defaultBranchId.Value)
                || (validBranchIds is not null && !validBranchIds.Contains(defaultBranchId.Value))))
        {
            defaultBranchId = null;
        }

        foreach (var item in request.Reports)
        {
            var branchId = item.BranchId ?? defaultBranchId;
            if (branchId.HasValue
                && (!_scope.HasBranchAccess(branchId.Value)
                    || (validBranchIds is not null && !validBranchIds.Contains(branchId.Value))))
            {
                branchId = defaultBranchId;
            }

            var operationId = RequestAttribution.Normalize(item.OperationId) ?? requestOperationId;
            var correlationId = string.IsNullOrWhiteSpace(item.CorrelationId)
                ? _correlation.CorrelationId
                : item.CorrelationId.Trim();
            var appVersion = string.IsNullOrWhiteSpace(item.AppVersion)
                ? _clientContext.AppVersion
                : item.AppVersion.Trim();

            var entity = ClientDiagnosticReport.Create(
                _scope.TenantId,
                branchId,
                userId,
                deviceId,
                correlationId,
                operationId,
                item.Severity,
                item.Category,
                item.Module,
                item.Action,
                appVersion,
                item.ErrorCode,
                item.Message,
                item.StackTrace,
                item.SyncState ?? _clientContext.SyncState,
                item.RetryCount ?? _clientContext.RetryCount,
                item.MetadataJson,
                item.OccurredAt == default ? uploadedAt : item.OccurredAt.ToUniversalTime(),
                uploadedAt);

            await _db.Set<ClientDiagnosticReport>().AddAsync(entity, ct);
            reportIds.Add(entity.Id);

            EmitStructuredLogSafely(entity);
        }

        await _db.SaveChangesAsync(ct);

        return new UploadClientDiagnosticsResult(reportIds.Count, _correlation.CorrelationId, reportIds);
    }

    private void EmitStructuredLogSafely(ClientDiagnosticReport report)
    {
        try
        {
            using var scope = _logger.BeginScope(new Dictionary<string, object?>
            {
                ["OperationId"] = report.OperationId,
                ["DeviceId"] = report.DeviceId,
                ["AppVersion"] = report.AppVersion,
                ["Module"] = report.Module,
                ["Action"] = report.Action ?? report.Category,
                ["ErrorCode"] = report.ErrorCode,
                ["SyncState"] = report.SyncState,
                ["RetryCount"] = report.RetryCount
            });

            if (report.Severity is DiagnosticSeverity.Critical or DiagnosticSeverity.Fatal)
            {
                _logger.LogError(
                    "Client diagnostic [{Category}] {Message}",
                    report.Category,
                    report.Message);
            }
            else
            {
                _logger.LogWarning(
                    "Client diagnostic [{Category}] {Message}",
                    report.Category,
                    report.Message);
            }
        }
        catch
        {
            // Invariant 17: logging failures must never disrupt diagnostic ingestion.
        }
    }
}
