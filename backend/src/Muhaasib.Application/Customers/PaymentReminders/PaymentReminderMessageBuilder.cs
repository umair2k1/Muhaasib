using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.WhatsAppShare;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.PaymentReminders;

public sealed record PaymentReminderDraftContent(
    string Message,
    string WhatsAppUrl,
    string SmsUrl,
    string? NormalizedPhone);

public static class PaymentReminderMessageBuilder
{
    public static int ComputeDaysOverdue(DateOnly? dueDate, DateOnly businessToday)
    {
        if (!dueDate.HasValue || businessToday <= dueDate.Value) return 0;
        return businessToday.DayNumber - dueDate.Value.DayNumber;
    }

    public static PaymentReminderDraftContent Build(
        string shopName,
        string customerName,
        string? customerPhone,
        decimal amountDue,
        string? invoiceNumber = null,
        DateOnly? dueDate = null,
        int daysOverdue = 0)
    {
        var safeShopName = string.IsNullOrWhiteSpace(shopName) ? "Muhaasib" : shopName.Trim();
        var safeCustomerName = string.IsNullOrWhiteSpace(customerName) ? "Customer" : customerName.Trim();
        var roundedDue = Math.Max(0m, decimal.Round(amountDue, 2));

        var sb = new StringBuilder();
        sb.AppendLine($"Hello {safeCustomerName},");
        sb.AppendLine($"Gentle payment reminder from {safeShopName}.");
        if (!string.IsNullOrWhiteSpace(invoiceNumber))
        {
            sb.AppendLine($"Bill Ref: {invoiceNumber.Trim()}");
            sb.AppendLine($"Amount Due: Rs. {roundedDue:0.00}");
        }
        else
        {
            sb.AppendLine($"Total Pending Balance: Rs. {roundedDue:0.00}");
        }

        if (dueDate.HasValue)
        {
            var dueDateLabel = dueDate.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            sb.AppendLine(daysOverdue > 0
                ? $"Due Date: {dueDateLabel} (Overdue by {daysOverdue} {(daysOverdue == 1 ? "day" : "days")})"
                : $"Due Date: {dueDateLabel}");
        }

        sb.AppendLine("Kindly arrange payment at your earliest convenience. Thank you!");

        var message = sb.ToString().TrimEnd();
        var normalizedPhone = GetWhatsAppBillShareHandler.NormalizeWhatsAppPhone(customerPhone);
        var encodedText = Uri.EscapeDataString(message);
        var whatsAppUrl = normalizedPhone is not null
            ? $"https://wa.me/{normalizedPhone}?text={encodedText}"
            : $"https://wa.me/?text={encodedText}";
        var smsUrl = normalizedPhone is not null
            ? $"sms:{normalizedPhone}?body={encodedText}"
            : $"sms:?body={encodedText}";

        return new PaymentReminderDraftContent(message, whatsAppUrl, smsUrl, normalizedPhone);
    }

    public static async Task<string> ResolveShopNameAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid? branchId,
        CancellationToken ct)
    {
        var profileSettings = await db.Set<Setting>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId
                && s.Key == "shop_profile"
                && (s.BranchId == branchId || s.BranchId == null))
            .Select(s => new { s.BranchId, s.ValueJson })
            .ToListAsync(ct);

        var branchSetting = branchId.HasValue
            ? profileSettings.FirstOrDefault(s => s.BranchId == branchId.Value)
            : null;
        var globalSetting = profileSettings.FirstOrDefault(s => s.BranchId == null);

        var profileName = TryExtractShopName(branchSetting?.ValueJson)
            ?? TryExtractShopName(globalSetting?.ValueJson);
        if (!string.IsNullOrWhiteSpace(profileName))
        {
            return profileName!;
        }

        if (branchId.HasValue)
        {
            var branchName = await db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == tenantId && b.Id == branchId.Value)
                .Select(b => b.Name)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(branchName))
            {
                return branchName.Trim();
            }
        }

        var tenantName = await db.Set<Tenant>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(ct);

        return string.IsNullOrWhiteSpace(tenantName) ? "Muhaasib" : tenantName.Trim();
    }

    private static string? TryExtractShopName(string? valueJson)
    {
        if (string.IsNullOrWhiteSpace(valueJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(valueJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var key in new[] { "shopName", "shop_name", "name" })
            {
                if (doc.RootElement.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String)
                {
                    var val = prop.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(val)) return val;
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        return null;
    }
}
