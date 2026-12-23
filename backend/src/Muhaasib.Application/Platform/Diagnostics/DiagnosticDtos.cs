namespace Muhaasib.Application.Platform.Diagnostics;

public record DiagnosticLogEntryDto(
    Guid Id,
    string Source,
    DateTimeOffset OccurredAt,
    string Severity,
    string? Category,
    string? CorrelationId,
    string? OperationId,
    Guid? UserId,
    string? UserDisplayName,
    string? DeviceId,
    Guid? BranchId,
    string? AppVersion,
    string? BackendVersion,
    string? Module,
    string? Action,
    string? Endpoint,
    string? Method,
    int? StatusCode,
    string? ErrorCode,
    string? SyncState,
    int? RetryCount,
    string Message,
    string? Exception,
    string? StackTrace,
    string? MetadataJson);

public record DiagnosticLogsPageDto(
    IReadOnlyList<DiagnosticLogEntryDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasMore);

public record DiagnosticsExportFiltersDto(
    string? CorrelationId,
    string? OperationId,
    string? DeviceId,
    Guid? UserId,
    string? Module,
    string? Severity,
    string? Source,
    DateTimeOffset? From,
    DateTimeOffset? To,
    string? Search,
    int Limit);

public record DiagnosticsExportBundleDto(
    DateTimeOffset ExportedAt,
    Guid ExportedByUserId,
    Guid TenantId,
    string BackendVersion,
    bool Redacted,
    bool Truncated,
    int EntryCount,
    int TotalMatchingCount,
    DiagnosticsExportFiltersDto Filters,
    IReadOnlyList<DiagnosticLogEntryDto> Entries);

public record DiagnosticsExportFileResult(
    byte[] Content,
    string FileName,
    string ContentType);
