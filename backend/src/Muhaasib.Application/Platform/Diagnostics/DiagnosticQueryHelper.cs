using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Diagnostics;

internal sealed record DiagnosticFilterCriteria(
    string? CorrelationId,
    string? OperationId,
    string? DeviceId,
    Guid? UserId,
    string? Module,
    string? Severity,
    string? Source,
    DateTimeOffset? From,
    DateTimeOffset? To,
    string? Search);

internal static class DiagnosticQueryHelper
{
    public const int MaxExportEntries = 5000;
    public const int MaxWindowEntries = 5000;

    public static readonly IReadOnlySet<string> ValidSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "all", "server", "client"
    };

    public static async Task<(IReadOnlyList<DiagnosticLogEntryDto> Entries, int TotalCount)> FetchAsync(
        IAppDbContext db,
        IAccessScope scope,
        DiagnosticFilterCriteria criteria,
        int skip,
        int take,
        CancellationToken ct)
    {
        var source = NormalizeSource(criteria.Source);
        var includeServer = source is "all" or "server";
        var includeClient = source is "all" or "client";

        var normalizedCorrelation = Normalize(criteria.CorrelationId);
        var normalizedOperation = Normalize(criteria.OperationId);
        var normalizedDevice = Normalize(criteria.DeviceId);
        var normalizedModule = Normalize(criteria.Module);
        var normalizedSeverity = Normalize(criteria.Severity) is { } sev
            ? DiagnosticLogLevel.Normalize(sev)
            : null;
        var normalizedSearch = Normalize(criteria.Search);
        var fromUtc = criteria.From?.ToUniversalTime();
        var toUtc = criteria.To?.ToUniversalTime();

        var fetchLimit = Math.Min(skip + take, MaxWindowEntries);

        int serverCount = 0;
        var serverRows = new List<DiagnosticLogEntry>();
        if (includeServer)
        {
            var serverQuery = db.Set<DiagnosticLogEntry>()
                .AsNoTracking()
                .Where(e => e.TenantId == scope.TenantId);

            if (normalizedCorrelation is not null)
            {
                var term = normalizedCorrelation.ToLowerInvariant();
                serverQuery = serverQuery.Where(e => e.CorrelationId != null && e.CorrelationId.ToLower().Contains(term));
            }
            if (normalizedOperation is not null)
            {
                var term = normalizedOperation.ToLowerInvariant();
                serverQuery = serverQuery.Where(e => e.OperationId != null && e.OperationId.ToLower().Contains(term));
            }
            if (normalizedDevice is not null)
            {
                var term = normalizedDevice.ToLowerInvariant();
                serverQuery = serverQuery.Where(e => e.DeviceId != null && e.DeviceId.ToLower().Contains(term));
            }
            if (criteria.UserId.HasValue)
            {
                serverQuery = serverQuery.Where(e => e.UserId == criteria.UserId.Value);
            }
            if (normalizedModule is not null)
            {
                var term = normalizedModule.ToLowerInvariant();
                serverQuery = serverQuery.Where(e => e.Module != null && e.Module.ToLower().Contains(term));
            }
            if (normalizedSeverity is not null)
            {
                serverQuery = serverQuery.Where(e => e.Severity == normalizedSeverity);
            }
            if (fromUtc.HasValue)
            {
                serverQuery = serverQuery.Where(e => e.OccurredAt >= fromUtc.Value);
            }
            if (toUtc.HasValue)
            {
                serverQuery = serverQuery.Where(e => e.OccurredAt <= toUtc.Value);
            }
            if (normalizedSearch is not null)
            {
                var term = normalizedSearch.ToLowerInvariant();
                serverQuery = serverQuery.Where(e =>
                    e.Message.ToLower().Contains(term)
                    || (e.ErrorCode != null && e.ErrorCode.ToLower().Contains(term))
                    || (e.Action != null && e.Action.ToLower().Contains(term))
                    || (e.Endpoint != null && e.Endpoint.ToLower().Contains(term)));
            }

            serverCount = await serverQuery.CountAsync(ct);
            if (serverCount > 0 && fetchLimit > 0)
            {
                serverRows = await serverQuery
                    .OrderByDescending(e => e.OccurredAt)
                    .ThenByDescending(e => e.Id)
                    .Take(fetchLimit)
                    .ToListAsync(ct);
            }
        }

        int clientCount = 0;
        var clientRows = new List<ClientDiagnosticReport>();
        if (includeClient)
        {
            var clientQuery = db.Set<ClientDiagnosticReport>()
                .AsNoTracking()
                .Where(r => r.TenantId == scope.TenantId);

            if (normalizedCorrelation is not null)
            {
                var term = normalizedCorrelation.ToLowerInvariant();
                clientQuery = clientQuery.Where(r => r.CorrelationId != null && r.CorrelationId.ToLower().Contains(term));
            }
            if (normalizedOperation is not null)
            {
                var term = normalizedOperation.ToLowerInvariant();
                clientQuery = clientQuery.Where(r => r.OperationId != null && r.OperationId.ToLower().Contains(term));
            }
            if (normalizedDevice is not null)
            {
                var term = normalizedDevice.ToLowerInvariant();
                clientQuery = clientQuery.Where(r => r.DeviceId != null && r.DeviceId.ToLower().Contains(term));
            }
            if (criteria.UserId.HasValue)
            {
                clientQuery = clientQuery.Where(r => r.UserId == criteria.UserId.Value);
            }
            if (normalizedModule is not null)
            {
                var term = normalizedModule.ToLowerInvariant();
                clientQuery = clientQuery.Where(r => r.Module.ToLower().Contains(term));
            }
            if (normalizedSeverity is not null)
            {
                clientQuery = clientQuery.Where(r => r.Severity == normalizedSeverity);
            }
            if (fromUtc.HasValue)
            {
                clientQuery = clientQuery.Where(r => r.OccurredAt >= fromUtc.Value);
            }
            if (toUtc.HasValue)
            {
                clientQuery = clientQuery.Where(r => r.OccurredAt <= toUtc.Value);
            }
            if (normalizedSearch is not null)
            {
                var term = normalizedSearch.ToLowerInvariant();
                clientQuery = clientQuery.Where(r =>
                    r.Message.ToLower().Contains(term)
                    || (r.ErrorCode != null && r.ErrorCode.ToLower().Contains(term))
                    || (r.Action != null && r.Action.ToLower().Contains(term))
                    || r.Category.ToLower().Contains(term));
            }

            clientCount = await clientQuery.CountAsync(ct);
            if (clientCount > 0 && fetchLimit > 0)
            {
                clientRows = await clientQuery
                    .OrderByDescending(r => r.OccurredAt)
                    .ThenByDescending(r => r.Id)
                    .Take(fetchLimit)
                    .ToListAsync(ct);
            }
        }

        var totalCount = serverCount + clientCount;
        if (totalCount == 0 || take <= 0)
        {
            return (Array.Empty<DiagnosticLogEntryDto>(), totalCount);
        }

        var userIds = serverRows.Select(r => r.UserId)
            .Concat(clientRows.Select(r => r.UserId))
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var userNames = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<User>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.TenantId == scope.TenantId && userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var merged = new List<DiagnosticLogEntryDto>(serverRows.Count + clientRows.Count);
        foreach (var e in serverRows)
        {
            merged.Add(MapServerEntry(e, userNames));
        }
        foreach (var r in clientRows)
        {
            merged.Add(MapClientReport(r, userNames));
        }

        var pageItems = merged
            .OrderByDescending(x => x.OccurredAt)
            .ThenByDescending(x => x.Id)
            .Skip(skip)
            .Take(take)
            .ToList();

        return (pageItems, totalCount);
    }

    public static string NormalizeSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return "all";
        return source.Trim().ToLowerInvariant();
    }

    public static string? Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DiagnosticLogEntryDto MapServerEntry(
        DiagnosticLogEntry e,
        IReadOnlyDictionary<Guid, string> userNames)
    {
        string? displayName = e.UserId.HasValue && userNames.TryGetValue(e.UserId.Value, out var name)
            ? name
            : null;

        return new DiagnosticLogEntryDto(
            Id: e.Id,
            Source: "server",
            OccurredAt: e.OccurredAt,
            Severity: e.Severity,
            Category: e.Endpoint is not null ? "http" : "log",
            CorrelationId: e.CorrelationId,
            OperationId: e.OperationId,
            UserId: e.UserId,
            UserDisplayName: displayName,
            DeviceId: e.DeviceId,
            BranchId: null,
            AppVersion: e.AppVersion,
            BackendVersion: e.BackendVersion,
            Module: LogRedactor.RedactDiagnosticsNullableText(e.Module, 64),
            Action: LogRedactor.RedactDiagnosticsNullableText(e.Action, 128),
            Endpoint: LogRedactor.RedactDiagnosticsNullableText(e.Endpoint, 256),
            Method: e.Method,
            StatusCode: e.StatusCode,
            ErrorCode: LogRedactor.RedactDiagnosticsNullableText(e.ErrorCode, 128),
            SyncState: e.SyncState,
            RetryCount: e.RetryCount,
            Message: LogRedactor.RedactDiagnosticsText(e.Message),
            Exception: LogRedactor.RedactDiagnosticsNullableText(e.Exception, 2000),
            StackTrace: LogRedactor.RedactDiagnosticsNullableText(e.StackTrace, 8000),
            MetadataJson: LogRedactor.RedactDiagnosticsJson(e.PropertiesJson));
    }

    private static DiagnosticLogEntryDto MapClientReport(
        ClientDiagnosticReport r,
        IReadOnlyDictionary<Guid, string> userNames)
    {
        string? displayName = r.UserId.HasValue && userNames.TryGetValue(r.UserId.Value, out var name)
            ? name
            : null;

        return new DiagnosticLogEntryDto(
            Id: r.Id,
            Source: "client",
            OccurredAt: r.OccurredAt,
            Severity: r.Severity,
            Category: LogRedactor.RedactDiagnosticsNullableText(r.Category, 64),
            CorrelationId: r.CorrelationId,
            OperationId: r.OperationId,
            UserId: r.UserId,
            UserDisplayName: displayName,
            DeviceId: r.DeviceId,
            BranchId: r.BranchId,
            AppVersion: r.AppVersion,
            BackendVersion: null,
            Module: LogRedactor.RedactDiagnosticsNullableText(r.Module, 64),
            Action: LogRedactor.RedactDiagnosticsNullableText(r.Action, 128),
            Endpoint: null,
            Method: null,
            StatusCode: null,
            ErrorCode: LogRedactor.RedactDiagnosticsNullableText(r.ErrorCode, 128),
            SyncState: r.SyncState,
            RetryCount: r.RetryCount,
            Message: LogRedactor.RedactDiagnosticsText(r.Message),
            Exception: null,
            StackTrace: LogRedactor.RedactDiagnosticsNullableText(r.StackTrace, 8000),
            MetadataJson: LogRedactor.RedactDiagnosticsJson(r.MetadataJson));
    }
}
