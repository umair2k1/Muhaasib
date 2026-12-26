using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Customers;

public static class PaymentReminderChannel
{
    public const string WhatsApp = "WHATSAPP";
    public const string Sms = "SMS";

    public static readonly IReadOnlyList<string> All = new[]
    {
        WhatsApp,
        Sms
    };

    public static string Normalize(string? rawChannel)
    {
        if (string.IsNullOrWhiteSpace(rawChannel))
        {
            throw new DomainValidationException(
                "invalid_reminder_channel",
                "Payment reminder channel must be WHATSAPP or SMS.");
        }

        var normalized = rawChannel.Trim().ToUpperInvariant();
        if (!All.Contains(normalized))
        {
            throw new DomainValidationException(
                "invalid_reminder_channel",
                $"Unknown payment reminder channel '{rawChannel}'. Allowed values: WHATSAPP, SMS.");
        }

        return normalized;
    }
}

/// <summary>
/// Append-only audit record capturing that a manual payment reminder was sent via WhatsApp or SMS.
/// Intentionally stores no customer PII snapshots (name, phone, rendered message) so DPDP
/// anonymization of <see cref="Customer"/> remains fully compatible with immutability.
/// </summary>
public class PaymentReminder
{
    public const int MaxNotesLength = 500;
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid? SaleId { get; private set; }
    public Guid? CustomerUdhaariId { get; private set; }
    public string Channel { get; private set; } = default!;
    public decimal AmountDueSnapshot { get; private set; }
    public DateOnly? DueDateSnapshot { get; private set; }
    public string? Notes { get; private set; }
    public Guid SentByUserId { get; private set; }
    public DateTimeOffset SentAt { get; private set; }
    public DateOnly SentDate { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }

    private PaymentReminder() { }

    public static PaymentReminder Create(
        Guid tenantId,
        Guid customerId,
        Guid? branchId,
        Guid? saleId,
        string channel,
        decimal amountDueSnapshot,
        DateOnly? dueDateSnapshot,
        string? notes,
        Guid sentByUserId,
        DateOnly sentDate,
        DateTimeOffset sentAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? customerUdhaariId = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "TenantId is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "CustomerId is required.");
        if (sentByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "SentByUserId is required.");
        if (saleId == Guid.Empty)
            throw new DomainValidationException("sale_not_found", "SaleId cannot be empty.");
        if (customerUdhaariId == Guid.Empty)
            throw new DomainValidationException("udhaari_not_found", "CustomerUdhaariId cannot be empty.");
        if (saleId.HasValue && customerUdhaariId.HasValue)
            throw new DomainValidationException("invalid_reminder_target", "A payment reminder cannot reference both a sale and a standalone udhaari entry.");
        if (amountDueSnapshot < 0m)
            throw new DomainValidationException("invalid_reminder_amount", "Reminder amount due snapshot cannot be negative.");
        if (amountDueSnapshot > MaxAmount)
            throw new DomainValidationException("invalid_reminder_amount", $"Reminder amount due snapshot must not exceed {MaxAmount:F2}.");
        if (decimal.Round(amountDueSnapshot, 2) != amountDueSnapshot)
            throw new DomainValidationException("invalid_reminder_amount", "Reminder amount due snapshot cannot have more than 2 decimal places.");

        var normalizedChannel = PaymentReminderChannel.Normalize(channel);
        var normalizedNotes = NormalizeOptionalNotes(notes);

        return new PaymentReminder
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = customerId,
            BranchId = branchId,
            SaleId = saleId,
            CustomerUdhaariId = customerUdhaariId,
            Channel = normalizedChannel,
            AmountDueSnapshot = amountDueSnapshot,
            DueDateSnapshot = dueDateSnapshot,
            Notes = normalizedNotes,
            SentByUserId = sentByUserId,
            SentAt = sentAt,
            SentDate = sentDate,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static PaymentReminder Rehydrate(
        Guid id,
        Guid tenantId,
        Guid customerId,
        Guid? branchId,
        Guid? saleId,
        string channel,
        decimal amountDueSnapshot,
        DateOnly? dueDateSnapshot,
        string? notes,
        Guid sentByUserId,
        DateOnly sentDate,
        DateTimeOffset sentAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? customerUdhaariId = null)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_reminder_id", "Reminder Id is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "TenantId is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "CustomerId is required.");
        if (sentByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "SentByUserId is required.");
        if (saleId == Guid.Empty)
            throw new DomainValidationException("sale_not_found", "SaleId cannot be empty.");
        if (customerUdhaariId == Guid.Empty)
            throw new DomainValidationException("udhaari_not_found", "CustomerUdhaariId cannot be empty.");
        if (saleId.HasValue && customerUdhaariId.HasValue)
            throw new DomainValidationException("invalid_reminder_target", "A payment reminder cannot reference both a sale and a standalone udhaari entry.");
        if (amountDueSnapshot < 0m || amountDueSnapshot > MaxAmount || decimal.Round(amountDueSnapshot, 2) != amountDueSnapshot)
            throw new DomainValidationException("invalid_reminder_amount", "Reminder amount due snapshot is invalid.");

        return new PaymentReminder
        {
            Id = id,
            TenantId = tenantId,
            CustomerId = customerId,
            BranchId = branchId,
            SaleId = saleId,
            CustomerUdhaariId = customerUdhaariId,
            Channel = PaymentReminderChannel.Normalize(channel),
            AmountDueSnapshot = amountDueSnapshot,
            DueDateSnapshot = dueDateSnapshot,
            Notes = NormalizeOptionalNotes(notes),
            SentByUserId = sentByUserId,
            SentAt = sentAt,
            SentDate = sentDate,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    private static string? NormalizeOptionalNotes(string? value)
    {
        if (value is null) return null;
        if (Customer.ContainsInvalidCharacters(value))
            throw new DomainValidationException("invalid_reminder_notes", "Reminder notes contain invalid characters.");

        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > MaxNotesLength)
            throw new DomainValidationException("invalid_reminder_notes", $"Reminder notes must be {MaxNotesLength} characters or fewer.");

        return trimmed;
    }
}
