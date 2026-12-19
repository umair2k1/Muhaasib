using System.Globalization;
using System.Text;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.WhatsAppShare;

public record GetWhatsAppBillShareQuery(Guid SaleId) : IRequest<WhatsAppBillShareDto>, IRepeatableReadRequest;

public record WhatsAppBillShareDto(
    Guid SaleId,
    string InvoiceNumber,
    string CustomerName,
    string? CustomerPhone,
    decimal GrandTotal,
    decimal AmountPaid,
    decimal Balance,
    string Message,
    string WhatsAppUrl,
    string InvoicePdfPath);

public class GetWhatsAppBillShareHandler : IRequestHandler<GetWhatsAppBillShareQuery, WhatsAppBillShareDto>
{
    private readonly IAppDbContext _db;
    private readonly IBusinessClock? _clock;

    public GetWhatsAppBillShareHandler(IAppDbContext db, IBusinessClock? clock = null)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<WhatsAppBillShareDto> Handle(GetWhatsAppBillShareQuery request, CancellationToken ct)
    {
        var sale = await _db.Set<Sale>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.SaleId, ct)
            ?? throw new DomainValidationException("sale_not_found", $"Sale with id '{request.SaleId}' was not found.");

        var branch = await _db.Set<Branch>()
            .AsNoTracking()
            .Where(b => b.Id == sale.BranchId)
            .Select(b => new { b.Name })
            .FirstOrDefaultAsync(ct);

        string? customerPhone = null;
        if (sale.CustomerId.HasValue)
        {
            customerPhone = await _db.Set<Customer>()
                .AsNoTracking()
                .Where(c => c.Id == sale.CustomerId.Value)
                .Select(c => c.Phone)
                .FirstOrDefaultAsync(ct);
        }

        var customerName = string.IsNullOrWhiteSpace(sale.CustomerName) ? "Customer" : sale.CustomerName.Trim();
        var shopName = string.IsNullOrWhiteSpace(branch?.Name) ? "Muhaasib" : branch!.Name.Trim();
        var balance = Math.Max(0m, sale.GrandTotal - sale.AmountPaid - sale.ExchangeCreditApplied);
        var localSaleDate = _clock is not null
            ? TimeZoneInfo.ConvertTime(sale.SaleDate, _clock.BusinessTimeZone)
            : sale.SaleDate;
        var dateLabel = localSaleDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        sb.AppendLine($"Hello {customerName},");
        sb.AppendLine($"Thank you for shopping at {shopName}!");
        sb.AppendLine($"Invoice: {sale.InvoiceNumber} ({dateLabel})");
        sb.AppendLine($"Total: Rs. {sale.GrandTotal:0.00}");
        sb.AppendLine($"Paid: Rs. {sale.AmountPaid:0.00}");
        if (balance > 0m)
        {
            sb.AppendLine($"Balance Due: Rs. {balance:0.00}");
        }
        var message = sb.ToString().TrimEnd();

        var normalizedPhone = NormalizeWhatsAppPhone(customerPhone);
        var encodedText = Uri.EscapeDataString(message);
        var whatsAppUrl = normalizedPhone is not null
            ? $"https://wa.me/{normalizedPhone}?text={encodedText}"
            : $"https://wa.me/?text={encodedText}";

        return new WhatsAppBillShareDto(
            SaleId: sale.Id,
            InvoiceNumber: sale.InvoiceNumber,
            CustomerName: customerName,
            CustomerPhone: customerPhone,
            GrandTotal: sale.GrandTotal,
            AmountPaid: sale.AmountPaid,
            Balance: balance,
            Message: message,
            WhatsAppUrl: whatsAppUrl,
            InvoicePdfPath: $"/api/sales/{sale.Id}/invoice.pdf");
    }

    public static string? NormalizeWhatsAppPhone(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone)) return null;
        var trimmed = rawPhone.Trim();
        var hasExplicitCountryCode = trimmed.StartsWith("+", StringComparison.Ordinal)
            || trimmed.StartsWith("00", StringComparison.Ordinal);
        var digits = new string(trimmed.Where(char.IsDigit).ToArray()).TrimStart('0');
        if (digits.Length == 0) return null;
        if (!hasExplicitCountryCode && digits.Length == 10) return $"91{digits}";
        return digits;
    }
}
