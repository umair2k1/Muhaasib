using FluentValidation;

namespace Muhaasib.Application.Approvals.CancelApprovalRequest;

public class CancelApprovalRequestValidator : AbstractValidator<CancelApprovalRequestCommand>
{
    public CancelApprovalRequestValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Comment).MaximumLength(500);
    }
}
