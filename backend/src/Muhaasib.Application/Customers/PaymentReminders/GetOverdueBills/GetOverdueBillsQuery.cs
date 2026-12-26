using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.PaymentReminders.GetOverdueBills;

public record GetOverdueBillsQuery(
    Guid? BranchId = null,
    int? MinDaysOverdue = null,
    bool IncludeUpcoming = false,
    bool IncludeWithoutDueDate = false,
    string? Search = null,
    string SortBy = "daysOverdue",
    string SortDirection = "desc",
    int Page = 1,
    int PageSize = 50
) : IRequest<OverdueBillsReportDto>, IRepeatableReadRequest;

public record OverdueBillDto(
    Guid? SaleId,
    string InvoiceNumber,
    Guid BranchId,
    string BranchName,
    Guid CustomerId,
    string CustomerName,
    string? CustomerPhone,
    DateTimeOffset SaleDate,
    DateOnly? DueDate,
    int DaysOverdue,
    bool IsOverdue,
    decimal GrandTotal,
    decimal AmountPaid,
    decimal ExchangeCreditApplied,
    decimal AmountDue,
    DateTimeOffset? LastReminderAt,
    string? LastReminderChannel,
    int ReminderCount,
    string SuggestedMessage,
    string WhatsAppUrl,
    string SmsUrl,
    Guid? CustomerUdhaariId = null,
    string? UdhaariType = null,
    string ItemType = "Invoice");

public record OverdueBillsReportDto(
    IReadOnlyList<OverdueBillDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    decimal TotalAmountDue,
    decimal TotalOverdueAmount,
    int OverdueCustomerCount,
    DateOnly BusinessDate);
