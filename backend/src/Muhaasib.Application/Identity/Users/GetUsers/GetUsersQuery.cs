using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Users.GetUsers;

public record GetUsersQuery : IRequest<IReadOnlyList<UserDto>>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => "users:manage";
}
