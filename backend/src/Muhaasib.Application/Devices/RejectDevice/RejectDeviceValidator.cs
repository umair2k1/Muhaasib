using FluentValidation;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Devices.RejectDevice;

public class RejectDeviceValidator : AbstractValidator<RejectDeviceCommand>
{
    public RejectDeviceValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(Device.MaxReasonLength);
    }
}
