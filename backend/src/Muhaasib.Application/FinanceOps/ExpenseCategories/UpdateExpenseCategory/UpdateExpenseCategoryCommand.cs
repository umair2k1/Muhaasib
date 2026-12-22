using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.FinanceOps.ExpenseCategories.UpdateExpenseCategory;

public record UpdateExpenseCategoryCommand(Guid Id, string Name, bool? IsActive = null)
    : IRequest<ExpenseCategoryDto>, IRequiresOwner, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "expense_categories.update";
    public bool IdempotencyRequired => false;
}

public class UpdateExpenseCategoryValidator : AbstractValidator<UpdateExpenseCategoryCommand>
{
    public UpdateExpenseCategoryValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty().WithErrorCode("invalid_expense_category").WithMessage("Expense category ID is required.");

        RuleFor(x => x.Name)
            .NotEmpty().WithErrorCode("invalid_expense_category").WithMessage("Expense category name is required.")
            .MaximumLength(ExpenseCategory.MaxNameLength).WithErrorCode("invalid_expense_category")
            .Must(n => n is null || !n.Any(char.IsControl)).WithErrorCode("invalid_expense_category")
            .WithMessage("Expense category name contains invalid control characters.");
    }
}

public class UpdateExpenseCategoryHandler : IRequestHandler<UpdateExpenseCategoryCommand, ExpenseCategoryDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public UpdateExpenseCategoryHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _audit = audit;
    }

    public async Task<ExpenseCategoryDto> Handle(UpdateExpenseCategoryCommand request, CancellationToken ct)
    {
        var category = await _db.Set<ExpenseCategory>()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == request.Id, ct)
            ?? throw new DomainException("expense_category_not_found", $"Expense category '{request.Id}' was not found.");

        var normalized = ExpenseCategory.ValidateName(request.Name);
        var normalizedLower = normalized.ToLowerInvariant();

        var duplicate = await _db.Set<ExpenseCategory>()
            .AsNoTracking()
            .AnyAsync(c => c.TenantId == _scope.TenantId && c.Id != category.Id && c.Name.ToLower() == normalizedLower, ct);
        if (duplicate)
        {
            throw new DomainException(
                "expense_category_name_taken",
                $"An expense category named '{normalized}' already exists.");
        }

        var now = _clock.UtcNow;
        var previousName = category.Name;
        var previousActive = category.IsActive;

        category.Rename(normalized, now);
        if (request.IsActive.HasValue)
        {
            if (request.IsActive.Value)
                category.Activate(now);
            else
                category.Deactivate(now);
        }

        await _audit.WriteAsync(_branchContext.CurrentBranchId, "expense_category.updated", "ExpenseCategory",
            category.Id.ToString(),
            new { PreviousName = previousName, category.Name, PreviousIsActive = previousActive, category.IsActive },
            ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ExpenseCategoryResolver.IsUniqueViolation(ex))
        {
            throw new DomainException(
                "expense_category_name_taken",
                $"An expense category named '{normalized}' already exists.");
        }

        return new ExpenseCategoryDto(category.Id, category.Name, category.IsActive, category.CreatedAt, category.UpdatedAt);
    }
}
