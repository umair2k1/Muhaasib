using FluentValidation;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Devices.RevokeDevice;

public class RevokeDeviceValidator : AbstractValidator<RevokeDeviceCommand>
{
    public RevokeDeviceValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(Device.MaxReasonLength);
    }
}
