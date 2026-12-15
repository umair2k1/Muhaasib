using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Approvals.GetApprovalRequestById;

public class GetApprovalRequestByIdHandler : IRequestHandler<GetApprovalRequestByIdQuery, ApprovalRequestDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetApprovalRequestByIdHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<ApprovalRequestDto> Handle(GetApprovalRequestByIdQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var item = await _db.Set<ApprovalRequest>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.Id && x.TenantId == _scope.TenantId, ct);

        if (item is null)
            throw new DomainValidationException("approval_not_found", $"Approval request '{request.Id}' was not found.");

        if (!_scope.IsOwner && item.RequesterUserId != _scope.UserId)
            throw new DomainException("forbidden", "You do not have permission to view this approval request.");

        return await ApprovalQueryHelper.MapOneAsync(_db, item, ct);
    }
}
