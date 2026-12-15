using FluentValidation;

namespace Muhaasib.Application.Approvals.RejectApprovalRequest;

public class RejectApprovalRequestValidator : AbstractValidator<RejectApprovalRequestCommand>
{
    public RejectApprovalRequestValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Comment).MaximumLength(500);
    }
}
