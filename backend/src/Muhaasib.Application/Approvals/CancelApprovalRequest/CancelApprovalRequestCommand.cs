using MediatR;

namespace Muhaasib.Application.Approvals.CancelApprovalRequest;

public record CancelApprovalRequestCommand(
    Guid Id,
    string? Comment = null,
    uint? ExpectedRowVersion = null) : IRequest<ApprovalRequestDto>;
