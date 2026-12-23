using System.Text;
using System.Text.Json;
using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Diagnostics;

public record ExportDiagnosticsBundleQuery(
    string? CorrelationId = null,
    string? OperationId = null,
    string? DeviceId = null,
    Guid? UserId = null,
    string? Module = null,
    string? Severity = null,
    string? Source = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? Search = null,
    int Limit = 1000)
    : IRequest<DiagnosticsExportFileResult>, IReadOnlyRequest, IRequiresOwner;

public sealed class ExportDiagnosticsBundleValidator : AbstractValidator<ExportDiagnosticsBundleQuery>
{
    public ExportDiagnosticsBundleValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, DiagnosticQueryHelper.MaxExportEntries);

        RuleFor(x => x.Source)
            .Must(s => string.IsNullOrWhiteSpace(s) || DiagnosticQueryHelper.ValidSources.Contains(s.Trim()))
            .WithMessage("Source must be 'all', 'server', or 'client'.");

        RuleFor(x => x.Severity)
            .Must(s => string.IsNullOrWhiteSpace(s) || IsSupportedSeverity(s))
            .WithMessage("Severity must be one of: Verbose, Debug, Information, Warning, Error, Critical, Fatal.");

        RuleFor(x => x)
            .Must(x => !x.From.HasValue || !x.To.HasValue || x.From.Value <= x.To.Value)
            .WithMessage("'from' timestamp must be less than or equal to 'to' timestamp.");

        RuleFor(x => x.CorrelationId).MaximumLength(128);
        RuleFor(x => x.OperationId).MaximumLength(128);
        RuleFor(x => x.DeviceId).MaximumLength(128);
        RuleFor(x => x.Module).MaximumLength(64);
        RuleFor(x => x.Search).MaximumLength(200);
    }

    private static bool IsSupportedSeverity(string severity)
    {
        var trimmed = severity.Trim();
        return DiagnosticLogLevel.All.Contains(trimmed)
            || string.Equals(trimmed, "Info", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Warn", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class ExportDiagnosticsBundleHandler
    : IRequestHandler<ExportDiagnosticsBundleQuery, DiagnosticsExportFileResult>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly string BackendVersion =
        typeof(ExportDiagnosticsBundleHandler).Assembly.GetName().Version?.ToString() ?? "1.0.0";

    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IDiagnosticLogQueue _logQueue;
    private readonly IBusinessClock _clock;

    public ExportDiagnosticsBundleHandler(
        IAppDbContext db,
        IAccessScope scope,
        IDiagnosticLogQueue logQueue,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _logQueue = logQueue;
        _clock = clock;
    }

    public async Task<DiagnosticsExportFileResult> Handle(ExportDiagnosticsBundleQuery request, CancellationToken ct)
    {
        await _logQueue.FlushAsync(ct);

        var criteria = new DiagnosticFilterCriteria(
            request.CorrelationId,
            request.OperationId,
            request.DeviceId,
            request.UserId,
            request.Module,
            request.Severity,
            request.Source,
            request.From,
            request.To,
            request.Search);

        var (entries, totalCount) = await DiagnosticQueryHelper.FetchAsync(
            _db, _scope, criteria, skip: 0, take: request.Limit, ct);

        var exportedAt = _clock.UtcNow;
        var bundle = new DiagnosticsExportBundleDto(
            ExportedAt: exportedAt,
            ExportedByUserId: _scope.UserId,
            TenantId: _scope.TenantId,
            BackendVersion: BackendVersion,
            Redacted: true,
            Truncated: totalCount > entries.Count,
            EntryCount: entries.Count,
            TotalMatchingCount: totalCount,
            Filters: new DiagnosticsExportFiltersDto(
                DiagnosticQueryHelper.Normalize(request.CorrelationId),
                DiagnosticQueryHelper.Normalize(request.OperationId),
                DiagnosticQueryHelper.Normalize(request.DeviceId),
                request.UserId,
                DiagnosticQueryHelper.Normalize(request.Module),
                DiagnosticQueryHelper.Normalize(request.Severity),
                DiagnosticQueryHelper.NormalizeSource(request.Source),
                request.From?.ToUniversalTime(),
                request.To?.ToUniversalTime(),
                DiagnosticQueryHelper.Normalize(request.Search),
                request.Limit),
            Entries: entries);

        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(bundle, JsonOptions));
        var fileName = $"muhaasib-diagnostics-{exportedAt:yyyyMMdd-HHmmss}.json";
        return new DiagnosticsExportFileResult(bytes, fileName, "application/json; charset=utf-8");
    }
}
