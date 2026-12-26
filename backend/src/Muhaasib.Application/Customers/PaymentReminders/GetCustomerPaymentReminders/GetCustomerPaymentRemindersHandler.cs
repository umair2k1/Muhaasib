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

        if (!_scope.AllBranches)
        {
            query = query.Where(r => r.BranchId == null || _scope.BranchIds.Contains(r.BranchId.Value));
        }

        if (request.SaleId.HasValue)
        {
            query = query.Where(r => r.SaleId == request.SaleId.Value);
        }

        if (request.CustomerUdhaariId.HasValue)
        {
            query = query.Where(r => r.CustomerUdhaariId == request.CustomerUdhaariId.Value);
        }

        var joinedQuery =
            from r in query
            join u in _db.Set<User>().IgnoreQueryFilters().AsNoTracking()
                on r.SentByUserId equals u.Id
            join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                on r.BranchId equals (Guid?)b.Id into bJoin
            from branch in bJoin.DefaultIfEmpty()
            join s in _db.Set<Sale>().IgnoreQueryFilters().AsNoTracking()
                on r.SaleId equals (Guid?)s.Id into sJoin
            from sale in sJoin.DefaultIfEmpty()
            join ud in _db.Set<CustomerUdhaari>().IgnoreQueryFilters().AsNoTracking()
                on r.CustomerUdhaariId equals (Guid?)ud.Id into udJoin
            from udhaari in udJoin.DefaultIfEmpty()
            where u.TenantId == _scope.TenantId
                && (branch == null || branch.TenantId == _scope.TenantId)
                && (sale == null || (sale.TenantId == _scope.TenantId && (_scope.AllBranches || _scope.BranchIds.Contains(sale.BranchId))))
                && (udhaari == null || (udhaari.TenantId == _scope.TenantId && (_scope.AllBranches || _scope.BranchIds.Contains(udhaari.BranchId))))
            select new { r, u, branch, sale, udhaari };

        var totalCount = await joinedQuery.CountAsync(ct);

        var items = await joinedQuery
            .OrderByDescending(x => x.r.SentAt)
            .ThenByDescending(x => x.r.Id)
            .Select(x => new PaymentReminderDto(
                x.r.Id,
                x.r.CustomerId,
                x.r.BranchId,
                x.branch != null ? x.branch.Name : null,
                x.r.SaleId,
                x.sale != null ? x.sale.InvoiceNumber : null,
                x.r.Channel,
                x.r.AmountDueSnapshot,
                x.r.DueDateSnapshot,
                x.r.Notes,
                x.r.SentByUserId,
                x.u.DisplayName,
                x.r.SentDate,
                x.r.SentAt,
                x.r.DeviceId,
                x.r.OperationId,
                x.r.CustomerUdhaariId,
                x.udhaari != null ? x.udhaari.UdhaariNumber : null))
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<PaymentReminderDto>(items, totalCount, page, pageSize);
    }
}
