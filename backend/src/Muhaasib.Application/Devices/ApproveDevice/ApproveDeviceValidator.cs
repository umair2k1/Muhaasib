using FluentValidation;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Devices.ApproveDevice;

public class ApproveDeviceValidator : AbstractValidator<ApproveDeviceCommand>
{
    public ApproveDeviceValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.FriendlyName).MaximumLength(Device.MaxFriendlyNameLength);
    }
}
