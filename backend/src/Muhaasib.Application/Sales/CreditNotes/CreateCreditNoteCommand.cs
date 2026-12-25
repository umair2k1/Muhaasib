using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.CreditNotes;

public record NoBillReturnLineInput(
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemName,
    string? Category,
    string? HsnCode,
    decimal GstRate,
    decimal Qty,
    decimal UnitPrice,
    bool IsDamaged = false,
    string? Imei = null);

public record CreateCreditNoteCommand(
    Guid? OriginalSaleId,
    IReadOnlyList<Guid>? SaleItemIds,
    IReadOnlyList<Guid>? DamagedSaleItemIds,
    decimal? RefundAmount,
    Guid? ReturnBranchId,
    string Reason,
    bool IsNoBillReturn = false,
    Guid? NoBillApprovalRequestId = null,
    string? EvidenceNotes = null,
    Guid? CustomerId = null,
    string? CustomerName = null,
    string? CustomerGstin = null,
    string? PlaceOfSupplyStateCode = null,
    IReadOnlyList<NoBillReturnLineInput>? NoBillLines = null
) : IRequest<CreditNoteDetailDto>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "sales:refund";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => IsNoBillReturn ? "sales.credit_note.no_bill" : $"sales.credit_note:{OriginalSaleId}";
    public bool IdempotencyRequired => false;
}
