using FluentValidation;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPaymentFifo;

public class AllocateCustomerPaymentFifoValidator : AbstractValidator<AllocateCustomerPaymentFifoCommand>
{
    public AllocateCustomerPaymentFifoValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("CustomerId is required.");
        RuleFor(x => x.PaymentId).NotEmpty().WithMessage("PaymentId is required.");
        RuleFor(x => x.BranchId)
            .Must(b => !b.HasValue || b.Value != Guid.Empty)
            .WithMessage("BranchId must be a non-empty UUID when specified.");
        RuleFor(x => x.Notes)
            .MaximumLength(CustomerPaymentAllocation.MaxNotesLength)
            .Must(v => v is null || !Customer.ContainsInvalidCharacters(v))
            .WithMessage("Allocation notes are invalid or exceed maximum length.");
    }
}
