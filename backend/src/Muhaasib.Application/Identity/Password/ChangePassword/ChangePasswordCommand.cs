using MediatR;

namespace Muhaasib.Application.Identity.Password.ChangePassword;

public record ChangePasswordCommand(string CurrentPassword, string NewPassword) : IRequest;
