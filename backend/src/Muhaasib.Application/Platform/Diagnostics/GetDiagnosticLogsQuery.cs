using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Diagnostics;

public record GetDiagnosticLogsQuery(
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
    int Page = 1,
    int PageSize = 50)
    : IRequest<DiagnosticLogsPageDto>, IReadOnlyRequest, IRequiresOwner;

public sealed class GetDiagnosticLogsValidator : AbstractValidator<GetDiagnosticLogsQuery>
{
    public GetDiagnosticLogsValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
        RuleFor(x => x)
            .Must(x => (long)x.Page * x.PageSize <= DiagnosticQueryHelper.MaxWindowEntries)
            .WithMessage($"Requested page exceeds maximum window of {DiagnosticQueryHelper.MaxWindowEntries} entries. Narrow the time range or filters.");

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

public sealed class GetDiagnosticLogsHandler
    : IRequestHandler<GetDiagnosticLogsQuery, DiagnosticLogsPageDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IDiagnosticLogQueue _logQueue;

    public GetDiagnosticLogsHandler(
        IAppDbContext db,
        IAccessScope scope,
        IDiagnosticLogQueue logQueue)
    {
        _db = db;
        _scope = scope;
        _logQueue = logQueue;
    }

    public async Task<DiagnosticLogsPageDto> Handle(GetDiagnosticLogsQuery request, CancellationToken ct)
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

        var skip = (request.Page - 1) * request.PageSize;
        var (items, totalCount) = await DiagnosticQueryHelper.FetchAsync(
            _db, _scope, criteria, skip, request.PageSize, ct);

        return new DiagnosticLogsPageDto(
            Items: items,
            TotalCount: totalCount,
            Page: request.Page,
            PageSize: request.PageSize,
            HasMore: skip + items.Count < totalCount);
    }
}
