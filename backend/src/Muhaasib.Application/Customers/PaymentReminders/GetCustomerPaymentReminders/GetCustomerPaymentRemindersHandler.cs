using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.PaymentReminders.GetCustomerPaymentReminders;

public class GetCustomerPaymentRemindersHandler
    : IRequestHandler<GetCustomerPaymentRemindersQuery, PagedResult<PaymentReminderDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerPaymentRemindersHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<PaymentReminderDto>> Handle(
        GetCustomerPaymentRemindersQuery request,
        CancellationToken ct)
    {
        await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(
            _db, _scope, request.CustomerId, ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var query = _db.Set<PaymentReminder>()
            .AsNoTracking()
            .Where(r => r.TenantId == _scope.TenantId && r.CustomerId == request.CustomerId);

        if (request.SaleId.HasValue)
        {
            query = query.Where(r => r.SaleId == request.SaleId.Value);
        }

        var totalCount = await query.CountAsync(ct);

        var items = await (
            from r in query
            join u in _db.Set<User>().IgnoreQueryFilters().AsNoTracking()
                on r.SentByUserId equals u.Id
            join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                on r.BranchId equals (Guid?)b.Id into bJoin
            from branch in bJoin.DefaultIfEmpty()
            join s in _db.Set<Sale>().IgnoreQueryFilters().AsNoTracking()
                on r.SaleId equals (Guid?)s.Id into sJoin
            from sale in sJoin.DefaultIfEmpty()
            where u.TenantId == _scope.TenantId
                && (branch == null || branch.TenantId == _scope.TenantId)
                && (sale == null || sale.TenantId == _scope.TenantId)
            orderby r.SentAt descending, r.Id descending
            select new PaymentReminderDto(
                r.Id,
                r.CustomerId,
                r.BranchId,
                branch != null ? branch.Name : null,
                r.SaleId,
                sale != null ? sale.InvoiceNumber : null,
                r.Channel,
                r.AmountDueSnapshot,
                r.DueDateSnapshot,
                r.Notes,
                r.SentByUserId,
                u.DisplayName,
                r.SentDate,
                r.SentAt,
                r.DeviceId,
                r.OperationId))
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<PaymentReminderDto>(items, totalCount, page, pageSize);
    }
}
