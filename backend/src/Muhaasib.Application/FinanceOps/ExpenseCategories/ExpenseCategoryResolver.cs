using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.ExpenseCategories;

internal static class ExpenseCategoryResolver
{
    public static async Task<ExpenseCategory> ResolveActiveAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid? categoryId,
        string? categoryName,
        CancellationToken ct)
    {
        ExpenseCategory? category;

        if (categoryId.HasValue)
        {
            if (categoryId.Value == Guid.Empty)
                throw new DomainValidationException("invalid_expense_category", "Category ID cannot be empty.");

            category = await db.Set<ExpenseCategory>()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == categoryId.Value, ct);
        }
        else if (!string.IsNullOrWhiteSpace(categoryName))
        {
            var normalized = categoryName.Trim().ToLowerInvariant();
            category = await db.Set<ExpenseCategory>()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Name.Trim().ToLower() == normalized, ct);
        }
        else
        {
            throw new DomainValidationException("expense_category_required", "Category is required.");
        }

        if (category is null)
        {
            throw new DomainException(
                "expense_category_not_found",
                categoryId.HasValue
                    ? $"Expense category '{categoryId.Value}' was not found."
                    : $"Expense category '{categoryName!.Trim()}' was not found.");
        }

        if (!category.IsActive)
        {
            throw new DomainValidationException(
                "expense_category_inactive",
                $"Expense category '{category.Name}' is inactive and cannot be used for new expenses.");
        }

        if (!string.IsNullOrWhiteSpace(categoryName)
            && !string.Equals(category.Name, categoryName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                "invalid_expense_category",
                $"Expense category name '{categoryName.Trim()}' does not match category ID '{category.Id}'.");
        }

        return category;
    }

    public static bool IsUniqueViolation(DbUpdateException ex)
    {
        var current = ex.InnerException;
        while (current is not null)
        {
            if (current is DbException dbEx && string.Equals(dbEx.SqlState, "23505", StringComparison.Ordinal))
                return true;
            if (current.Message.Contains("ux_expense_categories_tenant_name", StringComparison.OrdinalIgnoreCase)
                || current.Message.Contains("23505", StringComparison.OrdinalIgnoreCase))
                return true;
            current = current.InnerException;
        }
        return false;
    }
}
