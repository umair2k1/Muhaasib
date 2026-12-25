using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;

public class LogPaymentReminderHandler : IRequestHandler<LogPaymentReminderCommand, PaymentReminderDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public LogPaymentReminderHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IAuditWriter audit,
        IBusinessClock clock,
        ICustomerLedgerService ledgerService,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _audit = audit;
        _clock = clock;
        _ledgerService = ledgerService;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<PaymentReminderDto> Handle(LogPaymentReminderCommand request, CancellationToken ct)
    {
        CustomerPaymentAllocationHelper.ValidateAttribution(_clientContext);

        var customer = await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(
            _db, _scope, request.CustomerId, ct);

        Guid? branchId = _branchContext.CurrentBranchId;
        string? invoiceNumber = null;
        decimal amountDueSnapshot;
        DateOnly? dueDateSnapshot = null;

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

            branchId ??= sale.BranchId;
            invoiceNumber = sale.InvoiceNumber;
            amountDueSnapshot = CustomerPaymentAllocationHelper.ComputeRemainingSaleBalance(sale);
            dueDateSnapshot = sale.DueDate;
        }
        else
        {
            var openSales = await _db.Set<Sale>()
                .AsNoTracking()
                .Where(s => s.TenantId == _scope.TenantId
                    && s.CustomerId == customer.Id
                    && s.Status == SaleStatus.Active
                    && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                    && (s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied) > 0m)
                .Select(s => new
                {
                    Balance = s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied,
                    s.DueDate
                })
                .ToListAsync(ct);

            var consolidatedBalance = await _ledgerService.GetConsolidatedBalanceAsync(customer.Id, ct);
            amountDueSnapshot = Math.Max(0m, decimal.Round(consolidatedBalance, 2));
            dueDateSnapshot = openSales
                .Where(s => s.DueDate.HasValue)
                .OrderBy(s => s.DueDate!.Value)
                .Select(s => s.DueDate)
                .FirstOrDefault();
        }

        if (branchId.HasValue)
        {
            CustomerPaymentAllocationHelper.EnsureBranchAccessible(
                _scope,
                branchId.Value,
                "You do not have access to the specified branch.");
        }

        var now = _clock.UtcNow;
        var sentDate = _clock.BusinessDate;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var normalizedIdem = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        var reminder = PaymentReminder.Create(
            tenantId: _scope.TenantId,
            customerId: customer.Id,
            branchId: branchId,
            saleId: request.SaleId,
            channel: request.Channel,
            amountDueSnapshot: amountDueSnapshot,
            dueDateSnapshot: dueDateSnapshot,
            notes: request.Notes,
            sentByUserId: _scope.UserId,
            sentDate: sentDate,
            sentAt: now,
            deviceId: deviceId,
            operationId: operationId,
            idempotencyKey: normalizedIdem);

        await _db.Set<PaymentReminder>().AddAsync(reminder, ct);

        await _audit.WriteAsync(
            branchId,
            "customer.payment_reminder_logged",
            "PaymentReminder",
            reminder.Id.ToString(),
            new
            {
                customerId = customer.Id,
                saleId = reminder.SaleId,
                invoiceNumber,
                channel = reminder.Channel,
                amountDueSnapshot = reminder.AmountDueSnapshot,
                dueDateSnapshot = reminder.DueDateSnapshot
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var branchName = branchId.HasValue
            ? await _db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == _scope.TenantId && b.Id == branchId.Value)
                .Select(b => b.Name)
                .FirstOrDefaultAsync(ct)
            : null;

        var sentByUserName = await _db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && u.Id == _scope.UserId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync(ct) ?? "User";

        return new PaymentReminderDto(
            Id: reminder.Id,
            CustomerId: reminder.CustomerId,
            BranchId: reminder.BranchId,
            BranchName: branchName,
            SaleId: reminder.SaleId,
            InvoiceNumber: invoiceNumber,
            Channel: reminder.Channel,
            AmountDueSnapshot: reminder.AmountDueSnapshot,
            DueDateSnapshot: reminder.DueDateSnapshot,
            Notes: reminder.Notes,
            SentByUserId: reminder.SentByUserId,
            SentByUserName: sentByUserName,
            SentDate: reminder.SentDate,
            SentAt: reminder.SentAt,
            DeviceId: reminder.DeviceId,
            OperationId: reminder.OperationId);
    }
}
