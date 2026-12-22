using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Assignments.GetWasooliAssignmentById;

public record GetWasooliAssignmentByIdQuery(Guid AssignmentId, int RecentPaymentsLimit = 20)
    : IRequest<WasooliAssignmentDto>, IReadOnlyRequest, IRequiresAnyPermission
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
}

public class GetWasooliAssignmentByIdHandler
    : IRequestHandler<GetWasooliAssignmentByIdQuery, WasooliAssignmentDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetWasooliAssignmentByIdHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<WasooliAssignmentDto> Handle(GetWasooliAssignmentByIdQuery request, CancellationToken ct)
    {
        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);

        var assignment = await _db.Set<WasooliAssignment>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AssignmentId, ct)
            ?? throw new DomainValidationException("wasooli_assignment_not_found", $"Wasooli assignment '{request.AssignmentId}' was not found.");

        if (!isManager && assignment.WorkerUserId != _scope.UserId)
            throw new DomainException("forbidden", "You do not have access to this wasooli assignment.");

        var limit = Math.Clamp(request.RecentPaymentsLimit, 0, 50);
        var dtos = await WasooliHelper.BuildAssignmentDtosAsync(_db, _scope.TenantId, new[] { assignment }, limit, ct);
        return dtos[0];
    }
}
