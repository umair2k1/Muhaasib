using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.CreateReturn;

public record ReturnLineInput(
    Guid? ProductId,
    string ItemName,
    decimal Qty,
    decimal PurchasePrice,
    decimal ReturnRate,
    string[]? ImeiNumbers = null,
    string? Unit = null,
    Guid? ProductVariantId = null,
    string? HsnCode = null,
    decimal? GstRate = null);

public record CreateSupplierReturnCommand(
    Guid SupplierId,
    DateOnly ReturnDate,
    IReadOnlyList<ReturnLineInput> Lines,
    string SettlementType,
    string? Reason = null,
    string? Notes = null,
    Guid? PurchaseId = null,
    string? SupplierGstin = null,
    string? PlaceOfSupplyStateCode = null)
    : IRequest<CreateSupplierReturnResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "purchases:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"suppliers.return:{SupplierId}";
    public bool IdempotencyRequired => false;
}

public record CreateSupplierReturnResult(
    Guid ReturnId,
    string ReturnNumber,
    decimal TotalAmount,
    Guid? DebitNoteId = null,
    string? DebitNoteNumber = null);
