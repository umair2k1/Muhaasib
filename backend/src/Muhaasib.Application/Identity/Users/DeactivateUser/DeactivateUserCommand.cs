using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Users.DeactivateUser;

public record DeactivateUserCommand(Guid UserId) : IRequest, IHighImpactOperation
{
    public string RequiredPermission => "users:manage";
}
