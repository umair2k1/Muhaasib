using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Assignments.CreateWasooliAssignments;

public record WasooliAssignmentItemInput(
    Guid CustomerId,
    Guid? BranchId = null,
    decimal? TargetAmount = null,
    DateOnly? DueDate = null,
    string? Notes = null);

public record CreateWasooliAssignmentsCommand(
    Guid WorkerUserId,
    IReadOnlyList<WasooliAssignmentItemInput> Items)
    : IRequest<IReadOnlyList<WasooliAssignmentDto>>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.WasooliManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"wasooli.assignments.create:{WorkerUserId}";
    public bool IdempotencyRequired => false;
}

public class CreateWasooliAssignmentsValidator : AbstractValidator<CreateWasooliAssignmentsCommand>
{
    public CreateWasooliAssignmentsValidator()
    {
        RuleFor(x => x.WorkerUserId).NotEmpty();
        RuleFor(x => x.Items).NotEmpty().WithMessage("At least one customer assignment is required.");
        RuleForEach(x => x.Items).NotNull().WithMessage("Each customer assignment must not be null.");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.CustomerId).NotEmpty();
            item.RuleFor(i => i.BranchId).NotEqual(Guid.Empty).When(i => i.BranchId.HasValue);
            item.RuleFor(i => i.TargetAmount).GreaterThan(0m).When(i => i.TargetAmount.HasValue);
            item.RuleFor(i => i.Notes).MaximumLength(WasooliAssignment.MaxNotesLength);
        });
    }
}

public class CreateWasooliAssignmentsHandler
    : IRequestHandler<CreateWasooliAssignmentsCommand, IReadOnlyList<WasooliAssignmentDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;

    public CreateWasooliAssignmentsHandler(
        IAppDbContext db,
        IAccessScope scope,
        IAuditWriter audit,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
        _clock = clock;
    }

    public async Task<IReadOnlyList<WasooliAssignmentDto>> Handle(
        CreateWasooliAssignmentsCommand request,
        CancellationToken ct)
    {
        await WasooliHelper.EnsureManageAccessAsync(
            _db, _scope, "You do not have permission to manage wasooli assignments.", ct);

        var worker = await WasooliHelper.LoadTenantUserOrThrowAsync(
            _db, _scope.TenantId, request.WorkerUserId, "invalid_worker_user_id", "Worker user", ct);
        if (!worker.IsActive)
            throw new DomainValidationException("invalid_worker_user_id", $"Worker '{worker.DisplayName}' is inactive.");

        var customerIds = request.Items.Select(i => i.CustomerId).Distinct().ToList();
        var existingCustomerIds = await _db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == _scope.TenantId && customerIds.Contains(c.Id))
            .Select(c => c.Id)
            .ToHashSetAsync(ct);

        foreach (var cid in customerIds)
        {
            if (!existingCustomerIds.Contains(cid))
                throw new DomainValidationException("customer_not_found", $"Customer '{cid}' was not found.");
        }

        var branchIds = request.Items.Where(i => i.BranchId.HasValue).Select(i => i.BranchId!.Value).Distinct().ToList();
        foreach (var bid in branchIds)
        {
            await WasooliHelper.LoadTenantBranchOrThrowAsync(_db, _scope.TenantId, bid, requireActive: true, requireCashBalance: false, ct);
        }

        // Prevent duplicates within the request itself.
        var seenInBatch = new HashSet<(Guid CustomerId, Guid BranchKey)>();
        foreach (var item in request.Items)
        {
            if (!seenInBatch.Add((item.CustomerId, item.BranchId ?? Guid.Empty)))
            {
                throw new DomainValidationException(
                    "wasooli_assignment_duplicate",
                    "Duplicate customer assignment for the same worker and branch in request.");
            }
        }

        var existingActiveKeys = (await _db.Set<WasooliAssignment>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId
                && a.WorkerUserId == request.WorkerUserId
                && a.Status == WasooliAssignmentStatus.Active
                && customerIds.Contains(a.CustomerId))
            .Select(a => new { a.CustomerId, a.BranchId })
            .ToListAsync(ct))
            .Select(x => (x.CustomerId, BranchKey: x.BranchId ?? Guid.Empty))
            .ToHashSet();

        var now = _clock.UtcNow;
        var created = new List<WasooliAssignment>(request.Items.Count);
        foreach (var item in request.Items)
        {
            if (existingActiveKeys.Contains((item.CustomerId, item.BranchId ?? Guid.Empty)))
            {
                throw new DomainValidationException(
                    "wasooli_assignment_duplicate",
                    $"An active assignment already exists for customer '{item.CustomerId}' and worker '{worker.DisplayName}'.");
            }

            created.Add(WasooliAssignment.Create(
                _scope.TenantId,
                request.WorkerUserId,
                item.CustomerId,
                _scope.UserId,
                now,
                item.BranchId,
                item.TargetAmount,
                item.DueDate,
                item.Notes));
        }

        await _db.Set<WasooliAssignment>().AddRangeAsync(created, ct);

        foreach (var a in created)
        {
            await _audit.WriteAsync(
                a.BranchId,
                "wasooli.assignment_created",
                "WasooliAssignment",
                a.Id.ToString(),
                new { a.WorkerUserId, a.CustomerId, a.BranchId, a.TargetAmount, a.DueDate },
                ct);
        }

        await _db.SaveChangesAsync(ct);

        return await WasooliHelper.BuildAssignmentDtosAsync(_db, _scope.TenantId, created, recentPaymentsLimit: 10, ct);
    }
}
