using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Approvals.GetApprovalRequestById;

public record GetApprovalRequestByIdQuery(Guid Id) : IRequest<ApprovalRequestDto>, IReadOnlyRequest;
