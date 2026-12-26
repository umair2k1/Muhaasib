using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Customers.Udhaari;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Customers.PaymentReminders.GetPaymentReminderDraft;

public class GetPaymentReminderDraftHandler : IRequestHandler<GetPaymentReminderDraftQuery, PaymentReminderDraftDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly ICustomerLedgerService _ledgerService;

    public GetPaymentReminderDraftHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        ICustomerLedgerService ledgerService)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _ledgerService = ledgerService;
    }

    public async Task<PaymentReminderDraftDto> Handle(GetPaymentReminderDraftQuery request, CancellationToken ct)
    {
        var customer = await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(
            _db, _scope, request.CustomerId, ct);

        if (request.SaleId.HasValue && request.CustomerUdhaariId.HasValue)
        {
            throw new DomainValidationException(
                "invalid_reminder_target",
                "Specify either SaleId or CustomerUdhaariId, not both.");
        }

        var today = _clock.BusinessDate;
        decimal amountDue;
        string? invoiceNumber = null;
        string? udhaariNumber = null;
        DateOnly? dueDate = null;
        Guid? resolvedBranchId = _branchContext.CurrentBranchId;

        if (request.SaleId.HasValue)
        {
            var sale = await _db.Set<Sale>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SaleId.Value, ct)
                ?? throw new DomainValidationException("sale_not_found", $"Sale with id '{request.SaleId.Value}' was not found.");

            CustomerPaymentAllocationHelper.EnsureBranchAccessible(
                _scope,
                sale.BranchId,
                "You do not have access to the branch for this sale.");

            if (sale.CustomerId != customer.Id)
            {
                throw new DomainValidationException(
                    "reminder_customer_mismatch",
                    $"Sale '{sale.InvoiceNumber}' does not belong to this customer.");
            }

            if (sale.Status != SaleStatus.Active)
            {
                throw new DomainValidationException(
                    "sale_not_active",
                    $"Sale '{sale.InvoiceNumber}' is not active.");
            }

            if (!InvoiceType.IsCompletedSale(sale.InvoiceType))
            {
                throw new DomainValidationException(
                    "reminder_requires_tax_invoice",
                    $"Payment reminders can only reference tax invoices ('{sale.InvoiceNumber}').");
            }

            amountDue = CustomerPaymentAllocationHelper.ComputeRemainingSaleBalance(sale);
            invoiceNumber = sale.InvoiceNumber;
            dueDate = sale.DueDate;
            resolvedBranchId = sale.BranchId;
        }
        else if (request.CustomerUdhaariId.HasValue)
        {
            var udhaari = await _db.Set<CustomerUdhaari>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.TenantId == _scope.TenantId && u.Id == request.CustomerUdhaariId.Value, ct)
                ?? throw new DomainValidationException("udhaari_not_found", $"Udhaari with id '{request.CustomerUdhaariId.Value}' was not found.");

            CustomerPaymentAllocationHelper.EnsureBranchAccessible(
                _scope,
                udhaari.BranchId,
                "You do not have access to the branch for this udhaari.");

            if (udhaari.CustomerId != customer.Id)
            {
                throw new DomainValidationException(
                    "reminder_customer_mismatch",
                    $"Udhaari '{udhaari.UdhaariNumber}' does not belong to this customer.");
            }

            var isReversed = await _db.Set<CustomerUdhaariReversal>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(r => r.TenantId == _scope.TenantId && r.CustomerUdhaariId == udhaari.Id, ct);
            if (isReversed)
            {
                throw new DomainValidationException(
                    "udhaari_already_reversed",
                    $"Udhaari '{udhaari.UdhaariNumber}' has been reversed.");
            }

            var allocated = await CustomerUdhaariPostingService.GetAllocatedTotalsByUdhaariIdsAsync(
                _db, _scope.TenantId, new[] { udhaari.Id }, ct);
            amountDue = Math.Max(0m, udhaari.Amount - allocated.GetValueOrDefault(udhaari.Id, 0m));
            udhaariNumber = udhaari.UdhaariNumber;
            invoiceNumber = udhaari.UdhaariNumber;
            dueDate = udhaari.DueDate;
            resolvedBranchId = udhaari.BranchId;
        }
        else
        {
            var openSaleDueDates = await _db.Set<Sale>()
                .AsNoTracking()
                .Where(s => s.TenantId == _scope.TenantId
                    && s.CustomerId == customer.Id
                    && s.Status == SaleStatus.Active
                    && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                    && (s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied) > 0m
                    && s.DueDate != null)
                .Select(s => s.DueDate!.Value)
                .ToListAsync(ct);

            var openUdhaari = await CustomerPaymentAllocationHelper.LoadOpenUdhaariForFifoAsync(
                _db, _scope, customer.Id, branchId: null, ct);
            var openUdhaariDueDates = openUdhaari
                .Where(x => x.Udhaari.DueDate.HasValue)
                .Select(x => x.Udhaari.DueDate!.Value);

            var consolidatedBalance = await _ledgerService.GetConsolidatedBalanceAsync(customer.Id, ct);
            amountDue = Math.Max(0m, consolidatedBalance);
            dueDate = openSaleDueDates
                .Concat(openUdhaariDueDates)
                .OrderBy(d => d)
                .Select(d => (DateOnly?)d)
                .FirstOrDefault();
        }

        var shopName = await PaymentReminderMessageBuilder.ResolveShopNameAsync(
            _db, _scope.TenantId, resolvedBranchId, ct);
        var daysOverdue = PaymentReminderMessageBuilder.ComputeDaysOverdue(dueDate, today);
        var draft = PaymentReminderMessageBuilder.Build(
            shopName,
            customer.Name,
            customer.Phone,
            amountDue,
            invoiceNumber,
            dueDate,
            daysOverdue);

        return new PaymentReminderDraftDto(
            CustomerId: customer.Id,
            CustomerName: customer.Name,
            CustomerPhone: customer.Phone,
            ShopName: shopName,
            SaleId: request.SaleId,
            InvoiceNumber: invoiceNumber,
            AmountDue: Math.Max(0m, decimal.Round(amountDue, 2)),
            DueDate: dueDate,
            DaysOverdue: daysOverdue,
            Message: draft.Message,
            WhatsAppUrl: draft.WhatsAppUrl,
            SmsUrl: draft.SmsUrl,
            CustomerUdhaariId: request.CustomerUdhaariId,
            UdhaariNumber: udhaariNumber);
    }
}
