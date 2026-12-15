using FluentValidation;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Identity.Login;

public class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
        RuleFor(x => x.DeviceId).MaximumLength(Device.MaxDeviceIdLength);
        RuleFor(x => x.DeviceName).MaximumLength(Device.MaxFriendlyNameLength);
        RuleFor(x => x.Platform).MaximumLength(Device.MaxPlatformLength);
    }
}
