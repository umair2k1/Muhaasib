using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Savings;

public record GetSavingsAccountsQuery(string? Status = null, string? Search = null)
    : IRequest<IReadOnlyList<CustomerSavingsAccountDto>>, IReadOnlyRequest;

public class GetSavingsAccountsHandler : IRequestHandler<GetSavingsAccountsQuery, IReadOnlyList<CustomerSavingsAccountDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetSavingsAccountsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<CustomerSavingsAccountDto>> Handle(GetSavingsAccountsQuery request, CancellationToken ct)
    {
        var query = _db.Set<CustomerSavingsAccount>()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId);

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!SavingsAccountStatus.TryNormalize(request.Status, out var status))
                throw new DomainValidationException("invalid_savings_account_status", $"Invalid savings status '{request.Status}'.");
            query = query.Where(a => a.Status == status);
        }

        var accounts = await query
            .OrderByDescending(a => a.UpdatedAt)
            .ThenBy(a => a.Id)
            .ToListAsync(ct);

        if (accounts.Count == 0)
            return Array.Empty<CustomerSavingsAccountDto>();

        var customerIds = accounts.Select(a => a.CustomerId).Distinct().ToList();
        var accountIds = accounts.Select(a => a.Id).ToList();

        var customers = await _db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == _scope.TenantId && customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name, c.Phone })
            .ToDictionaryAsync(c => c.Id, ct);

        var savingsBalances = await _db.Set<CustomerSavingsLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && accountIds.Contains(e.SavingsAccountId))
            .GroupBy(e => e.SavingsAccountId)
            .Select(g => new { AccountId = g.Key, Balance = g.Sum(e => e.Credit - e.Debit) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Balance, ct);

        var udhaarBalances = await _db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && customerIds.Contains(e.CustomerId))
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(e => e.Debit - e.Credit) })
            .ToDictionaryAsync(x => x.CustomerId, x => Math.Max(0m, x.Balance), ct);

        var term = request.Search?.Trim();
        var results = new List<CustomerSavingsAccountDto>(accounts.Count);
        foreach (var a in accounts)
        {
            var cust = customers.GetValueOrDefault(a.CustomerId);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var nameMatch = cust?.Name.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
                var phoneMatch = cust?.Phone?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
                if (!nameMatch && !phoneMatch) continue;
            }

            results.Add(new CustomerSavingsAccountDto(
                a.Id,
                a.CustomerId,
                cust?.Name ?? string.Empty,
                cust?.Phone,
                a.Status,
                savingsBalances.GetValueOrDefault(a.Id, 0m),
                udhaarBalances.GetValueOrDefault(a.CustomerId, 0m),
                a.EnrolledAt,
                a.ClosedAt,
                a.UpdatedAt,
                a.RowVersion));
        }

        return results;
    }
}

public record GetCustomerSavingsSummaryQuery(Guid CustomerId)
    : IRequest<CustomerSavingsSummaryDto>, IRepeatableReadRequest;

public class GetCustomerSavingsSummaryHandler : IRequestHandler<GetCustomerSavingsSummaryQuery, CustomerSavingsSummaryDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerSavingsSummaryHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<CustomerSavingsSummaryDto> Handle(GetCustomerSavingsSummaryQuery request, CancellationToken ct)
    {
        var customer = await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.CustomerId, ct);
        var account = await _db.Set<CustomerSavingsAccount>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.CustomerId == request.CustomerId, ct)
            ?? throw new DomainValidationException("savings_account_not_found", $"Customer '{request.CustomerId}' is not enrolled in the savings scheme.");

        var breakdown = await SavingsHelper.ComputeBreakdownAsync(_db, _scope.TenantId, account.Id, ct);
        var udhaar = await SavingsHelper.GetCustomerUdhaarBalanceAsync(_db, _scope.TenantId, request.CustomerId, branchId: null, ct);
        var giftStats = await _db.Set<CustomerSavingsGift>()
            .AsNoTracking()
            .Where(g => g.TenantId == _scope.TenantId && g.SavingsAccountId == account.Id)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Value = g.Sum(x => x.EstimatedValue) })
            .FirstOrDefaultAsync(ct);
        var policy = await SavingsHelper.LoadPolicyAsync(_db, _scope.TenantId, ct);

        return new CustomerSavingsSummaryDto(
            account.Id,
            account.CustomerId,
            customer.Name,
            account.Status,
            breakdown,
            udhaar,
            giftStats?.Count ?? 0,
            giftStats?.Value ?? 0m,
            account.EnrolledAt,
            account.ClosedAt,
            policy);
    }
}

