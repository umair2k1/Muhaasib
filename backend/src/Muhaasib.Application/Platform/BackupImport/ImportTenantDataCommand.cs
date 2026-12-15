using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform.BackupExport;

namespace Muhaasib.Application.Platform.BackupImport;

public record ImportTenantDataCommand(TenantBackupDto Backup)
    : IRequest<ImportResultDto>, IRequiresPermission, IHighImpactOperation, IRequiresOwner, IIdempotentRequest
{
    public string RequiredPermission => "settings:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "tenant.import";
    public bool IdempotencyRequired => true;
}

public record ImportResultDto(bool Success, Dictionary<string, int> RecordCounts, string? ErrorMessage);
