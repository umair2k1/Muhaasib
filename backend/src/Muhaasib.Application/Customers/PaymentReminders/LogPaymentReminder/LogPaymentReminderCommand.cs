using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;

public record LogPaymentReminderCommand(
    Guid CustomerId,
    string Channel,
    Guid? SaleId = null,
    string? Notes = null,
    Guid? CustomerUdhaariId = null
) : IRequest<PaymentReminderDto>, IRequiresPermission, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PosCheckout;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "customers.log_payment_reminder";
    public bool IdempotencyRequired => true;
}

public record PaymentReminderDto(
    Guid Id,
    Guid CustomerId,
    Guid? BranchId,
    string? BranchName,
    Guid? SaleId,
    string? InvoiceNumber,
    string Channel,
    decimal AmountDueSnapshot,
    DateOnly? DueDateSnapshot,
    string? Notes,
    Guid SentByUserId,
    string SentByUserName,
    DateOnly SentDate,
    DateTimeOffset SentAt,
    string? DeviceId = null,
    string? OperationId = null,
    Guid? CustomerUdhaariId = null,
    string? UdhaariNumber = null);
