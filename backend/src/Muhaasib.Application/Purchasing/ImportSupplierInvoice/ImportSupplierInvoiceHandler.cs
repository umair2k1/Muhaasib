using System.Globalization;
using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Purchasing.ImportSupplierInvoice;

public class ImportSupplierInvoiceHandler : IRequestHandler<ImportSupplierInvoiceCommand, ImportResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IMediator _mediator;

    public ImportSupplierInvoiceHandler(IAppDbContext db, IAccessScope scope, IBranchContext branchContext, IMediator mediator)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _mediator = mediator;
    }

    public async Task<ImportResult> Handle(ImportSupplierInvoiceCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId;

        // Step 1: Check import_batches for EXISTING row with SAME (tenant_id, source_ref)
        var existingBatch = await _db.Set<ImportBatch>()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.SourceRef == request.SourceRef, ct);

        ImportResultPayload? existingPayload = null;
        var remainingPostedLineCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var postedProductIds = new HashSet<Guid>();
        var postedLineKeys = new List<string>();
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

            if (existingPayload != null)
            {
                if (existingPayload.SupplierId.HasValue && existingPayload.SupplierId.Value != request.SupplierId)
                {
                    throw new DomainValidationException(
                        "import_source_ref_conflict",
                        "This SourceRef is already associated with a different supplier.");
                }

                if (!string.IsNullOrWhiteSpace(existingPayload.SupplierInvoiceNo)
                    && !string.Equals(existingPayload.SupplierInvoiceNo, request.SupplierInvoiceNo, StringComparison.OrdinalIgnoreCase))
                {
                    throw new DomainValidationException(
                        "import_source_ref_conflict",
                        "This SourceRef is already associated with a different supplier invoice number.");
                }

                if (existingPayload.InvoiceDate.HasValue && existingPayload.InvoiceDate.Value != request.InvoiceDate)
                {
                    throw new DomainValidationException(
                        "import_source_ref_conflict",
                        "This SourceRef is already associated with a different invoice date.");
                }
            }

            if (existingBatch.Status == ImportStatus.Imported)
            {
                if (existingPayload != null)
                {
                    return new ImportResult(
                        existingBatch.Id,
                        existingBatch.Status,
                        existingPayload.ProductsMatched,
                        existingPayload.ProductsAmbiguous,
                        existingPayload.AmbiguousLines ?? Array.Empty<AmbiguousLine>(),
                        existingPayload.PurchasesCreated);
                }

                return new ImportResult(existingBatch.Id, existingBatch.Status, 0, 0, Array.Empty<AmbiguousLine>(), 0);
            }

            if (existingBatch.Status == ImportStatus.Pending)
            {
                // Fail closed for legacy Pending rows created before per-line posted tracking existed.
                if (existingPayload?.PostedLineKeys == null)
                {
                    throw new DomainValidationException(
                        "import_batch_pending_reconciliation",
                        "A pending supplier invoice import with this SourceRef already exists. Reconcile already-posted purchases before submitting remaining lines under a new SourceRef.");
                }

                postedLineKeys.AddRange(existingPayload.PostedLineKeys);
                foreach (var key in existingPayload.PostedLineKeys)
                {
                    remainingPostedLineCounts[key] = remainingPostedLineCounts.GetValueOrDefault(key) + 1;
                    var parsedProductId = ExtractProductIdFromKey(key);
                    if (parsedProductId.HasValue)
                    {
                        postedProductIds.Add(parsedProductId.Value);
                    }
                }
                priorPurchasesCreated = existingPayload.PurchasesCreated;
            }
        }

        // Step 2: Fetch all tenant products to perform exact case-insensitive name matching
        var allProducts = await _db.Set<Product>()
            .Where(p => p.TenantId == _scope.TenantId)
            .Select(p => new { p.Id, p.Name })
            .ToListAsync(ct);

        var ambiguousLines = new List<AmbiguousLine>();
        var matchedLines = new List<(Guid ProductId, SupplierInvoiceImportLine Line)>();

        foreach (var line in request.Lines)
        {
            var rawName = line.ProductNameRaw.Trim();
            var matches = allProducts
                .Where(p => string.Equals(p.Name, rawName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count == 1)
            {
                matchedLines.Add((matches[0].Id, line));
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

        // Step 3: Process only unambiguous lines not already posted under this SourceRef.
        // Any modification (qty, rate, IMEI) to a line whose product already posted is rejected
        // so Pending resumes can never double-post purchases; HSN edits are ignored since HSN is
        // not persisted on StockInCommand.
        var toPostLines = new List<(Guid ProductId, SupplierInvoiceImportLine Line, string LineKey)>();
        foreach (var (productId, line) in matchedLines)
        {
            var lineKey = BuildPostedLineKey(productId, line);
            if (remainingPostedLineCounts.TryGetValue(lineKey, out var count) && count > 0)
            {
                remainingPostedLineCounts[lineKey] = count - 1;
                continue;
            }

            if (postedProductIds.Contains(productId))
            {
                throw new DomainValidationException(
                    "import_batch_pending_reconciliation",
                    "A previously posted line for this product was modified in the pending invoice. Reconcile posted purchases before submitting changes under a new SourceRef.");
            }

            toPostLines.Add((productId, line, lineKey));
        }

        var newlyCreated = 0;
        foreach (var (productId, line, lineKey) in toPostLines)
        {
            IReadOnlyList<string>? imeis = !string.IsNullOrWhiteSpace(line.Imei)
                ? new[] { line.Imei }
                : null;

            var stockInCmd = new StockInCommand(
                ProductId: productId,
                Qty: line.Qty,
                PurchaseRate: line.Rate,
                SupplierId: request.SupplierId,
                SupplierName: null,
                SupplierPhone: null,
                SupplierAddress: null,
                PurchaseDate: request.InvoiceDate,
                SupplierInvoiceNo: request.SupplierInvoiceNo,
                Imeis: imeis);

            await _mediator.Send(stockInCmd, ct);
            postedLineKeys.Add(lineKey);
            newlyCreated++;
        }

        // Step 4: Create or update import_batches row
        var batch = existingBatch ?? ImportBatch.Create(
            _scope.TenantId,
            branchId,
            ImportSourceType.SupplierInvoice,
            request.SourceRef,
            _scope.UserId);

        var status = ambiguousLines.Count == 0 ? ImportStatus.Imported : ImportStatus.Pending;
        var totalPurchasesCreated = priorPurchasesCreated + newlyCreated;

        var payload = new ImportResultPayload(
            matchedLines.Count,
            ambiguousLines.Count,
            ambiguousLines,
            totalPurchasesCreated,
            request.SupplierId,
            request.SupplierInvoiceNo,
            request.InvoiceDate,
            postedLineKeys);

        var countsJson = JsonSerializer.Serialize(payload);

        if (status == ImportStatus.Imported)
        {
            batch.MarkImported(countsJson);
        }
        else
        {
            batch.UpdateRecordCounts(countsJson);
        }

        if (existingBatch == null)
        {
            await _db.Set<ImportBatch>().AddAsync(batch, ct);
        }

        await _db.SaveChangesAsync(ct);

        return new ImportResult(
            batch.Id,
            status,
            matchedLines.Count,
            ambiguousLines.Count,
            ambiguousLines,
            totalPurchasesCreated);
    }

    private static string BuildPostedLineKey(Guid productId, SupplierInvoiceImportLine line)
        => JsonSerializer.Serialize(new[]
        {
            productId.ToString("N"),
            line.Qty.ToString(CultureInfo.InvariantCulture),
            line.Rate.ToString("0.00", CultureInfo.InvariantCulture),
            (line.Imei ?? string.Empty).Trim(),
        });

    private static Guid? ExtractProductIdFromKey(string key)
    {
        try
        {
            var parts = JsonSerializer.Deserialize<string[]>(key);
            if (parts is { Length: > 0 } && Guid.TryParseExact(parts[0], "N", out var id))
            {
                return id;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed entries; caller still enforces exact key match.
        }
        return null;
    }

    private record ImportResultPayload(
        int ProductsMatched,
        int ProductsAmbiguous,
        IReadOnlyList<AmbiguousLine> AmbiguousLines,
        int PurchasesCreated,
        Guid? SupplierId = null,
        string? SupplierInvoiceNo = null,
        DateOnly? InvoiceDate = null,
        IReadOnlyList<string>? PostedLineKeys = null);
}
