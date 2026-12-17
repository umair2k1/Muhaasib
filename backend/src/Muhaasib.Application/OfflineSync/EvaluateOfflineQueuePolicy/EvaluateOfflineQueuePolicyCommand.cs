using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.OfflineSync.EvaluateOfflineQueuePolicy;

public record EvaluateOfflineQueuePolicyCommand(
    string OperationId,
    Guid? BranchId = null,
    decimal PendingValue = 0m,
    int PendingCount = 0,
    DateTimeOffset? OfflineSince = null) : IRequest<OfflineQueuePolicyDecisionDto>, IReadOnlyRequest;