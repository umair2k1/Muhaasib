using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;

namespace Muhaasib.Application.Approvals.ApproveApprovalRequest;

public class ApproveApprovalRequestHandler : IRequestHandler<ApproveApprovalRequestCommand, ApprovalRequestDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public ApproveApprovalRequestHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
    }

    public Task<ApprovalRequestDto> Handle(ApproveApprovalRequestCommand request, CancellationToken ct) =>
        ApprovalDecisionHelper.DecideAsync(
            _db, _scope, _clock, _clientContext, _audit,
            request.Id, approve: true, request.Comment, request.IsOffline, request.ExpectedRowVersion, ct);
}
