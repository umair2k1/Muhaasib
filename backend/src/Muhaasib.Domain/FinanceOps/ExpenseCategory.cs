using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.FinanceOps;

public class ExpenseCategory
{
    public const string Rent = "Rent";
    public const string Utilities = "Utilities";
    public const string Salaries = "Salaries";
    public const string Miscellaneous = "Miscellaneous";
    public const int MaxNameLength = 100;

    public static readonly IReadOnlyList<string> Suggested = new[]
    {
        Rent,
        Utilities,
        Salaries,
        Miscellaneous
    };

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = default!;
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private ExpenseCategory() { }

    public static ExpenseCategory Create(
        Guid tenantId,
        string name,
        DateTimeOffset? createdAt = null)
    {
        var normalizedName = ValidateName(name);
        var timestamp = createdAt ?? TimeProvider.System.GetUtcNow();

        return new ExpenseCategory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = normalizedName,
            IsActive = true,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
    }

    public static ExpenseCategory Rehydrate(
        Guid id,
        Guid tenantId,
        string name,
        bool isActive,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        var normalizedName = ValidateName(name);

        return new ExpenseCategory
        {
            Id = id,
            TenantId = tenantId,
            Name = normalizedName,
            IsActive = isActive,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt
        };
    }

    public void Rename(string name, DateTimeOffset? updatedAt = null)
    {
        Name = ValidateName(name);
        UpdatedAt = updatedAt ?? TimeProvider.System.GetUtcNow();
    }

    public void Activate(DateTimeOffset? updatedAt = null)
    {
        IsActive = true;
        UpdatedAt = updatedAt ?? TimeProvider.System.GetUtcNow();
    }

    public void Deactivate(DateTimeOffset? updatedAt = null)
    {
        IsActive = false;
        UpdatedAt = updatedAt ?? TimeProvider.System.GetUtcNow();
    }

    public static string ValidateName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > MaxNameLength)
        {
            throw new DomainValidationException(
                "invalid_expense_category",
                $"Expense category name is required and must be {MaxNameLength} characters or fewer.");
        }

        if (trimmed.Any(char.IsControl))
        {
            throw new DomainValidationException(
                "invalid_expense_category",
                "Expense category name contains invalid control characters.");
        }

        return trimmed;
    }
}
