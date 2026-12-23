using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Backups;

public sealed record RunBackupNowCommand(string Cadence = BackupCadence.Manual)
    : IRequest<BackupRecordDto>, IRequiresOwner, IHighImpactOperation, IOnlineOnlyOperation, IIdempotentRequest
{
    public string RequiredPermission => "settings:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "platform.backups.run";
    public bool IdempotencyRequired => false;
}

public sealed class RunBackupNowValidator : AbstractValidator<RunBackupNowCommand>
{
    public RunBackupNowValidator()
    {
        RuleFor(x => x.Cadence)
            .Must(c => !string.IsNullOrWhiteSpace(c) && BackupCadence.All.Any(a => string.Equals(a, c.Trim(), StringComparison.OrdinalIgnoreCase)))
            .WithMessage("Cadence must be Daily, Weekly, or Manual.");
    }
}

public sealed class RunBackupNowHandler : IRequestHandler<RunBackupNowCommand, BackupRecordDto>
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IBackupArtifactService _backupService;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly ICorrelationContextAccessor _correlation;

    public RunBackupNowHandler(
        IAppDbContext db,
        IAuditWriter audit,
        IBackupArtifactService backupService,
        IAccessScope scope,
        IClientRequestContext clientContext,
        ICorrelationContextAccessor correlation)
    {
        _db = db;
        _audit = audit;
        _backupService = backupService;
        _scope = scope;
        _clientContext = clientContext;
        _correlation = correlation;
    }

    public Task<BackupRecordDto> Handle(RunBackupNowCommand request, CancellationToken ct)
    {
        var cadence = BackupCadence.Normalize(request.Cadence);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        return _backupService.CreateEncryptedBackupInCurrentTransactionAsync(
            _db,
            _audit,
            _scope.TenantId,
            cadence,
            triggeredByUserId: _scope.UserId,
            triggeredByDeviceId: deviceId,
            correlationId: _correlation.CorrelationId,
            ct: ct);
    }
}