public record GetCustomerSavingsLedgerQuery(Guid CustomerId, DateOnly? FromDate = null, DateOnly? ToDate = null)
    : IRequest<IReadOnlyList<CustomerSavingsLedgerEntryDto>>, IRepeatableReadRequest;

public class GetCustomerSavingsLedgerHandler : IRequestHandler<GetCustomerSavingsLedgerQuery, IReadOnlyList<CustomerSavingsLedgerEntryDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerSavingsLedgerHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<CustomerSavingsLedgerEntryDto>> Handle(GetCustomerSavingsLedgerQuery request, CancellationToken ct)
    {
        await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.CustomerId, ct);

        var query = _db.Set<CustomerSavingsLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.CustomerId == request.CustomerId);

        decimal openingBalance = 0m;
        if (request.FromDate.HasValue)
        {
            var priorSums = await _db.Set<CustomerSavingsLedgerEntry>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId
                    && e.CustomerId == request.CustomerId
                    && e.EntryDate < request.FromDate.Value)
                .GroupBy(_ => 1)
                .Select(g => new { Credit = g.Sum(e => e.Credit), Debit = g.Sum(e => e.Debit) })
                .FirstOrDefaultAsync(ct);
            openingBalance = priorSums is null ? 0m : priorSums.Credit - priorSums.Debit;
            query = query.Where(e => e.EntryDate >= request.FromDate.Value);
        }
        if (request.ToDate.HasValue)
            query = query.Where(e => e.EntryDate <= request.ToDate.Value);

        var entries = await query
            .OrderBy(e => e.EntryDate)
            .ThenBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        return await SavingsHelper.MapLedgerDtosAsync(_db, _scope.TenantId, entries, includeRunningBalance: true, ct, openingBalance);
    }
}

public record GetSavingsSettingsQuery() : IRequest<SavingsSchemePolicyDto>, IReadOnlyRequest;

public class GetSavingsSettingsHandler : IRequestHandler<GetSavingsSettingsQuery, SavingsSchemePolicyDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetSavingsSettingsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public Task<SavingsSchemePolicyDto> Handle(GetSavingsSettingsQuery request, CancellationToken ct)
        => SavingsHelper.LoadPolicyAsync(_db, _scope.TenantId, ct);
}

public record GetSavingsGiftsQuery(Guid? CustomerId = null, DateOnly? FromDate = null, DateOnly? ToDate = null)
    : IRequest<IReadOnlyList<SavingsGiftDto>>, IReadOnlyRequest;

public class GetSavingsGiftsHandler : IRequestHandler<GetSavingsGiftsQuery, IReadOnlyList<SavingsGiftDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetSavingsGiftsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<SavingsGiftDto>> Handle(GetSavingsGiftsQuery request, CancellationToken ct)
    {
        var query = _db.Set<CustomerSavingsGift>()
            .AsNoTracking()
            .Where(g => g.TenantId == _scope.TenantId);

        if (request.CustomerId.HasValue)
            query = query.Where(g => g.CustomerId == request.CustomerId.Value);
        if (request.FromDate.HasValue)
            query = query.Where(g => g.GivenDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            query = query.Where(g => g.GivenDate <= request.ToDate.Value);

        var gifts = await query
            .OrderByDescending(g => g.GivenDate)
            .ThenByDescending(g => g.CreatedAt)
            .ToListAsync(ct);

        if (gifts.Count == 0)
            return Array.Empty<SavingsGiftDto>();

        var customerIds = gifts.Select(g => g.CustomerId).Distinct().ToList();
        var branchIds = gifts.Select(g => g.BranchId).Distinct().ToList();
        var userIds = gifts.Select(g => g.RecordedByUserId).Distinct().ToList();

        var customerNames = await _db.Set<Customer>().IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.TenantId == _scope.TenantId && customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var branchNames = await _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId && branchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var userNames = await _db.Set<User>().IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        return gifts.Select(g => new SavingsGiftDto(
            g.Id,
            g.SavingsAccountId,
            g.CustomerId,
            customerNames.GetValueOrDefault(g.CustomerId, string.Empty),
            g.BranchId,
            branchNames.GetValueOrDefault(g.BranchId, string.Empty),
            g.GiftType,
            g.SaleId,
            g.OccasionName,
            g.ProductId,
            g.ProductVariantId,
            g.ItemDescription,
            g.Quantity,
            g.EstimatedValue,
            g.StockDeducted,
            g.Notes,
            g.GivenDate,
            g.RecordedByUserId,
            userNames.GetValueOrDefault(g.RecordedByUserId, string.Empty),
            g.CreatedAt)).ToList();
    }
}
