using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Approvals.ApproveApprovalRequest;

public record ApproveApprovalRequestCommand(
    Guid Id,
    string? Comment = null,
    bool IsOffline = false) : IRequest<ApprovalRequestDto>, IRequiresOwner, IOnlineOnlyOperation;
