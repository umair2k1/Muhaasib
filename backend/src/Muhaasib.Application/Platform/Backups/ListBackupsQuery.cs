using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Backups;

public sealed record ListBackupsQuery(
    string? Cadence = null,
    string? Status = null,
    int Limit = 50) : IRequest<IReadOnlyList<BackupRecordDto>>, IRequiresOwner, IReadOnlyRequest;

public sealed class ListBackupsValidator : AbstractValidator<ListBackupsQuery>
{
    public ListBackupsValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
        RuleFor(x => x.Cadence)
            .Must(c => string.IsNullOrWhiteSpace(c) || BackupCadence.All.Any(a => string.Equals(a, c.Trim(), StringComparison.OrdinalIgnoreCase)))
            .WithMessage("Cadence must be Daily, Weekly, or Manual.");
        RuleFor(x => x.Status)
            .Must(s => string.IsNullOrWhiteSpace(s)
                       || string.Equals(s.Trim(), BackupStatus.Succeeded, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(s.Trim(), BackupStatus.Failed, StringComparison.OrdinalIgnoreCase))
            .WithMessage("Status must be Succeeded or Failed.");
    }
}

public sealed class ListBackupsHandler : IRequestHandler<ListBackupsQuery, IReadOnlyList<BackupRecordDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;

    public ListBackupsHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
    }

    public async Task<IReadOnlyList<BackupRecordDto>> Handle(ListBackupsQuery request, CancellationToken ct)
    {
        var tenantId = _scope.TenantId;
        var currentDeviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);

        var query = _db.Set<BackupRecord>()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId);

        if (!string.IsNullOrWhiteSpace(request.Cadence))
        {
            var cadence = BackupCadence.Normalize(request.Cadence);
            query = query.Where(b => b.Cadence == cadence);
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = string.Equals(request.Status.Trim(), BackupStatus.Succeeded, StringComparison.OrdinalIgnoreCase)
                ? BackupStatus.Succeeded
                : BackupStatus.Failed;
            query = query.Where(b => b.Status == status);
        }

        var records = await query
            .OrderByDescending(b => b.CompletedAt)
            .Take(request.Limit)
            .ToListAsync(ct);

        var ids = records.Select(r => r.Id).ToArray();
        var receipts = ids.Length == 0
            ? new List<BackupDeliveryReceipt>()
            : await _db.Set<BackupDeliveryReceipt>()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId && ids.Contains(r.BackupRecordId))
                .ToListAsync(ct);

        var countByBackup = receipts
            .GroupBy(r => r.BackupRecordId)
            .ToDictionary(g => g.Key, g => g.Count());
        var downloadedByMe = string.IsNullOrWhiteSpace(currentDeviceId)
            ? new HashSet<Guid>()
            : receipts
                .Where(r => string.Equals(r.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.BackupRecordId)
                .ToHashSet();

        return records
            .Select(r => BackupPackageHelper.ToDto(
                r,
                downloadedByMe.Contains(r.Id),
                countByBackup.GetValueOrDefault(r.Id, 0)))
            .ToList();
    }
}
