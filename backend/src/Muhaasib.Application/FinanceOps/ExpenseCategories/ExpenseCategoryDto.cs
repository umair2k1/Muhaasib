namespace Muhaasib.Application.FinanceOps.ExpenseCategories;

public record ExpenseCategoryDto(
    Guid Id,
    string Name,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
