using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.GetEmployeeAdvanceById;

public record GetEmployeeAdvanceByIdQuery(Guid Id) : IRequest<EmployeeAdvanceDetailDto>, IRequiresOwner;

public class GetEmployeeAdvanceByIdHandler : IRequestHandler<GetEmployeeAdvanceByIdQuery, EmployeeAdvanceDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetEmployeeAdvanceByIdHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public Task<EmployeeAdvanceDetailDto> Handle(GetEmployeeAdvanceByIdQuery request, CancellationToken ct)
        => LoadDetailAsync(_db, _scope.TenantId, request.Id, ct);

    internal static async Task<EmployeeAdvanceDetailDto> LoadDetailAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid advanceId,
        CancellationToken ct)
    {
        var advance = await db.Set<EmployeeAdvance>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == advanceId, ct)
            ?? throw new DomainException("employee_advance_not_found", $"Employee advance '{advanceId}' was not found.");

        var advanceDtos = await EmployeeAdvanceHelper.MapAdvanceDtosAsync(db, tenantId, [advance], ct);

        var entries = await db.Set<EmployeeAdvanceLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.AdvanceId == advance.Id)
            .OrderBy(e => e.EntryDate)
            .ThenBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var reversedIds = entries
            .Where(e => e.ReversedEntryId.HasValue)
            .Select(e => e.ReversedEntryId!.Value)
            .ToHashSet();

        var userNames = await EmployeeAdvanceHelper.LoadUserNamesAsync(
            db, tenantId, entries.Select(e => e.RecordedByUserId), ct);
        var branchNames = await EmployeeAdvanceHelper.LoadBranchNamesAsync(
            db, tenantId, entries.Where(e => e.BranchId.HasValue).Select(e => e.BranchId!.Value), ct);

        var entryDtos = entries.Select(e => new EmployeeAdvanceLedgerEntryDto(
            e.Id,
            e.AdvanceId,
            e.EmployeeUserId,
            e.BranchId,
            e.BranchId.HasValue ? branchNames.GetValueOrDefault(e.BranchId.Value, string.Empty) : null,
            e.EntryType,
            e.Debit,
            e.Credit,
            e.EntryDate,
            e.PaymentMode,
            e.PaymentAccountId,
            e.LinkedExpenseId,
            e.ReversedEntryId,
            reversedIds.Contains(e.Id),
            e.Reference,
            e.Notes,
            e.RecordedByUserId,
            userNames.GetValueOrDefault(e.RecordedByUserId, string.Empty),
            e.DeviceId,
            e.OperationId,
            e.CreatedAt)).ToList();

        return new EmployeeAdvanceDetailDto(advanceDtos[0], entryDtos);
    }
}
