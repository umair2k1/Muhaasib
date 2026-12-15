using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Approvals.CreateApprovalRequest;

public record CreateApprovalRequestCommand(
    string OperationType,
    string EntityType,
    string? EntityId = null,
    Guid? BranchId = null,
    decimal? RequestedValue = null,
    decimal? BaselineValue = null,
    string? RequestReason = null,
    string? MetadataJson = null,
    bool IsOffline = false) : IRequest<ApprovalRequestDto>, IOnlineOnlyOperation;
