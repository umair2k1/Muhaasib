using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Reporting.SupplierOutstanding;

/// <summary>
/// Consolidated (or branch-scoped) supplier outstanding report (requirements §14.2).
/// Uses <c>SupplierLedgerEntry</c> polarity: Credit increases payable, Debit decreases payable,
/// CurrentPayable = SUM(Credit) - SUM(Debit).
/// </summary>
public record GetSupplierOutstandingReportQuery(
    Guid? BranchId = null,
    bool IncludeZeroBalance = false,
    string? Search = null)
    : IRequest<SupplierOutstandingReportDto>, IReportingRequest;

public class GetSupplierOutstandingReportValidator : AbstractValidator<GetSupplierOutstandingReportQuery>
{
    public const int MaxSearchLength = 200;

    public GetSupplierOutstandingReportValidator()
    {
        RuleFor(x => x.Search)
            .Must(s => !s!.Contains('\0') && s.Trim().Length <= MaxSearchLength)
            .WithErrorCode("invalid_supplier_search")
            .WithMessage($"Search term must be {MaxSearchLength} characters or fewer and contain no NUL characters.")
            .When(x => x.Search is not null);
    }
}

public record SupplierOutstandingRowDto(
    Guid SupplierId,
    string SupplierName,
    string? Phone,
    string? BrandOrCategory,
    decimal OpeningBalance,
    decimal TotalPurchases,
    decimal TotalPayments,
    decimal TotalReturns,
    decimal TotalCredits,
    decimal TotalDebits,
    decimal CurrentPayable,
    decimal OutstandingPayable,
    decimal AdvanceCredit);

public record SupplierOutstandingReportDto(
    Guid? BranchId,
    int TotalSuppliers,
    int SuppliersWithPayable,
    int SuppliersWithAdvanceCredit,
    decimal TotalOpeningBalance,
    decimal TotalPurchases,
    decimal TotalPayments,
    decimal TotalReturns,
    decimal TotalOutstandingPayable,
    decimal TotalAdvanceCredit,
    decimal NetPayableBalance,
    IReadOnlyList<SupplierOutstandingRowDto> Suppliers);

public class GetSupplierOutstandingReportHandler
    : IRequestHandler<GetSupplierOutstandingReportQuery, SupplierOutstandingReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetSupplierOutstandingReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<SupplierOutstandingReportDto> Handle(GetSupplierOutstandingReportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var canViewSuppliers = await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.PurchasesManage, ct);
        if (!canViewSuppliers)
            throw new DomainException("forbidden", "Supplier outstanding report requires Owner access or purchases:manage permission.");

        if (request.BranchId.HasValue && !_scope.AllBranches && !_scope.BranchIds.Contains(request.BranchId.Value))
            throw new DomainException("forbidden", "You do not have access to this branch.");

        var allowedBranches = request.BranchId.HasValue
            ? new HashSet<Guid> { request.BranchId.Value }
            : _scope.AllBranches
                ? null
                : _scope.BranchIds.ToHashSet();

        var suppliersQuery = _db.Set<Supplier>().AsNoTracking()
            .Where(s => s.TenantId == _scope.TenantId);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLowerInvariant();
            suppliersQuery = suppliersQuery.Where(s =>
                s.Name.ToLower().Contains(term)
                || (s.Phone != null && s.Phone.ToLower().Contains(term))
                || (s.BrandOrCategory != null && s.BrandOrCategory.ToLower().Contains(term)));
        }

        var suppliers = await suppliersQuery
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.Name, s.Phone, s.BrandOrCategory })
            .ToListAsync(ct);

        if (suppliers.Count == 0)
        {
            return new SupplierOutstandingReportDto(
                request.BranchId, 0, 0, 0, 0m, 0m, 0m, 0m, 0m, 0m, 0m,
                Array.Empty<SupplierOutstandingRowDto>());
        }

        var supplierIds = suppliers.Select(s => s.Id).ToList();

        var ledgerQuery = _db.Set<SupplierLedgerEntry>().AsNoTracking()
            .Where(e => supplierIds.Contains(e.SupplierId));

        if (allowedBranches is not null)
        {
            ledgerQuery = ledgerQuery.Where(e => e.BranchId.HasValue && allowedBranches.Contains(e.BranchId.Value));
        }

        var ledgerSums = await ledgerQuery
            .GroupBy(e => e.SupplierId)
            .Select(g => new
            {
                SupplierId = g.Key,
                OpeningBalance = g.Where(e => e.EntryType == SupplierLedgerEntryType.OpeningBalance)
                    .Sum(e => e.Credit - e.Debit),
                Purchases = g.Where(e => e.EntryType == SupplierLedgerEntryType.Bill)
                    .Sum(e => e.Credit),
                Payments = g.Where(e => e.EntryType == SupplierLedgerEntryType.Payment)
                    .Sum(e => e.Debit),
                Returns = g.Where(e => e.EntryType == SupplierLedgerEntryType.ReturnCredit)
                    .Sum(e => e.Debit),
                TotalCredits = g.Sum(e => e.Credit),
                TotalDebits = g.Sum(e => e.Debit)
            })
            .ToDictionaryAsync(x => x.SupplierId, ct);

        var rows = new List<SupplierOutstandingRowDto>();
        foreach (var s in suppliers)
        {
            ledgerSums.TryGetValue(s.Id, out var ls);
            var opening = ls?.OpeningBalance ?? 0m;
            var purchases = ls?.Purchases ?? 0m;
            var payments = ls?.Payments ?? 0m;
            var returns = ls?.Returns ?? 0m;
            var totalCredits = ls?.TotalCredits ?? 0m;
            var totalDebits = ls?.TotalDebits ?? 0m;
            var currentPayable = totalCredits - totalDebits;

            if (!request.IncludeZeroBalance && currentPayable == 0m)
                continue;

            rows.Add(new SupplierOutstandingRowDto(
                SupplierId: s.Id,
                SupplierName: s.Name,
                Phone: s.Phone,
                BrandOrCategory: s.BrandOrCategory,
                OpeningBalance: opening,
                TotalPurchases: purchases,
                TotalPayments: payments,
                TotalReturns: returns,
                TotalCredits: totalCredits,
                TotalDebits: totalDebits,
                CurrentPayable: currentPayable,
                OutstandingPayable: Math.Max(0m, currentPayable),
                AdvanceCredit: Math.Max(0m, -currentPayable)));
        }

        var ordered = rows
            .OrderByDescending(r => r.OutstandingPayable)
            .ThenBy(r => r.SupplierName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SupplierOutstandingReportDto(
            BranchId: request.BranchId,
            TotalSuppliers: ordered.Count,
            SuppliersWithPayable: ordered.Count(r => r.OutstandingPayable > 0m),
            SuppliersWithAdvanceCredit: ordered.Count(r => r.AdvanceCredit > 0m),
            TotalOpeningBalance: ordered.Sum(r => r.OpeningBalance),
            TotalPurchases: ordered.Sum(r => r.TotalPurchases),
            TotalPayments: ordered.Sum(r => r.TotalPayments),
            TotalReturns: ordered.Sum(r => r.TotalReturns),
            TotalOutstandingPayable: ordered.Sum(r => r.OutstandingPayable),
            TotalAdvanceCredit: ordered.Sum(r => r.AdvanceCredit),
            NetPayableBalance: ordered.Sum(r => r.CurrentPayable),
            Suppliers: ordered);
    }
}
