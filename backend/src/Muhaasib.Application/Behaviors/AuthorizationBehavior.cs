using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Behaviors;

public class AuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext? _clientContext;

    public AuthorizationBehavior(IAccessScope scope, IClientRequestContext? clientContext = null)
    {
        _scope = scope;
        _clientContext = clientContext;
    }

    public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (request is IOnlineOnlyOperation && (_clientContext?.IsOfflineSync ?? false))
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                "This operation is online-only and cannot be submitted or executed from an offline queue.");
        }

        if (request is IRequiresOwner)
        {
            if (!_scope.IsAuthenticated)
                throw new DomainException("unauthenticated", "Authentication is required.");
            if (!_scope.IsOwner)
                throw new DomainException("forbidden", "This operation requires an Owner role.");
        }

        if (request is IRequiresPermission permissioned)
        {
            if (!_scope.IsAuthenticated)
                throw new DomainException("unauthenticated", "Authentication is required.");
            if (!_scope.HasPermission(permissioned.RequiredPermission))
                throw new DomainException("forbidden", $"Missing required permission: {permissioned.RequiredPermission}");
        }

        if (request is IRequiresAnyPermission anyPermissioned)
        {
            if (!_scope.IsAuthenticated)
                throw new DomainException("unauthenticated", "Authentication is required.");
            if (!anyPermissioned.RequiredAnyPermissions.Any(p => _scope.HasPermission(p)))
            {
                throw new DomainException(
                    "forbidden",
                    $"Missing required permission (one of): {string.Join(", ", anyPermissioned.RequiredAnyPermissions)}");
            }
        }

        return next();
    }
}
