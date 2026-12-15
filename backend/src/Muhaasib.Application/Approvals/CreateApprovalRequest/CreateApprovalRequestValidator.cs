using FluentValidation;

namespace Muhaasib.Application.Approvals.CreateApprovalRequest;

public class CreateApprovalRequestValidator : AbstractValidator<CreateApprovalRequestCommand>
{
    public CreateApprovalRequestValidator()
    {
        RuleFor(x => x.OperationType).NotEmpty().MaximumLength(80);
        RuleFor(x => x.EntityType).NotEmpty().MaximumLength(80);
        RuleFor(x => x.EntityId).MaximumLength(120);
        RuleFor(x => x.RequestReason).MaximumLength(500);
        RuleFor(x => x.MetadataJson).MaximumLength(4000);
    }
}
