using FluentValidation;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Devices.EnrollDevice;

public class EnrollDeviceValidator : AbstractValidator<EnrollDeviceCommand>
{
    public EnrollDeviceValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
        RuleFor(x => x.FriendlyName).MaximumLength(Device.MaxFriendlyNameLength);
        RuleFor(x => x.Platform).MaximumLength(Device.MaxPlatformLength);
        RuleFor(x => x.DeviceId).MaximumLength(Device.MaxDeviceIdLength);
    }
}
