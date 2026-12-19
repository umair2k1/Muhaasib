using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Customers;

public class Customer
{
    public const int MaxAddressLength = 500;
    public const int MaxLabelsCount = 20;
    public const int MaxLabelLength = 50;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = default!;
    public string? Phone { get; private set; }
    public string? Gstin { get; private set; }
    public string? Address { get; private set; }
    public List<string> Labels { get; private set; } = new();
    public decimal TotalPurchases { get; private set; }
    public decimal? CreditLimit { get; private set; }
    public string? CreditLimitBreachMode { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DesktopId { get; private set; }

    private Customer() { }

    public static Customer Create(
        Guid tenantId,
        string name,
        string? phone,
        string? gstin,
        DateTimeOffset? createdAt = null,
        string? address = null,
        IEnumerable<string>? labels = null,
        string? creditLimitBreachMode = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Customer name is required.", nameof(name));
        return new Customer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = name.Trim(),
            Phone = phone,
            Gstin = gstin,
            Address = NormalizeAddress(address),
            Labels = NormalizeLabels(labels),
            CreditLimitBreachMode = Customers.CreditLimitBreachMode.NormalizeOptional(creditLimitBreachMode),
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static Customer Rehydrate(
        Guid id, Guid tenantId, string name, string? phone, string? gstin,
        decimal totalPurchases, decimal? creditLimit, DateTimeOffset createdAt,
        string? desktopId = null,
        string? address = null,
        IEnumerable<string>? labels = null,
        string? creditLimitBreachMode = null)
    {
        return new Customer
        {
            Id = id,
            TenantId = tenantId,
            Name = name,
            Phone = phone,
            Gstin = gstin,
            Address = NormalizeAddress(address),
            Labels = NormalizeLabels(labels),
            TotalPurchases = totalPurchases,
            CreditLimit = creditLimit,
            CreditLimitBreachMode = Customers.CreditLimitBreachMode.NormalizeOptional(creditLimitBreachMode),
            CreatedAt = createdAt,
            DesktopId = desktopId
        };
    }

    public void SetDesktopId(string? desktopId) => DesktopId = desktopId;

    public void UpdateProfile(string name, string? phone, string? gstin)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Customer name is required.", nameof(name));
        Name = name.Trim();
        Phone = phone;
        Gstin = gstin;
    }

    public void SetAddress(string? address) => Address = NormalizeAddress(address);

    public void SetLabels(IEnumerable<string>? labels) => Labels = NormalizeLabels(labels);

    public static string? NormalizeAddress(string? address)
    {
        if (address is null) return null;
        if (ContainsInvalidCharacters(address))
            throw new DomainValidationException("invalid_customer_address", "Customer address contains invalid characters.");
        var trimmed = address.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > MaxAddressLength)
            throw new DomainValidationException("invalid_customer_address", $"Customer address must be {MaxAddressLength} characters or fewer.");
        return trimmed;
    }

    public static List<string> NormalizeLabels(IEnumerable<string>? labels)
    {
        if (labels is null) return new List<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in labels)
        {
            if (raw is null)
                throw new DomainValidationException("invalid_customer_label", "Customer labels cannot contain null entries.");
            if (ContainsInvalidCharacters(raw))
                throw new DomainValidationException("invalid_customer_label", "Customer label contains invalid characters.");

            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
                throw new DomainValidationException("invalid_customer_label", "Customer labels cannot be blank.");
            if (trimmed.Length > MaxLabelLength)
                throw new DomainValidationException("invalid_customer_label", $"Each customer label must be {MaxLabelLength} characters or fewer.");

            if (seen.Add(trimmed))
            {
                if (result.Count >= MaxLabelsCount)
                    throw new DomainValidationException("invalid_customer_labels", $"A customer can have at most {MaxLabelsCount} labels.");
                result.Add(trimmed);
            }
        }

        return result;
    }

    public static bool ContainsInvalidCharacters(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '\0') return true;
            if (char.IsHighSurrogate(ch))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1])) return true;
                i++;
            }
            else if (char.IsLowSurrogate(ch))
            {
                return true;
            }
        }

        return false;
    }

    public void AddToTotalPurchases(decimal amount)
    {
        if (amount < 0) throw new DomainValidationException("invalid_amount", "Amount cannot be negative.");
        TotalPurchases += amount;
    }

    public void SubtractFromTotalPurchases(decimal amount)
    {
        if (amount < 0) throw new DomainValidationException("invalid_amount", "Amount cannot be negative.");
        TotalPurchases = Math.Max(0, TotalPurchases - amount);
    }

    public void SetCreditLimit(decimal? limit)
    {
        if (limit is not null && limit < 0)
            throw new DomainValidationException("invalid_credit_limit", "Credit limit cannot be negative.");
        CreditLimit = limit;
    }

    public void SetCreditLimitBreachMode(string? mode)
    {
        CreditLimitBreachMode = Customers.CreditLimitBreachMode.NormalizeOptional(mode);
    }

    public void Anonymize()
    {
        Name = "Anonymized Customer";
        Phone = null;
        Gstin = null;
        Address = null;
        Labels = new List<string>();
    }
}
