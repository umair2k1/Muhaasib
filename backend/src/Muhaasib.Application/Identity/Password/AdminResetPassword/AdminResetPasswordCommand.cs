using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Password.AdminResetPassword;

public record AdminResetPasswordCommand(Guid UserId, string NewTemporaryPassword)
    : IRequest, IHighImpactOperation
{
    public string RequiredPermission => "users:manage";
}
