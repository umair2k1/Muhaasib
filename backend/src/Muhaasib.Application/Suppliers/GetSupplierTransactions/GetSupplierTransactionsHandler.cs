using System.Buffers.Binary;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Suppliers.GetSupplierTransactions;

public class GetSupplierTransactionsHandler : IRequestHandler<GetSupplierTransactionsQuery, PagedResult<SupplierTransactionDto>>
{
    private readonly IAppDbContext _db;

    public GetSupplierTransactionsHandler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<SupplierTransactionDto>> Handle(GetSupplierTransactionsQuery request, CancellationToken ct)
    {
        var supplierExists = await _db.Set<Supplier>()
            .AnyAsync(s => s.Id == request.SupplierId, ct);
        if (!supplierExists)
        {
            throw new DomainException("supplier_not_found", $"Supplier '{request.SupplierId}' was not found.");
        }

        // Unified history backed by SupplierLedgerEntry so bills (incl. credit/partial purchases),
        // payments, opening balances, and supplier return credits all appear in one ledger stream.
        var query = _db.Set<SupplierLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.SupplierId == request.SupplierId);

        if (request.FromDate.HasValue)
        {
            query = query.Where(e => e.EntryDate >= request.FromDate.Value);
        }

        if (request.ToDate.HasValue)
        {
            query = query.Where(e => e.EntryDate <= request.ToDate.Value);
        }

