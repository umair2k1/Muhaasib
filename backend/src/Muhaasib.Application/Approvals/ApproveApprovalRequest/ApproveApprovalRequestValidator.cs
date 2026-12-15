using FluentValidation;

namespace Muhaasib.Application.Approvals.ApproveApprovalRequest;

public class ApproveApprovalRequestValidator : AbstractValidator<ApproveApprovalRequestCommand>
{
    public ApproveApprovalRequestValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Comment).MaximumLength(500);
    }
}
