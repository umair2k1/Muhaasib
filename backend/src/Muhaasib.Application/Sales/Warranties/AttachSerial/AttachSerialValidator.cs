using FluentValidation;

namespace Muhaasib.Application.Sales.Warranties.AttachSerial;

public class AttachSerialValidator : AbstractValidator<AttachSerialCommand>
{
    public AttachSerialValidator()
    {
        RuleFor(x => x.RegistrationId).NotEmpty();
        RuleFor(x => x.SerialNumber)
            .NotEmpty().WithMessage("Serial number is required.")
            .MaximumLength(100).WithMessage("Serial number must be 100 characters or fewer.");
    }
}
