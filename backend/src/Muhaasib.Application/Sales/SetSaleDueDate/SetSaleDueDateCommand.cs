using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Sales.SetSaleDueDate;

public record SetSaleDueDateCommand(
    Guid SaleId,
    DateOnly? DueDate
) : IRequest<SaleDueDateResult>, IRequiresPermission, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PosCheckout;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "sales.set_due_date";
    public bool IdempotencyRequired => false;
}

public record SaleDueDateResult(
    Guid SaleId,
    string InvoiceNumber,
    DateOnly? DueDate);
