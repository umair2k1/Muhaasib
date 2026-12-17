using FluentValidation;

namespace Muhaasib.Application.Sales.Warranties.AttachSerial;

public class AttachSerialValidator : AbstractValidator<AttachSerialCommand>
{
    public AttachSerialValidator()
    {
        RuleFor(x => x.RegistrationId).NotEmpty();
        RuleFor(x => x.SerialNumber)
            .NotEmpty().WithMessage("Serial number is required.")
            .Must(s => s is null || !s.Contains('\0')).WithMessage("Serial number cannot contain NUL characters.")
            .Must(s => s is null || s.Trim().Length <= 512).WithMessage("Serial number must be 512 characters or fewer.");
    }
}
