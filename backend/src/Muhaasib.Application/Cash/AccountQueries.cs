using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Wasooli;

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

        var isWasooliManager = await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.WasooliManage, ct);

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

        // Enforce Wasooli worker-ownership rule before reading dedicated worker-cash balances (CWE-862).
        if (!isWasooliManager)
        {
            query = query.Where(a =>
                a.AccountType != FinancialAccountType.WorkerCash
                || a.OwnerUserId == _scope.UserId);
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

        if (account.AccountType == FinancialAccountType.WorkerCash)
        {
            var isWasooliManager = await CashHelper.HasLiveOwnerOrPermissionAsync(
                _db, _scope.TenantId, _scope.UserId, PermissionCatalog.WasooliManage, ct);
            if (!isWasooliManager && account.OwnerUserId != _scope.UserId)
                throw new DomainException("forbidden", "Workers can only view their own cash-in-hand ledger.");
        }

        var accountDto = (await CashHelper.BuildAccountDtosAsync(_db, _scope.TenantId, new[] { account }, ct))[0];

        if (account.AccountType == FinancialAccountType.WorkerCash && account.OwnerUserId.HasValue)
        {
            return await BuildWorkerCashStatementAsync(account, accountDto, request.FromDate, request.ToDate, ct);
        }

        if (account.AccountType == FinancialAccountType.SupplierPayables)
        {
            return await BuildSupplierPayablesStatementAsync(account, accountDto, request.FromDate, request.ToDate, ct);
        }

        if (account.AccountType == FinancialAccountType.CustomerSavingsLiability)
        {
            return await BuildSavingsLiabilityStatementAsync(account, accountDto, request.FromDate, request.ToDate, ct);
        }

        return await BuildStandardAccountStatementAsync(account, accountDto, request.FromDate, request.ToDate, ct);
    }

    private async Task<FinancialAccountLedgerResponseDto> BuildStandardAccountStatementAsync(
        FinancialAccount account,
        FinancialAccountDto accountDto,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        decimal openingBalance = 0m;
        if (fromDate.HasValue)
        {
            openingBalance = await _db.Set<FinancialAccountLedgerEntry>()
                .AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId
                    && e.AccountId == account.Id
                    && e.EntryDate < fromDate.Value)
                .SumAsync(e => (decimal?)(e.Debit - e.Credit), ct) ?? 0m;
        }

        var entriesQuery = _db.Set<FinancialAccountLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.AccountId == account.Id);

        if (fromDate.HasValue)
            entriesQuery = entriesQuery.Where(e => e.EntryDate >= fromDate.Value);
        if (toDate.HasValue)
            entriesQuery = entriesQuery.Where(e => e.EntryDate <= toDate.Value);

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

    private async Task<FinancialAccountLedgerResponseDto> BuildWorkerCashStatementAsync(
        FinancialAccount account,
        FinancialAccountDto accountDto,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        var workerId = account.OwnerUserId!.Value;
        decimal opening = fromDate.HasValue
            ? await _db.Set<WorkerCashLedgerEntry>()
                .AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId && e.WorkerUserId == workerId && e.EntryDate < fromDate.Value)
                .SumAsync(e => (decimal?)(e.Debit - e.Credit), ct) ?? 0m
            : 0m;

        var query = _db.Set<WorkerCashLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.WorkerUserId == workerId);
        if (fromDate.HasValue) query = query.Where(e => e.EntryDate >= fromDate.Value);
        if (toDate.HasValue) query = query.Where(e => e.EntryDate <= toDate.Value);

        var rows = await query.OrderBy(e => e.EntryDate).ThenBy(e => e.Id).ToListAsync(ct);
        decimal running = opening;
        var dtos = rows.Select(r =>
        {
            running += r.Debit - r.Credit;
            return new FinancialAccountLedgerEntryDto(
                r.Id, account.Id, account.Code, account.Name, r.BranchId,
                r.EntryType, r.Debit, r.Credit, running, r.EntryDate,
                null, "WorkerCashLedger", r.RefId, null, r.RecordedByUserId,
                r.DeviceId, r.OperationId, r.CreatedAt);
        }).ToList();

        return new FinancialAccountLedgerResponseDto(accountDto, dtos, opening, running);
    }

    private async Task<FinancialAccountLedgerResponseDto> BuildSupplierPayablesStatementAsync(
        FinancialAccount account,
        FinancialAccountDto accountDto,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        // SupplierPayables normal balance is Credit - Debit.
        decimal opening = fromDate.HasValue
            ? await _db.Set<SupplierLedgerEntry>()
                .AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId && e.EntryDate < fromDate.Value)
                .SumAsync(e => (decimal?)(e.Credit - e.Debit), ct) ?? 0m
            : 0m;

        var query = _db.Set<SupplierLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId);
        if (fromDate.HasValue) query = query.Where(e => e.EntryDate >= fromDate.Value);
        if (toDate.HasValue) query = query.Where(e => e.EntryDate <= toDate.Value);

        var rows = await query.OrderBy(e => e.EntryDate).ThenBy(e => e.Id).ToListAsync(ct);
        decimal running = opening;
        var dtos = rows.Select(r =>
        {
            running += r.Credit - r.Debit;
            return new FinancialAccountLedgerEntryDto(
                r.Id, account.Id, account.Code, account.Name, r.BranchId,
                r.EntryType, r.Debit, r.Credit, running, r.EntryDate,
                null, "SupplierLedger", r.RefId ?? r.SupplierId.ToString(), null, account.CreatedByUserId,
                null, null, r.CreatedAt);
        }).ToList();

        return new FinancialAccountLedgerResponseDto(accountDto, dtos, opening, running);
    }

    private async Task<FinancialAccountLedgerResponseDto> BuildSavingsLiabilityStatementAsync(
        FinancialAccount account,
        FinancialAccountDto accountDto,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        // CustomerSavingsLiability normal balance is Credit - Debit.
        decimal opening = fromDate.HasValue
            ? await _db.Set<CustomerSavingsLedgerEntry>()
                .AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId && e.EntryDate < fromDate.Value)
                .SumAsync(e => (decimal?)(e.Credit - e.Debit), ct) ?? 0m
            : 0m;

        var query = _db.Set<CustomerSavingsLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId);
        if (fromDate.HasValue) query = query.Where(e => e.EntryDate >= fromDate.Value);
        if (toDate.HasValue) query = query.Where(e => e.EntryDate <= toDate.Value);

        var rows = await query.OrderBy(e => e.EntryDate).ThenBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(ct);
        long seq = 0;
        decimal running = opening;
        var dtos = rows.Select(r =>
        {
            running += r.Credit - r.Debit;
            return new FinancialAccountLedgerEntryDto(
                ++seq, account.Id, account.Code, account.Name, r.BranchId,
                r.EntryType, r.Debit, r.Credit, running, r.EntryDate,
                null, "CustomerSavingsLedger", r.Id.ToString(), r.Notes, r.RecordedByUserId,
                r.DeviceId, r.OperationId, r.CreatedAt);
        }).ToList();

        return new FinancialAccountLedgerResponseDto(accountDto, dtos, opening, running);
    }
}
