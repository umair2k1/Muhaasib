using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.FinanceOps.Liabilities.RecordRepayment;

public record RecordRepaymentCommand(
    Guid LiabilityId,
    decimal Amount,
    string PaymentMode,
    DateOnly PaymentDate,
    string? Notes = null,
    Guid? PaymentAccountId = null) : IRequest<Guid>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "liabilities:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"liabilities.repayment:{LiabilityId}";
    public bool IdempotencyRequired => false;
}
