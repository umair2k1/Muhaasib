using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.FinanceOps.ExpenseCategories.CreateExpenseCategory;

public record CreateExpenseCategoryCommand(string Name)
    : IRequest<ExpenseCategoryDto>, IRequiresOwner, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "expense_categories.create";
    public bool IdempotencyRequired => false;
}

public class CreateExpenseCategoryValidator : AbstractValidator<CreateExpenseCategoryCommand>
{
    public CreateExpenseCategoryValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithErrorCode("invalid_expense_category").WithMessage("Expense category name is required.")
            .MaximumLength(ExpenseCategory.MaxNameLength).WithErrorCode("invalid_expense_category")
            .Must(n => n is null || !n.Any(char.IsControl)).WithErrorCode("invalid_expense_category")
            .WithMessage("Expense category name contains invalid control characters.");
    }
}

public class CreateExpenseCategoryHandler : IRequestHandler<CreateExpenseCategoryCommand, ExpenseCategoryDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public CreateExpenseCategoryHandler(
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

    public async Task<ExpenseCategoryDto> Handle(CreateExpenseCategoryCommand request, CancellationToken ct)
    {
        var normalized = ExpenseCategory.ValidateName(request.Name);
        var normalizedLower = normalized.ToLowerInvariant();

        var exists = await _db.Set<ExpenseCategory>()
            .AsNoTracking()
            .AnyAsync(c => c.TenantId == _scope.TenantId && c.Name.ToLower() == normalizedLower, ct);
        if (exists)
        {
            throw new DomainException(
                "expense_category_name_taken",
                $"An expense category named '{normalized}' already exists.");
        }

        var category = ExpenseCategory.Create(_scope.TenantId, normalized, _clock.UtcNow);
        await _db.Set<ExpenseCategory>().AddAsync(category, ct);
        await _audit.WriteAsync(_branchContext.CurrentBranchId, "expense_category.created", "ExpenseCategory",
            category.Id.ToString(), new { category.Name }, ct);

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
