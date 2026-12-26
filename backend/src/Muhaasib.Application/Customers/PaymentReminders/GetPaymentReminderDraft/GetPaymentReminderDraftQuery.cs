using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.PaymentReminders.GetPaymentReminderDraft;

public record GetPaymentReminderDraftQuery(
    Guid CustomerId,
    Guid? SaleId = null,
    Guid? CustomerUdhaariId = null
) : IRequest<PaymentReminderDraftDto>, IRepeatableReadRequest;

public record PaymentReminderDraftDto(
    Guid CustomerId,
    string CustomerName,
    string? CustomerPhone,
    string ShopName,
    Guid? SaleId,
    string? InvoiceNumber,
    decimal AmountDue,
    DateOnly? DueDate,
    int DaysOverdue,
    string Message,
    string WhatsAppUrl,
    string SmsUrl,
    Guid? CustomerUdhaariId = null,
    string? UdhaariNumber = null);
