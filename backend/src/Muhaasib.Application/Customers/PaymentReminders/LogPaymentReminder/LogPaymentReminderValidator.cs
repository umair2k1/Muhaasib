using FluentValidation;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;

public class LogPaymentReminderValidator : AbstractValidator<LogPaymentReminderCommand>
{
    public LogPaymentReminderValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Channel)
            .NotEmpty()
            .Must(c => !string.IsNullOrWhiteSpace(c) && PaymentReminderChannel.All.Contains(c.Trim().ToUpperInvariant()))
            .WithMessage("Channel must be WHATSAPP or SMS.");
        RuleFor(x => x.Notes)
            .MaximumLength(PaymentReminder.MaxNotesLength)
            .When(x => x.Notes is not null);
    }
}
