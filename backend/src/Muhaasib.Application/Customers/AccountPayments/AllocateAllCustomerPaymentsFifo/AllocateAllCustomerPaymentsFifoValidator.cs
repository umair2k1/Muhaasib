using FluentValidation;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateAllCustomerPaymentsFifo;

public class AllocateAllCustomerPaymentsFifoValidator : AbstractValidator<AllocateAllCustomerPaymentsFifoCommand>
{
    public AllocateAllCustomerPaymentsFifoValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("CustomerId is required.");
        RuleFor(x => x.SourceBranchId)
            .Must(b => !b.HasValue || b.Value != Guid.Empty)
            .WithMessage("SourceBranchId must be a non-empty UUID when specified.");
        RuleFor(x => x.TargetBranchId)
            .Must(b => !b.HasValue || b.Value != Guid.Empty)
            .WithMessage("TargetBranchId must be a non-empty UUID when specified.");
        RuleFor(x => x.Notes)
            .MaximumLength(CustomerPaymentAllocation.MaxNotesLength)
            .Must(v => v is null || !Customer.ContainsInvalidCharacters(v))
            .WithMessage("Allocation notes are invalid or exceed maximum length.");
    }
}
