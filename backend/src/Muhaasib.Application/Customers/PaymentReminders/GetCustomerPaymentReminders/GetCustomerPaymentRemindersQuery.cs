using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;

namespace Muhaasib.Application.Customers.PaymentReminders.GetCustomerPaymentReminders;

public record GetCustomerPaymentRemindersQuery(
    Guid CustomerId,
    Guid? SaleId = null,
    int Page = 1,
    int PageSize = 50
) : IRequest<PagedResult<PaymentReminderDto>>, IReadOnlyRequest;
