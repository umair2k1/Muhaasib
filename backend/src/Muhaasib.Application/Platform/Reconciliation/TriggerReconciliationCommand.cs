using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Platform.Reconciliation;

public record TriggerReconciliationCommand() : IRequest, IRequiresPermission, IHighImpactOperation
{
    public string RequiredPermission => "settings:manage";
}

public class TriggerReconciliationHandler : IRequestHandler<TriggerReconciliationCommand>
{
    public Task Handle(TriggerReconciliationCommand request, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
