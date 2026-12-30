using FluentValidation;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Devices.DeleteDevice;

public class DeleteDeviceValidator : AbstractValidator<DeleteDeviceCommand>
{
    public DeleteDeviceValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(Device.MaxReasonLength);
    }
}
