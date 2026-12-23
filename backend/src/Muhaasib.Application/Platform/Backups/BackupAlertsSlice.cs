using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Backups;

public sealed record ListBackupAlertsQuery(
    bool UnacknowledgedOnly = false,
    int Limit = 50) : IRequest<IReadOnlyList<BackupAlertDto>>, IRequiresOwner, IReadOnlyRequest;

public sealed class ListBackupAlertsValidator : AbstractValidator<ListBackupAlertsQuery>
{
    public ListBackupAlertsValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}

public sealed class ListBackupAlertsHandler : IRequestHandler<ListBackupAlertsQuery, IReadOnlyList<BackupAlertDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public ListBackupAlertsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<BackupAlertDto>> Handle(ListBackupAlertsQuery request, CancellationToken ct)
    {
        var query = _db.Set<BackupAlert>()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId);

        if (request.UnacknowledgedOnly)
            query = query.Where(a => a.AcknowledgedAt == null);

        var alerts = await query
            .OrderByDescending(a => a.OccurredAt)
            .Take(request.Limit)
            .ToListAsync(ct);

        return alerts.Select(BackupPackageHelper.ToDto).ToList();
    }
}

public sealed record AcknowledgeBackupAlertCommand(Guid AlertId)
    : IRequest<BackupAlertDto>, IRequiresOwner, IHighImpactOperation, IOnlineOnlyOperation, IIdempotentRequest
{
    public string RequiredPermission => "settings:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "platform.backups.alerts.acknowledge";
    public bool IdempotencyRequired => false;
}

public sealed class AcknowledgeBackupAlertHandler : IRequestHandler<AcknowledgeBackupAlertCommand, BackupAlertDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public AcknowledgeBackupAlertHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _clock = clock;
        _audit = audit;
    }

    public async Task<BackupAlertDto> Handle(AcknowledgeBackupAlertCommand request, CancellationToken ct)
    {
        var alert = await _db.Set<BackupAlert>()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AlertId, ct);

        if (alert is null)
            throw new DomainException("backup_alert_not_found", "Backup alert was not found.");

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        alert.Acknowledge(_scope.UserId, deviceId, _clock.UtcNow);

        await _audit.WriteAsync(
            branchId: null,
            action: "backup_alert.acknowledged",
            entityType: nameof(BackupAlert),
            entityId: alert.Id.ToString("D"),
            changes: new
            {
                alert.AlertType,
                alert.Severity,
                alert.BackupRecordId
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return BackupPackageHelper.ToDto(alert);
    }
}
