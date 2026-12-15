using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Platform.Diagnostics;

public record ClientDiagnosticReportItem(
    string Severity,
    string Category,
    string Module,
    string Message,
    DateTimeOffset OccurredAt,
    string? Action = null,
    string? AppVersion = null,
    string? ErrorCode = null,
    string? StackTrace = null,
    string? OperationId = null,
    string? CorrelationId = null,
    string? SyncState = null,
    int? RetryCount = null,
    string? MetadataJson = null,
    Guid? BranchId = null);

public record UploadClientDiagnosticsCommand(
    IReadOnlyList<ClientDiagnosticReportItem> Reports)
    : IRequest<UploadClientDiagnosticsResult>, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "diagnostics.client_errors";
    public bool IdempotencyRequired => false;
}

public record UploadClientDiagnosticsResult(
    int AcceptedCount,
    string CorrelationId,
    IReadOnlyList<Guid> ReportIds);
