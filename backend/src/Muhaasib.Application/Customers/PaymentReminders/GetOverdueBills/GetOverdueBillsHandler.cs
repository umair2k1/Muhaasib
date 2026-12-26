using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Customers.Udhaari;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.PaymentReminders.GetOverdueBills;

public class GetOverdueBillsHandler : IRequestHandler<GetOverdueBillsQuery, OverdueBillsReportDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;

    public GetOverdueBillsHandler(IAppDbContext db, IAccessScope scope, IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<OverdueBillsReportDto> Handle(GetOverdueBillsQuery request, CancellationToken ct)
    {
        var today = _clock.BusinessDate;
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        if (request.BranchId.HasValue)
        {
            CustomerPaymentAllocationHelper.EnsureBranchAccessible(
                _scope,
                request.BranchId.Value,
                "You do not have access to the specified branch.");
        }

        // 1. Open POS invoices
        var salesQuery = _db.Set<Sale>()
            .AsNoTracking()
            .Where(s => s.TenantId == _scope.TenantId
                && s.Status == SaleStatus.Active
                && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                && s.CustomerId != null
                && (s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied) > 0m);

        // 2. Open non-reversed standalone udhaari
        var reversedUdhaariIds = _db.Set<CustomerUdhaariReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == _scope.TenantId)
            .Select(r => r.CustomerUdhaariId);

        var udhaariQuery = _db.Set<CustomerUdhaari>()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && !reversedUdhaariIds.Contains(u.Id));

        if (request.BranchId.HasValue)
        {
            salesQuery = salesQuery.Where(s => s.BranchId == request.BranchId.Value);
            udhaariQuery = udhaariQuery.Where(u => u.BranchId == request.BranchId.Value);
        }
        else if (!_scope.AllBranches)
        {
            salesQuery = salesQuery.Where(s => _scope.BranchIds.Contains(s.BranchId));
            udhaariQuery = udhaariQuery.Where(u => _scope.BranchIds.Contains(u.BranchId));
        }

        if (request.MinDaysOverdue.HasValue)
        {
            var maxDueDate = today.AddDays(-Math.Max(0, request.MinDaysOverdue.Value));
            salesQuery = salesQuery.Where(s => s.DueDate != null && s.DueDate <= maxDueDate);
            udhaariQuery = udhaariQuery.Where(u => u.DueDate != null && u.DueDate <= maxDueDate);
        }
        else if (!request.IncludeUpcoming && !request.IncludeWithoutDueDate)
        {
            salesQuery = salesQuery.Where(s => s.DueDate != null && s.DueDate < today);
            udhaariQuery = udhaariQuery.Where(u => u.DueDate != null && u.DueDate < today);
        }
        else if (request.IncludeUpcoming && !request.IncludeWithoutDueDate)
        {
            salesQuery = salesQuery.Where(s => s.DueDate != null);
            udhaariQuery = udhaariQuery.Where(u => u.DueDate != null);
        }
        else if (!request.IncludeUpcoming && request.IncludeWithoutDueDate)
        {
            salesQuery = salesQuery.Where(s => s.DueDate == null || s.DueDate < today);
            udhaariQuery = udhaariQuery.Where(u => u.DueDate == null || u.DueDate < today);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLowerInvariant();
            salesQuery = salesQuery.Where(s =>
                s.InvoiceNumber.ToLower().Contains(term)
                || (s.CustomerName != null && s.CustomerName.ToLower().Contains(term))
                || _db.Set<Customer>().Any(c =>
                    c.TenantId == _scope.TenantId
                    && c.Id == s.CustomerId
                    && (c.Name.ToLower().Contains(term)
                        || (c.Phone != null && c.Phone.ToLower().Contains(term)))));
            udhaariQuery = udhaariQuery.Where(u =>
                u.UdhaariNumber.ToLower().Contains(term)
                || _db.Set<Customer>().Any(c =>
                    c.TenantId == _scope.TenantId
                    && c.Id == u.CustomerId
                    && (c.Name.ToLower().Contains(term)
                        || (c.Phone != null && c.Phone.ToLower().Contains(term)))));
        }

        // Compute net udhaari balance in SQL so fully-paid entries are excluded before loading keys.
        var udhaariWithDue = udhaariQuery
            .Select(u => new
            {
                u.Id,
                u.BranchId,
                u.CustomerId,
                u.EntryDate,
                u.DueDate,
                AmountDue = u.Amount
                    - (_db.Set<CustomerPaymentAllocation>().IgnoreQueryFilters()
                        .Where(a => a.TenantId == _scope.TenantId && a.CustomerUdhaariId == u.Id)
                        .Sum(a => (decimal?)a.Amount) ?? 0m)
                    + (_db.Set<CustomerPaymentAllocationReversal>().IgnoreQueryFilters()
                        .Where(r => r.TenantId == _scope.TenantId && r.CustomerUdhaariId == u.Id)
                        .Sum(r => (decimal?)r.Amount) ?? 0m)
            })
            .Where(u => u.AmountDue > 0m);

        // Load only lightweight sorting/aggregate keys across matching receivables; materialize
        // full detail columns solely for the requested page (max 100 rows).
        var saleKeys = await (
            from s in salesQuery
            join c in _db.Set<Customer>().IgnoreQueryFilters().AsNoTracking() on s.CustomerId equals (Guid?)c.Id
            where c.TenantId == _scope.TenantId
            select new ReceivableKey(
                s.Id,
                false,
                c.Id,
                c.Name,
                s.SaleDate,
                s.DueDate,
                s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied))
            .ToListAsync(ct);

        var rawUdhaariKeys = await (
            from u in udhaariWithDue
            join c in _db.Set<Customer>().IgnoreQueryFilters().AsNoTracking() on u.CustomerId equals c.Id
            where c.TenantId == _scope.TenantId
            select new
            {
                u.Id,
                CustomerId = c.Id,
                CustomerName = c.Name,
                u.EntryDate,
                u.DueDate,
                u.AmountDue
            })
            .ToListAsync(ct);

        var udhaariKeys = rawUdhaariKeys
            .Select(u => new ReceivableKey(
                u.Id,
                true,
                u.CustomerId,
                u.CustomerName,
                _clock.GetUtcDayWindow(u.EntryDate).StartUtc,
                u.DueDate,
                u.AmountDue))
            .ToList();

        var combined = saleKeys.Concat(udhaariKeys).ToList();

        var totalCount = combined.Count;
        var totalAmountDue = combined.Sum(x => x.AmountDue);
        var overdueKeys = combined.Where(x => x.DueDate.HasValue && x.DueDate.Value < today).ToList();
        var totalOverdueAmount = overdueKeys.Sum(x => x.AmountDue);
        var overdueCustomerCount = overdueKeys.Select(x => x.CustomerId).Distinct().Count();

        var sortBy = request.SortBy?.Trim().ToLowerInvariant() ?? "daysoverdue";
        var isAsc = string.Equals(request.SortDirection, "asc", StringComparison.OrdinalIgnoreCase);

        IOrderedEnumerable<ReceivableKey> ordered = (sortBy, isAsc) switch
        {
            ("daysoverdue", true) => combined
                .OrderBy(x => x.DueDate == null ? 0 : 1)
                .ThenByDescending(x => x.DueDate)
                .ThenBy(x => x.EventDate)
                .ThenBy(x => x.Id),
            ("daysoverdue", false) => combined
                .OrderBy(x => x.DueDate == null ? 1 : 0)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.EventDate)
                .ThenBy(x => x.Id),
            ("duedate", true) => combined
                .OrderBy(x => x.DueDate == null ? 1 : 0)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.Id),
            ("duedate", false) => combined
                .OrderByDescending(x => x.DueDate)
                .ThenBy(x => x.Id),
            ("amountdue", true) => combined
                .OrderBy(x => x.AmountDue)
                .ThenBy(x => x.Id),
            ("amountdue", false) => combined
                .OrderByDescending(x => x.AmountDue)
                .ThenBy(x => x.Id),
            ("customername", true) => combined
                .OrderBy(x => x.CustomerName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.Id),
            ("customername", false) => combined
                .OrderByDescending(x => x.CustomerName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.Id),
            _ => combined
                .OrderBy(x => x.DueDate == null ? 1 : 0)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.EventDate)
                .ThenBy(x => x.Id)
        };

        var pageKeys = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var pageSaleIds = pageKeys.Where(k => !k.IsUdhaari).Select(k => k.Id).ToList();
        var pageUdhaariIds = pageKeys.Where(k => k.IsUdhaari).Select(k => k.Id).ToList();

        var saleDetails = pageSaleIds.Count == 0
            ? new Dictionary<Guid, ReceivableRow>()
            : (await (
                from s in _db.Set<Sale>().IgnoreQueryFilters().AsNoTracking()
                join c in _db.Set<Customer>().IgnoreQueryFilters().AsNoTracking() on s.CustomerId equals (Guid?)c.Id
                join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on s.BranchId equals b.Id
                where s.TenantId == _scope.TenantId && c.TenantId == _scope.TenantId && b.TenantId == _scope.TenantId
                    && pageSaleIds.Contains(s.Id)
                select new ReceivableRow(
                    s.Id,
                    null,
                    null,
                    "Invoice",
                    s.InvoiceNumber,
                    s.BranchId,
                    b.Name,
                    c.Id,
                    c.Name,
                    c.Phone,
                    s.SaleDate,
                    s.DueDate,
                    s.GrandTotal,
                    s.AmountPaid,
                    s.ExchangeCreditApplied,
                    s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied))
                .ToListAsync(ct))
                .ToDictionary(r => r.SaleId!.Value);

        var udhaariDetails = new Dictionary<Guid, ReceivableRow>();
        if (pageUdhaariIds.Count > 0)
        {
            var udhaariRowsList = await (
                from u in _db.Set<CustomerUdhaari>().IgnoreQueryFilters().AsNoTracking()
                join c in _db.Set<Customer>().IgnoreQueryFilters().AsNoTracking() on u.CustomerId equals c.Id
                join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on u.BranchId equals b.Id
                where u.TenantId == _scope.TenantId && c.TenantId == _scope.TenantId && b.TenantId == _scope.TenantId
                    && pageUdhaariIds.Contains(u.Id)
                select new
                {
                    u.Id,
                    u.UdhaariType,
                    u.UdhaariNumber,
                    u.BranchId,
                    BranchName = b.Name,
                    CustomerId = c.Id,
                    CustomerName = c.Name,
                    CustomerPhone = c.Phone,
                    u.EntryDate,
                    u.DueDate,
                    u.Amount
                })
                .ToListAsync(ct);

            var udhaariAllocated = await CustomerUdhaariPostingService.GetAllocatedTotalsByUdhaariIdsAsync(
                _db, _scope.TenantId, pageUdhaariIds, ct);

            foreach (var u in udhaariRowsList)
            {
                var paid = udhaariAllocated.GetValueOrDefault(u.Id, 0m);
                var due = Math.Max(0m, u.Amount - paid);
                udhaariDetails[u.Id] = new ReceivableRow(
                    SaleId: null,
                    UdhaariId: u.Id,
                    UdhaariType: u.UdhaariType,
                    ItemType: "Udhaari",
                    DocumentNumber: u.UdhaariNumber,
                    BranchId: u.BranchId,
                    BranchName: u.BranchName,
                    CustomerId: u.CustomerId,
                    CustomerName: u.CustomerName,
                    CustomerPhone: u.CustomerPhone,
                    EventDate: _clock.GetUtcDayWindow(u.EntryDate).StartUtc,
                    DueDate: u.DueDate,
                    GrandTotal: u.Amount,
                    AmountPaid: paid,
                    ExchangeCreditApplied: 0m,
                    AmountDue: due);
            }
        }

        var rows = pageKeys
            .Select(k => k.IsUdhaari ? udhaariDetails.GetValueOrDefault(k.Id) : saleDetails.GetValueOrDefault(k.Id))
            .Where(r => r is not null)
            .Select(r => r!)
            .ToList();

        var saleIds = rows.Where(r => r.SaleId.HasValue).Select(r => (Guid?)r.SaleId!.Value).ToList();
        var udhaariIds = rows.Where(r => r.UdhaariId.HasValue).Select(r => (Guid?)r.UdhaariId!.Value).ToList();

        var saleReminderSummaries = saleIds.Count == 0
            ? new Dictionary<Guid, (int Count, DateTimeOffset LastAt, string LastChannel)>()
            : (await _db.Set<PaymentReminder>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(pr => pr.TenantId == _scope.TenantId && pr.SaleId != null && saleIds.Contains(pr.SaleId))
                .Select(pr => new { SaleId = pr.SaleId!.Value, pr.SentAt, pr.Channel })
                .ToListAsync(ct))
                .GroupBy(x => x.SaleId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var latest = g.OrderByDescending(x => x.SentAt).First();
                        return (Count: g.Count(), LastAt: latest.SentAt, LastChannel: latest.Channel);
                    });

        var udhaariReminderSummaries = udhaariIds.Count == 0
            ? new Dictionary<Guid, (int Count, DateTimeOffset LastAt, string LastChannel)>()
            : (await _db.Set<PaymentReminder>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(pr => pr.TenantId == _scope.TenantId && pr.CustomerUdhaariId != null && udhaariIds.Contains(pr.CustomerUdhaariId))
                .Select(pr => new { UdhaariId = pr.CustomerUdhaariId!.Value, pr.SentAt, pr.Channel })
                .ToListAsync(ct))
                .GroupBy(x => x.UdhaariId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var latest = g.OrderByDescending(x => x.SentAt).First();
                        return (Count: g.Count(), LastAt: latest.SentAt, LastChannel: latest.Channel);
                    });

        var shopNameCache = new Dictionary<Guid, string>();
        var items = new List<OverdueBillDto>(rows.Count);
        foreach (var row in rows)
        {
            if (!shopNameCache.TryGetValue(row.BranchId, out var shopName))
            {
                shopName = await PaymentReminderMessageBuilder.ResolveShopNameAsync(_db, _scope.TenantId, row.BranchId, ct);
                shopNameCache[row.BranchId] = shopName;
            }

            var daysOverdue = PaymentReminderMessageBuilder.ComputeDaysOverdue(row.DueDate, today);
            var isOverdue = row.DueDate.HasValue && row.DueDate.Value < today;
            var draft = PaymentReminderMessageBuilder.Build(
                shopName,
                row.CustomerName,
                row.CustomerPhone,
                row.AmountDue,
                row.DocumentNumber,
                row.DueDate,
                daysOverdue);

            (int Count, DateTimeOffset LastAt, string LastChannel) summary = default;
            var hasReminder = row.SaleId.HasValue
                ? saleReminderSummaries.TryGetValue(row.SaleId.Value, out summary)
                : row.UdhaariId.HasValue && udhaariReminderSummaries.TryGetValue(row.UdhaariId.Value, out summary);

            items.Add(new OverdueBillDto(
                SaleId: row.SaleId,
                InvoiceNumber: row.DocumentNumber,
                BranchId: row.BranchId,
                BranchName: row.BranchName,
                CustomerId: row.CustomerId,
                CustomerName: row.CustomerName,
                CustomerPhone: row.CustomerPhone,
                SaleDate: row.EventDate,
                DueDate: row.DueDate,
                DaysOverdue: daysOverdue,
                IsOverdue: isOverdue,
                GrandTotal: row.GrandTotal,
                AmountPaid: row.AmountPaid,
                ExchangeCreditApplied: row.ExchangeCreditApplied,
                AmountDue: Math.Max(0m, row.AmountDue),
                LastReminderAt: hasReminder ? summary.LastAt : null,
                LastReminderChannel: hasReminder ? summary.LastChannel : null,
                ReminderCount: hasReminder ? summary.Count : 0,
                SuggestedMessage: draft.Message,
                WhatsAppUrl: draft.WhatsAppUrl,
                SmsUrl: draft.SmsUrl,
                CustomerUdhaariId: row.UdhaariId,
                UdhaariType: row.UdhaariType,
                ItemType: row.ItemType));
        }

        return new OverdueBillsReportDto(
            Items: items,
            TotalCount: totalCount,
            Page: page,
            PageSize: pageSize,
            TotalAmountDue: Math.Max(0m, totalAmountDue),
            TotalOverdueAmount: Math.Max(0m, totalOverdueAmount),
            OverdueCustomerCount: overdueCustomerCount,
            BusinessDate: today);
    }

    private sealed record ReceivableKey(
        Guid Id,
        bool IsUdhaari,
        Guid CustomerId,
        string CustomerName,
        DateTimeOffset EventDate,
        DateOnly? DueDate,
        decimal AmountDue);

    private sealed record ReceivableRow(
        Guid? SaleId,
        Guid? UdhaariId,
        string? UdhaariType,
        string ItemType,
        string DocumentNumber,
        Guid BranchId,
        string BranchName,
        Guid CustomerId,
        string CustomerName,
        string? CustomerPhone,
        DateTimeOffset EventDate,
        DateOnly? DueDate,
        decimal GrandTotal,
        decimal AmountPaid,
        decimal ExchangeCreditApplied,
        decimal AmountDue);
}
