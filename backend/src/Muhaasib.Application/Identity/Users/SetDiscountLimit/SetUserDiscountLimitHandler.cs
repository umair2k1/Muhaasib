using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Users.SetDiscountLimit;

public class SetUserDiscountLimitHandler : IRequestHandler<SetUserDiscountLimitCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;

    public SetUserDiscountLimitHandler(IAppDbContext db, IAccessScope scope, IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
    }

    public async Task Handle(SetUserDiscountLimitCommand request, CancellationToken ct)
    {
        if (!await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct))
        {
            throw new DomainException("forbidden", "Only owners can configure per-worker discount limits.");
        }

        var targetUser = await _db.Set<User>()
            .FirstOrDefaultAsync(u => u.Id == request.UserId && u.TenantId == _scope.TenantId, ct);
        if (targetUser is null)
        {
            throw new DomainException("user_not_found", $"User '{request.UserId}' was not found.");
        }

        var oldPercent = targetUser.MaxDiscountPercent;
        var oldAmount = targetUser.MaxDiscountAmount;

        targetUser.SetDiscountLimits(request.MaxDiscountPercent, request.MaxDiscountAmount);

        await _audit.WriteAsync(
            branchId: null,
            action: "user_discount_limit_updated",
            entityType: "User",
            entityId: targetUser.Id.ToString(),
            changes: new
            {
                OldMaxDiscountPercent = oldPercent,
                NewMaxDiscountPercent = targetUser.MaxDiscountPercent,
                OldMaxDiscountAmount = oldAmount,
                NewMaxDiscountAmount = targetUser.MaxDiscountAmount
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
    }
}
