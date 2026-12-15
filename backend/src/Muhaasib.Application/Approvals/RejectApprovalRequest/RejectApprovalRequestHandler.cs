using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;

namespace Muhaasib.Application.Approvals.RejectApprovalRequest;

public class RejectApprovalRequestHandler : IRequestHandler<RejectApprovalRequestCommand, ApprovalRequestDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public RejectApprovalRequestHandler(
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

    public Task<ApprovalRequestDto> Handle(RejectApprovalRequestCommand request, CancellationToken ct) =>
        ApprovalDecisionHelper.DecideAsync(
            _db, _scope, _clock, _clientContext, _audit,
            request.Id, approve: false, request.Comment, request.IsOffline, request.ExpectedRowVersion, ct);
}
