using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.OfflineSync.GetOfflineQueueLimits;

public record GetOfflineQueueLimitsQuery(Guid? BranchId = null) : IRequest<OfflineQueueLimitsDto>, IReadOnlyRequest;