using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.FinanceOps.ExpenseCategories.SetExpenseCategoryStatus;

public record SetExpenseCategoryStatusCommand(Guid Id, bool IsActive)
    : IRequest<ExpenseCategoryDto>, IRequiresOwner, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => IsActive ? "expense_categories.activate" : "expense_categories.deactivate";
    public bool IdempotencyRequired => false;
}

public class SetExpenseCategoryStatusHandler : IRequestHandler<SetExpenseCategoryStatusCommand, ExpenseCategoryDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public SetExpenseCategoryStatusHandler(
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

    public async Task<ExpenseCategoryDto> Handle(SetExpenseCategoryStatusCommand request, CancellationToken ct)
    {
        var category = await _db.Set<ExpenseCategory>()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == request.Id, ct)
            ?? throw new DomainException("expense_category_not_found", $"Expense category '{request.Id}' was not found.");

        var now = _clock.UtcNow;
        if (request.IsActive)
            category.Activate(now);
        else
            category.Deactivate(now);

        await _audit.WriteAsync(
            _branchContext.CurrentBranchId,
            request.IsActive ? "expense_category.activated" : "expense_category.deactivated",
            "ExpenseCategory",
            category.Id.ToString(),
            new { category.Name, category.IsActive },
            ct);

        await _db.SaveChangesAsync(ct);

        return new ExpenseCategoryDto(category.Id, category.Name, category.IsActive, category.CreatedAt, category.UpdatedAt);
    }
}
