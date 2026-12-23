using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Platform.Backups;

public sealed record TriggerRestoreDrillCommand(Guid? BackupRecordId = null)
    : IRequest<BackupDrillResultDto>, IRequiresOwner, IHighImpactOperation, IOnlineOnlyOperation, IIdempotentRequest
{
    public string RequiredPermission => "settings:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "platform.backups.drill";
    public bool IdempotencyRequired => false;
}

public sealed class TriggerRestoreDrillHandler : IRequestHandler<TriggerRestoreDrillCommand, BackupDrillResultDto>
{
    private readonly IBackupArtifactService _backupService;
    private readonly IAccessScope _scope;
    private readonly ICorrelationContextAccessor _correlation;

    public TriggerRestoreDrillHandler(
        IBackupArtifactService backupService,
        IAccessScope scope,
        ICorrelationContextAccessor correlation)
    {
        _backupService = backupService;
        _scope = scope;
        _correlation = correlation;
    }

    public Task<BackupDrillResultDto> Handle(TriggerRestoreDrillCommand request, CancellationToken ct)
        => _backupService.VerifyLatestBackupAsync(
            _scope.TenantId,
            request.BackupRecordId,
            _correlation.CorrelationId,
            ct);
}
