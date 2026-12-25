using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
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

        var salesQuery = _db.Set<Sale>()
            .AsNoTracking()
            .Where(s => s.TenantId == _scope.TenantId
                && s.Status == SaleStatus.Active
                && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                && s.CustomerId != null
                && (s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied) > 0m);

        if (request.BranchId.HasValue)
        {
            salesQuery = salesQuery.Where(s => s.BranchId == request.BranchId.Value);
        }

        if (request.MinDaysOverdue.HasValue)
        {
            var maxDueDate = today.AddDays(-Math.Max(0, request.MinDaysOverdue.Value));
            salesQuery = salesQuery.Where(s => s.DueDate != null && s.DueDate <= maxDueDate);
        }
        else if (!request.IncludeUpcoming && !request.IncludeWithoutDueDate)
        {
            salesQuery = salesQuery.Where(s => s.DueDate != null && s.DueDate < today);
        }
        else if (request.IncludeUpcoming && !request.IncludeWithoutDueDate)
        {
            salesQuery = salesQuery.Where(s => s.DueDate != null);
        }
        else if (!request.IncludeUpcoming && request.IncludeWithoutDueDate)
        {
            salesQuery = salesQuery.Where(s => s.DueDate == null || s.DueDate < today);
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
        }

        var joinedQuery =
            from s in salesQuery
            join c in _db.Set<Customer>().IgnoreQueryFilters().AsNoTracking()
                on s.CustomerId equals (Guid?)c.Id
            join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                on s.BranchId equals b.Id
            where c.TenantId == _scope.TenantId && b.TenantId == _scope.TenantId
            select new
            {
                SaleId = s.Id,
                s.InvoiceNumber,
                s.BranchId,
                BranchName = b.Name,
                CustomerId = c.Id,
                CustomerName = c.Name,
                CustomerPhone = c.Phone,
                s.SaleDate,
                s.DueDate,
                s.GrandTotal,
                s.AmountPaid,
                s.ExchangeCreditApplied,
                AmountDue = s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied
            };

        var totalCount = await joinedQuery.CountAsync(ct);
        var totalAmountDue = totalCount > 0
            ? await joinedQuery.SumAsync(x => x.AmountDue, ct)
            : 0m;
        var overdueStats = await joinedQuery
            .Where(x => x.DueDate != null && x.DueDate < today)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                TotalOverdueAmount = g.Sum(x => x.AmountDue),
                OverdueCustomerCount = g.Select(x => x.CustomerId).Distinct().Count()
            })
            .FirstOrDefaultAsync(ct);

        var sortBy = request.SortBy?.Trim().ToLowerInvariant() ?? "daysoverdue";
        var isAsc = string.Equals(request.SortDirection, "asc", StringComparison.OrdinalIgnoreCase);

        joinedQuery = (sortBy, isAsc) switch
        {
            ("daysoverdue", true) => joinedQuery
                .OrderBy(x => x.DueDate == null ? 0 : 1)
                .ThenByDescending(x => x.DueDate)
                .ThenBy(x => x.SaleDate)
                .ThenBy(x => x.SaleId),
            ("daysoverdue", false) => joinedQuery
                .OrderBy(x => x.DueDate == null ? 1 : 0)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.SaleDate)
                .ThenBy(x => x.SaleId),
            ("duedate", true) => joinedQuery
                .OrderBy(x => x.DueDate == null ? 1 : 0)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.SaleId),
            ("duedate", false) => joinedQuery
                .OrderByDescending(x => x.DueDate)
                .ThenBy(x => x.SaleId),
            ("amountdue", true) => joinedQuery
                .OrderBy(x => x.AmountDue)
                .ThenBy(x => x.SaleId),
            ("amountdue", false) => joinedQuery
                .OrderByDescending(x => x.AmountDue)
                .ThenBy(x => x.SaleId),
            ("customername", true) => joinedQuery
                .OrderBy(x => x.CustomerName)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.SaleId),
            ("customername", false) => joinedQuery
                .OrderByDescending(x => x.CustomerName)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.SaleId),
            _ => joinedQuery
                .OrderBy(x => x.DueDate == null ? 1 : 0)
                .ThenBy(x => x.DueDate)
                .ThenBy(x => x.SaleDate)
                .ThenBy(x => x.SaleId)
        };

        var rows = await joinedQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var saleIds = rows.Select(r => (Guid?)r.SaleId).ToList();
        var reminderSummaries = saleIds.Count == 0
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
                row.InvoiceNumber,
                row.DueDate,
                daysOverdue);

            var hasReminder = reminderSummaries.TryGetValue(row.SaleId, out var summary);
            items.Add(new OverdueBillDto(
                SaleId: row.SaleId,
                InvoiceNumber: row.InvoiceNumber,
                BranchId: row.BranchId,
                BranchName: row.BranchName,
                CustomerId: row.CustomerId,
                CustomerName: row.CustomerName,
                CustomerPhone: row.CustomerPhone,
                SaleDate: row.SaleDate,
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
                SmsUrl: draft.SmsUrl));
        }

        return new OverdueBillsReportDto(
            Items: items,
            TotalCount: totalCount,
            Page: page,
            PageSize: pageSize,
            TotalAmountDue: Math.Max(0m, totalAmountDue),
            TotalOverdueAmount: Math.Max(0m, overdueStats?.TotalOverdueAmount ?? 0m),
            OverdueCustomerCount: overdueStats?.OverdueCustomerCount ?? 0,
            BusinessDate: today);
    }
}
