using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.OfflineSync.SetOfflineQueueLimits;

public record SetOfflineQueueLimitsCommand(
    OfflineQueueLimitRuleDto Default,
    IReadOnlyList<OfflineQueueScopedLimitDto> Scoped)
    : IRequest<OfflineQueueLimitsDto>, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "settings.offline_queue_limits.set";
    public bool IdempotencyRequired => false;
}