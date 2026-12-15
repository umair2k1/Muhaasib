using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Approvals.RejectApprovalRequest;

public record RejectApprovalRequestCommand(
    Guid Id,
    string? Comment = null,
    bool IsOffline = false) : IRequest<ApprovalRequestDto>, IRequiresOwner, IOnlineOnlyOperation;
