using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Approvals.GetApprovalRequests;

public record GetApprovalRequestsQuery(
    string? Decision = null,
    string? OperationType = null,
    Guid? BranchId = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<ApprovalRequestDto>>, IReadOnlyRequest;
