using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Suppliers;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Purchasing.ImportSupplierInvoice;

public class ImportSupplierInvoiceHandler : IRequestHandler<ImportSupplierInvoiceCommand, ImportResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ISupplierLedgerService _supplierLedger;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ImportSupplierInvoiceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        ISupplierLedgerService supplierLedger,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _supplierLedger = supplierLedger;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<ImportResult> Handle(ImportSupplierInvoiceCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId;

        var existingBatch = await _db.Set<ImportBatch>()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.SourceRef == request.SourceRef, ct);

        ImportResultPayload? existingPayload = null;
        var postedByIndex = new Dictionary<int, PostedLineRecord>();
        var priorPurchasesCreated = 0;

        if (existingBatch != null)
        {
            if (!string.Equals(existingBatch.SourceType, ImportSourceType.SupplierInvoice, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainValidationException(
                    "import_source_ref_conflict",
                    "This SourceRef is already used by a different import type.");
            }

            if (existingBatch.BranchId != branchId)
            {
                throw new DomainValidationException(
                    "import_source_ref_conflict",
                    "This SourceRef is already associated with a different shop/location.");
            }

            if (!string.IsNullOrWhiteSpace(existingBatch.RecordCounts))
            {
                existingPayload = JsonSerializer.Deserialize<ImportResultPayload>(existingBatch.RecordCounts);
            }

            if (existingPayload is null
                || !existingPayload.SupplierId.HasValue
                || string.IsNullOrWhiteSpace(existingPayload.SupplierInvoiceNo)
                || !existingPayload.InvoiceDate.HasValue)
            {
                throw new DomainValidationException(
                    "import_source_ref_conflict",
                    "This SourceRef belongs to a legacy import without invoice metadata. Reconcile it before using a new SourceRef.");
            }

            if (existingPayload.SupplierId.Value != request.SupplierId)
            {
                throw new DomainValidationException(
                    "import_source_ref_conflict",
                    "This SourceRef is already associated with a different supplier.");
            }

            if (!string.Equals(existingPayload.SupplierInvoiceNo, request.SupplierInvoiceNo, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainValidationException(
                    "import_source_ref_conflict",
                    "This SourceRef is already associated with a different supplier invoice number.");
            }

            if (existingPayload.InvoiceDate.Value != request.InvoiceDate)
            {
                throw new DomainValidationException(
                    "import_source_ref_conflict",
                    "This SourceRef is already associated with a different invoice date.");
            }

            if (existingBatch.Status == ImportStatus.Imported)
            {
                return new ImportResult(
                    existingBatch.Id,
                    existingBatch.Status,
                    existingPayload.ProductsMatched,
                    existingPayload.ProductsAmbiguous,
                    existingPayload.AmbiguousLines ?? Array.Empty<AmbiguousLine>(),
                    existingPayload.PurchasesCreated);
            }

            if (existingBatch.Status == ImportStatus.Pending)
            {
                if (existingPayload.PostedLines == null || !existingPayload.TotalLineCount.HasValue)
                {
                    throw new DomainValidationException(
                        "import_batch_pending_reconciliation",
                        "A pending supplier invoice import with this SourceRef already exists. Reconcile already-posted purchases before submitting remaining lines under a new SourceRef.");
                }

                if (existingPayload.TotalLineCount.Value != request.Lines.Count)
                {
                    throw new DomainValidationException(
                        "import_batch_pending_reconciliation",
                        "Pending invoice line count changed. Keep all previously submitted lines in place and only correct unresolved lines.");
                }

                foreach (var posted in existingPayload.PostedLines)
                {
                    if (!postedByIndex.TryAdd(posted.LineIndex, posted))
                    {
                        throw new DomainValidationException(
                            "import_batch_pending_reconciliation",
                            "Pending import metadata is inconsistent; reconcile posted purchases before continuing.");
                    }
                }

                foreach (var (lineIndex, posted) in postedByIndex)
                {
                    if (lineIndex < 0 || lineIndex >= request.Lines.Count)
                    {
                        throw new DomainValidationException(
                            "import_batch_pending_reconciliation",
                            "Pending invoice line positions changed. Reconcile posted purchases before submitting changes under a new SourceRef.");
                    }

                    var current = request.Lines[lineIndex];
                    var normalizedName = NormalizeLineText(current.ProductNameRaw);
                    var normalizedImei = NormalizeLineText(current.Imei);
                    if (!string.Equals(posted.ProductNameNormalized, normalizedName, StringComparison.Ordinal)
                        || posted.Qty != current.Qty
                        || posted.Rate != current.Rate
                        || !string.Equals(posted.Imei, normalizedImei, StringComparison.Ordinal))
                    {
                        throw new DomainValidationException(
                            "import_batch_pending_reconciliation",
                            $"Line {lineIndex + 1} was already posted and cannot be modified. Reconcile posted purchases before submitting changes under a new SourceRef.");
                    }
                }

                priorPurchasesCreated = existingPayload.PurchasesCreated;
            }
        }

        var allProducts = await _db.Set<Product>()
            .Where(p => p.TenantId == _scope.TenantId)
            .Select(p => new { p.Id, p.Name })
            .ToListAsync(ct);

        var ambiguousLines = new List<AmbiguousLine>();
        var toPostLines = new List<(int LineIndex, Guid ProductId, SupplierInvoiceImportLine Line)>();
        var totalMatchedCount = postedByIndex.Count;

        for (var i = 0; i < request.Lines.Count; i++)
        {
            if (postedByIndex.ContainsKey(i))
                continue;

            var line = request.Lines[i];
            var rawName = line.ProductNameRaw.Trim();
            var matches = allProducts
                .Where(p => string.Equals(p.Name, rawName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count == 1)
            {
                totalMatchedCount++;
                toPostLines.Add((i, matches[0].Id, line));
            }
            else if (matches.Count == 0)
            {
                ambiguousLines.Add(new AmbiguousLine(line.ProductNameRaw, Array.Empty<Guid>()));
            }
            else
            {
                ambiguousLines.Add(new AmbiguousLine(line.ProductNameRaw, matches.Select(m => m.Id).ToList()));
            }
        }

        var batch = existingBatch ?? ImportBatch.Create(
            _scope.TenantId,
            branchId,
            ImportSourceType.SupplierInvoice,
            request.SourceRef,
            _scope.UserId);

        if (existingBatch == null)
        {
            await _db.Set<ImportBatch>().AddAsync(batch, ct);
            await _db.SaveChangesAsync(ct);
        }

        var updatedPostedLines = postedByIndex.Values.OrderBy(p => p.LineIndex).ToList();
        var newlyCreated = 0;

        if (toPostLines.Count > 0)
        {
            var lineInputs = toPostLines
                .Select(x => new PurchaseInvoiceLineInput(
                    ProductId: x.ProductId,
                    Qty: x.Line.Qty,
                    PurchaseRate: x.Line.Rate,
                    HsnCode: x.Line.HsnCode,
                    Imeis: !string.IsNullOrWhiteSpace(x.Line.Imei) ? new[] { x.Line.Imei } : null))
                .ToList();

            await PurchaseInvoicePostingService.PostAsync(
                _db,
                _scope,
                _branchContext,
                _stockService,
                _supplierLedger,
                _audit,
                _clock,
                _clientContext,
                _operationContext,
                new PurchaseInvoicePostRequest(
                    PurchaseDate: request.InvoiceDate,
                    Lines: lineInputs,
                    SupplierId: request.SupplierId,
                    SupplierInvoiceNo: request.SupplierInvoiceNo,
                    ImportBatchId: batch.Id,
                    MirrorSingleLinePaymentTerms: false,
                    AuditAction: "purchase_invoice.imported"),
                ct);

            foreach (var (lineIndex, productId, line) in toPostLines)
            {
                updatedPostedLines.Add(new PostedLineRecord(
                    lineIndex,
                    productId,
                    NormalizeLineText(line.ProductNameRaw),
                    line.Qty,
                    line.Rate,
                    NormalizeLineText(line.Imei)));
                newlyCreated++;
            }
        }

        var status = ambiguousLines.Count == 0 ? ImportStatus.Imported : ImportStatus.Pending;
        var totalPurchasesCreated = priorPurchasesCreated + newlyCreated;

        var payload = new ImportResultPayload(
            totalMatchedCount,
            ambiguousLines.Count,
            ambiguousLines,
            totalPurchasesCreated,
            request.SupplierId,
            request.SupplierInvoiceNo,
            request.InvoiceDate,
            request.Lines.Count,
            updatedPostedLines);

        var countsJson = JsonSerializer.Serialize(payload);
        if (status == ImportStatus.Imported)
            batch.MarkImported(countsJson);
        else
            batch.UpdateRecordCounts(countsJson);

        await _db.SaveChangesAsync(ct);

        return new ImportResult(
            batch.Id,
            status,
            totalMatchedCount,
            ambiguousLines.Count,
            ambiguousLines,
            totalPurchasesCreated);
    }

    private static string NormalizeLineText(string? value)
        => (value ?? string.Empty).Trim().ToUpperInvariant();

    private record PostedLineRecord(
        int LineIndex,
        Guid ProductId,
        string ProductNameNormalized,
        decimal Qty,
        decimal Rate,
        string Imei);

    private record ImportResultPayload(
        int ProductsMatched,
        int ProductsAmbiguous,
        IReadOnlyList<AmbiguousLine> AmbiguousLines,
        int PurchasesCreated,
        Guid? SupplierId = null,
        string? SupplierInvoiceNo = null,
        DateOnly? InvoiceDate = null,
        int? TotalLineCount = null,
        IReadOnlyList<PostedLineRecord>? PostedLines = null);
}
