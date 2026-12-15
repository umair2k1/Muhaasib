using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Me;

public record GetMeQuery : IRequest<MeResult>, IReadOnlyRequest;

public record MeResult(
    Guid UserId,
    Guid TenantId,
    bool AllBranches,
    IReadOnlySet<Guid> BranchIds,
    IReadOnlySet<string> Permissions,
    int TokenVersion,
    bool IsOwner,
    string? DeviceId);

public class GetMeHandler : IRequestHandler<GetMeQuery, MeResult>
{
    private readonly IAccessScope _scope;

    public GetMeHandler(IAccessScope scope)
    {
        _scope = scope;
    }

    public Task<MeResult> Handle(GetMeQuery request, CancellationToken ct)
    {
        return Task.FromResult(new MeResult(
            _scope.UserId,
            _scope.TenantId,
            _scope.AllBranches,
            _scope.BranchIds,
            _scope.Permissions,
            _scope.TokenVersion,
            _scope.IsOwner,
            _scope.DeviceId));
    }
}
