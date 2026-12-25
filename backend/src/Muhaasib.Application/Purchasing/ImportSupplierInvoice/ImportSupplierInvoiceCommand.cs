using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Purchasing.ImportSupplierInvoice;

public record SupplierInvoiceImportLine(string ProductNameRaw, string? HsnCode, decimal Qty,
    decimal Rate, string? Imei);

public record ImportSupplierInvoiceCommand(Guid SupplierId, string SupplierInvoiceNo,
    DateOnly InvoiceDate, string SourceRef, IReadOnlyList<SupplierInvoiceImportLine> Lines)
    : IRequest<ImportResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "purchases:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"imports.supplier_invoice:{SupplierId}";
    public bool IdempotencyRequired => false;
}

public record ImportResult(Guid ImportBatchId, string Status, int ProductsMatched,
    int ProductsAmbiguous, IReadOnlyList<AmbiguousLine> AmbiguousLines, int PurchasesCreated);

public record AmbiguousLine(string ProductNameRaw, IReadOnlyList<Guid> CandidateProductIds);
