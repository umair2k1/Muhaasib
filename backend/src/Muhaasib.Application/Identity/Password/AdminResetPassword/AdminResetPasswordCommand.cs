using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Password.AdminResetPassword;

public record AdminResetPasswordCommand(Guid UserId, string NewTemporaryPassword)
    : IRequest, IHighImpactOperation, ISecretBearingIdempotentRequest
{
    public string RequiredPermission => "users:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"users.reset_password:{UserId}";
    public bool IdempotencyRequired => false;
}
