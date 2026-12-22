using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Cash;

public record GetFinancialAccountsQuery(
    string? AccountType = null,
    Guid? BranchId = null,
    bool IncludeInactive = false)
    : IRequest<IReadOnlyList<FinancialAccountDto>>, IReportingRequest;

public class GetFinancialAccountsHandler
    : IRequestHandler<GetFinancialAccountsQuery, IReadOnlyList<FinancialAccountDto>>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetFinancialAccountsHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<FinancialAccountDto>> Handle(
        GetFinancialAccountsQuery request,
        CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var query = _db.Set<FinancialAccount>()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId);

        if (!request.IncludeInactive)
            query = query.Where(a => a.IsActive);

        if (!string.IsNullOrWhiteSpace(request.AccountType))
        {
            var canonicalType = FinancialAccountType.ValidateOrThrow(request.AccountType);
            query = query.Where(a => a.AccountType == canonicalType);
        }

        if (!_scope.AllBranches)
        {
            query = query.Where(a => !a.BranchId.HasValue || _scope.BranchIds.Contains(a.BranchId.Value));
        }

        if (request.BranchId.HasValue)
        {
            query = query.Where(a => a.BranchId == request.BranchId.Value);
        }

        var accounts = await query
            .OrderBy(a => a.AccountType)
            .ThenBy(a => a.Code)
            .ToListAsync(ct);

        return await CashHelper.BuildAccountDtosAsync(_db, _scope.TenantId, accounts, ct);
    }
}

public record GetFinancialAccountLedgerQuery(
    Guid AccountId,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null)
    : IRequest<FinancialAccountLedgerResponseDto>, IReportingRequest;

public class GetFinancialAccountLedgerHandler
    : IRequestHandler<GetFinancialAccountLedgerQuery, FinancialAccountLedgerResponseDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetFinancialAccountLedgerHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<FinancialAccountLedgerResponseDto> Handle(
        GetFinancialAccountLedgerQuery request,
        CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var account = await _db.Set<FinancialAccount>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AccountId, ct)
            ?? throw new DomainValidationException("financial_account_not_found", $"Financial account '{request.AccountId}' was not found.");

        if (!_scope.AllBranches && account.BranchId.HasValue && !_scope.BranchIds.Contains(account.BranchId.Value))
            throw new DomainException("forbidden", "You do not have access to this account's branch.");

        var accountDto = (await CashHelper.BuildAccountDtosAsync(_db, _scope.TenantId, new[] { account }, ct))[0];

        decimal openingBalance = 0m;
        if (request.FromDate.HasValue)
        {
            openingBalance = await _db.Set<FinancialAccountLedgerEntry>()
                .AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId
                    && e.AccountId == account.Id
                    && e.EntryDate < request.FromDate.Value)
                .SumAsync(e => (decimal?)(e.Debit - e.Credit), ct) ?? 0m;
        }

        var entriesQuery = _db.Set<FinancialAccountLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.AccountId == account.Id);

        if (request.FromDate.HasValue)
            entriesQuery = entriesQuery.Where(e => e.EntryDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            entriesQuery = entriesQuery.Where(e => e.EntryDate <= request.ToDate.Value);

        var rows = await entriesQuery
            .OrderBy(e => e.EntryDate)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        decimal running = openingBalance;
        var dtos = new List<FinancialAccountLedgerEntryDto>(rows.Count);
        foreach (var row in rows)
        {
            running += row.Debit - row.Credit;
            dtos.Add(new FinancialAccountLedgerEntryDto(
                row.Id,
                row.AccountId,
                account.Code,
                account.Name,
                row.BranchId,
                row.EntryType,
                row.Debit,
                row.Credit,
                running,
                row.EntryDate,
                row.TransferId,
                row.RefType,
                row.RefId,
                row.Notes,
                row.RecordedByUserId,
                row.DeviceId,
                row.OperationId,
                row.CreatedAt));
        }

        return new FinancialAccountLedgerResponseDto(accountDto, dtos, openingBalance, running);
    }
}