        if (!string.IsNullOrWhiteSpace(request.Type))
        {
            var requestedType = request.Type.Trim();
            query = query.Where(e => e.EntryType == requestedType);
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        // Fetch ordered filtered entries before association so legacy rows with duplicate
        // references/dates/amounts keep stable 1:1 transaction identities across pages.
        var allEntries = await query
            .OrderByDescending(e => e.EntryDate)
            .ThenByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .ToListAsync(ct);

        var totalCount = allEntries.Count;
        var skip = (page - 1) * pageSize;
        if (totalCount == 0 || skip >= totalCount)
        {
            return new PagedResult<SupplierTransactionDto>(Array.Empty<SupplierTransactionDto>(), totalCount, page, pageSize);
        }

        var entryDates = allEntries.Select(e => e.EntryDate).Distinct().ToList();
        var txns = await _db.Set<SupplierTransaction>()
            .AsNoTracking()
            .Where(t => t.SupplierId == request.SupplierId && entryDates.Contains(t.TxnDate))
            .OrderByDescending(t => t.TxnDate)
            .ThenByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .ToListAsync(ct);

        var returnIds = allEntries
            .Where(e => e.EntryType == SupplierLedgerEntryType.ReturnCredit && Guid.TryParse(e.RefId, out _))
            .Select(e => Guid.Parse(e.RefId!))
            .Distinct()
            .ToList();

        var returnsById = returnIds.Count == 0
            ? new Dictionary<Guid, SupplierReturn>()
            : await _db.Set<SupplierReturn>()
                .AsNoTracking()
                .Where(r => r.SupplierId == request.SupplierId && returnIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, ct);

        var txnsById = txns.ToDictionary(t => t.Id);
        var usedTxnIds = new HashSet<Guid>();
        var matchedByEntryId = new Dictionary<long, SupplierTransaction>(allEntries.Count);

        // Pass 1: exact, compatibility-validated transaction ID links (StockIn + new manual postings).
        foreach (var entry in allEntries)
        {
            if (entry.EntryType == SupplierLedgerEntryType.ReturnCredit) continue;
            if (!Guid.TryParse(entry.RefId, out var txnId)) continue;
            if (!txnsById.TryGetValue(txnId, out var candidate)) continue;
            if (usedTxnIds.Contains(candidate.Id)) continue;

            var amount = entry.Credit > 0m ? entry.Credit : entry.Debit;
            if (!IsCompatible(entry, amount, candidate)) continue;

            usedTxnIds.Add(candidate.Id);
            matchedByEntryId[entry.Id] = candidate;
        }

        // Pass 2: legacy reference/blank-reference/opening-balance matching in deterministic order
        // across ALL entries (before pagination) so identical siblings bind stably across pages.
        foreach (var entry in allEntries)
        {
            if (entry.EntryType == SupplierLedgerEntryType.ReturnCredit) continue;
            if (matchedByEntryId.ContainsKey(entry.Id)) continue;

            var amount = entry.Credit > 0m ? entry.Credit : entry.Debit;
            SupplierTransaction? match = null;

            if (!string.IsNullOrWhiteSpace(entry.RefId))
            {
                match = txns.FirstOrDefault(t =>
                    !usedTxnIds.Contains(t.Id)
                    && IsCompatible(entry, amount, t)
                    && string.Equals(t.ReferenceNo, entry.RefId, StringComparison.Ordinal));
            }
            else
            {
                match = txns.FirstOrDefault(t =>
                    !usedTxnIds.Contains(t.Id)
                    && IsCompatible(entry, amount, t)
                    && (entry.EntryType == SupplierLedgerEntryType.OpeningBalance
                        || string.IsNullOrWhiteSpace(t.ReferenceNo)));
            }

            if (match is not null)
            {
                usedTxnIds.Add(match.Id);
                matchedByEntryId[entry.Id] = match;
            }
        }

        var pageEntries = allEntries.Skip(skip).Take(pageSize).ToList();
        var items = new List<SupplierTransactionDto>(pageEntries.Count);
        Span<byte> syntheticIdBytes = stackalloc byte[8];

        foreach (var entry in pageEntries)
        {
            var amount = entry.Credit > 0m ? entry.Credit : entry.Debit;

            if (entry.EntryType == SupplierLedgerEntryType.ReturnCredit
                && Guid.TryParse(entry.RefId, out var returnId)
                && returnsById.TryGetValue(returnId, out var ret))
            {
                items.Add(new SupplierTransactionDto(
                    ret.Id,
                    entry.SupplierId,
                    entry.BranchId,
                    entry.EntryType,
                    amount,
                    null,
                    ret.ReturnNumber,
                    entry.EntryDate,
                    string.IsNullOrWhiteSpace(ret.Reason) ? ret.Notes : ret.Reason,
                    ret.CreatedBy,
                    entry.CreatedAt,
                    entry.Debit,
                    entry.Credit,
                    null,
                    entry.RefId));
                continue;
            }

            if (matchedByEntryId.TryGetValue(entry.Id, out var matchedTxn))
            {
                items.Add(new SupplierTransactionDto(
                    matchedTxn.Id,
                    entry.SupplierId,
                    entry.BranchId,
                    entry.EntryType,
                    amount,
                    matchedTxn.PaymentMode,
                    matchedTxn.ReferenceNo,
                    entry.EntryDate,
                    matchedTxn.Notes,
                    matchedTxn.CreatedBy,
                    entry.CreatedAt,
                    entry.Debit,
                    entry.Credit,
                    matchedTxn.PaymentAccountId,
                    entry.RefId,
                    matchedTxn.ApprovalRequestId));
            }
            else
            {
                BinaryPrimitives.WriteInt64BigEndian(syntheticIdBytes, entry.Id);
                var syntheticId = new Guid(0, 0, 0, syntheticIdBytes.ToArray());
                items.Add(new SupplierTransactionDto(
                    syntheticId,
                    entry.SupplierId,
                    entry.BranchId,
                    entry.EntryType,
                    amount,
                    null,
                    entry.RefId,
                    entry.EntryDate,
                    null,
                    Guid.Empty,
                    entry.CreatedAt,
                    entry.Debit,
                    entry.Credit,
                    null,
                    entry.RefId));
            }
        }

        return new PagedResult<SupplierTransactionDto>(items, totalCount, page, pageSize);
    }

    private static bool IsCompatible(SupplierLedgerEntry entry, decimal amount, SupplierTransaction txn) =>
        string.Equals(txn.Type, entry.EntryType, StringComparison.Ordinal)
        && txn.Amount == amount
        && txn.TxnDate == entry.EntryDate
        && txn.BranchId == entry.BranchId;
}
