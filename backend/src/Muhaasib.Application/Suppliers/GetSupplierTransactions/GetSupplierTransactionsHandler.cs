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

        var totalCount = await query.CountAsync(ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var entries = await query
            .OrderByDescending(e => e.EntryDate)
            .ThenByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        if (entries.Count == 0)
        {
            return new PagedResult<SupplierTransactionDto>(Array.Empty<SupplierTransactionDto>(), totalCount, page, pageSize);
        }

        var refGuids = new List<Guid>();
        var refStrings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.RefId)) continue;
            refStrings.Add(entry.RefId);
            if (Guid.TryParse(entry.RefId, out var parsed))
                refGuids.Add(parsed);
        }

        var entryDates = entries.Select(e => e.EntryDate).Distinct().ToList();
        var txns = await _db.Set<SupplierTransaction>()
            .AsNoTracking()
            .Where(t => t.SupplierId == request.SupplierId
                && (refGuids.Contains(t.Id)
                    || (t.ReferenceNo != null && refStrings.Contains(t.ReferenceNo))
                    || entryDates.Contains(t.TxnDate)))
            .ToListAsync(ct);

        var returnIds = entries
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
        var items = new List<SupplierTransactionDto>(entries.Count);
        Span<byte> syntheticIdBytes = stackalloc byte[8];

        foreach (var entry in entries)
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

            SupplierTransaction? matchedTxn = null;
            if (Guid.TryParse(entry.RefId, out var txnId)
                && txnsById.TryGetValue(txnId, out var byId)
                && !usedTxnIds.Contains(byId.Id))
            {
                matchedTxn = byId;
            }
            else if (!string.IsNullOrWhiteSpace(entry.RefId))
            {
                matchedTxn = txns.FirstOrDefault(t =>
                    !usedTxnIds.Contains(t.Id)
                    && t.Type == entry.EntryType
                    && t.Amount == amount
                    && t.TxnDate == entry.EntryDate
                    && string.Equals(t.ReferenceNo, entry.RefId, StringComparison.Ordinal));
            }
            else if (entry.EntryType == SupplierLedgerEntryType.OpeningBalance)
            {
                matchedTxn = txns.FirstOrDefault(t =>
                    !usedTxnIds.Contains(t.Id)
                    && t.Type == SupplierTransactionType.OpeningBalance
                    && t.Amount == amount
                    && t.TxnDate == entry.EntryDate);
            }

            if (matchedTxn is not null)
            {
                usedTxnIds.Add(matchedTxn.Id);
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
                    entry.RefId));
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
}
