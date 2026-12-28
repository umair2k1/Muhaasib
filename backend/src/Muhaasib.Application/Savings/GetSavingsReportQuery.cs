using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Savings;

public record GetSavingsReportQuery(DateOnly? FromDate = null, DateOnly? ToDate = null, Guid? BranchId = null)
    : IRequest<SavingsReportDto>, IReportingRequest;

public class GetSavingsReportHandler : IRequestHandler<GetSavingsReportQuery, SavingsReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetSavingsReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<SavingsReportDto> Handle(GetSavingsReportQuery request, CancellationToken ct)
    {
        var activeAccountCount = await _db.Set<CustomerSavingsAccount>()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId && a.Status == SavingsAccountStatus.Active)
            .CountAsync(ct);

        var allLiabilitySums = await _db.Set<CustomerSavingsLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId)
            .GroupBy(_ => 1)
            .Select(g => new { Credit = g.Sum(e => e.Credit), Debit = g.Sum(e => e.Debit) })
            .FirstOrDefaultAsync(ct);

        var totalLiability = Money.Round2((allLiabilitySums?.Credit ?? 0m) - (allLiabilitySums?.Debit ?? 0m));

        if (!_scope.AllBranches && request.BranchId.HasValue && !_scope.BranchIds.Contains(request.BranchId.Value))
        {
            throw new DomainException("forbidden", "You do not have access to the requested branch.");
        }

        var ledgerQuery = _db.Set<CustomerSavingsLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId
                && (_scope.AllBranches
                    || (e.BranchId.HasValue && _scope.BranchIds.Contains(e.BranchId.Value))
                    || (!request.BranchId.HasValue && e.BranchId == null && e.EntryType == SavingsLedgerEntryType.OpeningBalance)));

        var giftQuery = _db.Set<CustomerSavingsGift>()
            .AsNoTracking()
            .Where(g => g.TenantId == _scope.TenantId
                && (_scope.AllBranches || _scope.BranchIds.Contains(g.BranchId)));

        if (request.FromDate.HasValue)
        {
            ledgerQuery = ledgerQuery.Where(e => e.EntryDate >= request.FromDate.Value);
            giftQuery = giftQuery.Where(g => g.GivenDate >= request.FromDate.Value);
        }
        if (request.ToDate.HasValue)
        {
            ledgerQuery = ledgerQuery.Where(e => e.EntryDate <= request.ToDate.Value);
            giftQuery = giftQuery.Where(g => g.GivenDate <= request.ToDate.Value);
        }
        if (request.BranchId.HasValue)
        {
            ledgerQuery = ledgerQuery.Where(e => e.BranchId == request.BranchId.Value);
            giftQuery = giftQuery.Where(g => g.BranchId == request.BranchId.Value);
        }

        var entries = await ledgerQuery
            .Select(e => new { e.BranchId, e.EntryType, e.PaymentMode, e.Debit, e.Credit })
            .ToListAsync(ct);

        var gifts = await giftQuery
            .Select(g => new { g.BranchId, g.EstimatedValue })
            .ToListAsync(ct);

        var branchIds = entries.Where(e => e.BranchId.HasValue).Select(e => e.BranchId!.Value)
            .Union(gifts.Select(g => g.BranchId))
            .Distinct()
            .ToList();

        var branchNames = branchIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<Branch>().AsNoTracking()
                .Where(b => b.TenantId == _scope.TenantId
                    && (_scope.AllBranches || _scope.BranchIds.Contains(b.Id))
                    && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        decimal totalOpeningBalances = 0m;
        decimal totalDeposits = 0m, totalDepositsCash = 0m, totalDepositsNonCash = 0m;
        decimal totalRedemptions = 0m, totalRedemptionReversals = 0m;
        decimal totalWithdrawals = 0m, totalTransfers = 0m;
        decimal totalSettlements = 0m, totalBonuses = 0m;

        foreach (var e in entries)
        {
            switch (e.EntryType)
            {
                case SavingsLedgerEntryType.OpeningBalance:
                    totalOpeningBalances += e.Credit;
                    break;
                case SavingsLedgerEntryType.Deposit:
                    totalDeposits += e.Credit;
                    if (e.PaymentMode == SavingsPaymentMode.Cash) totalDepositsCash += e.Credit;
                    else totalDepositsNonCash += e.Credit;
                    break;
                case SavingsLedgerEntryType.Redemption:
                    totalRedemptions += e.Debit;
                    break;
                case SavingsLedgerEntryType.RedemptionReversal:
                    totalRedemptionReversals += e.Credit;
                    break;
                case SavingsLedgerEntryType.Withdrawal:
                    totalWithdrawals += e.Debit;
                    break;
                case SavingsLedgerEntryType.TransferOut:
                    totalTransfers += e.Debit;
                    break;
                case SavingsLedgerEntryType.UdhaarSettlement:
                    totalSettlements += e.Debit;
                    break;
                case SavingsLedgerEntryType.Bonus:
                    totalBonuses += e.Credit;
                    break;
            }
        }

        var entriesByBranch = entries.Where(e => e.BranchId.HasValue).GroupBy(e => e.BranchId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var giftsByBranch = gifts.GroupBy(g => g.BranchId).ToDictionary(g => g.Key, g => g.ToList());

        var byBranch = branchIds.Select(bId =>
        {
            var bEntries = entriesByBranch.GetValueOrDefault(bId) ?? [];
            var bGifts = giftsByBranch.GetValueOrDefault(bId) ?? [];
            var depCash = bEntries.Where(x => x.EntryType == SavingsLedgerEntryType.Deposit && x.PaymentMode == SavingsPaymentMode.Cash).Sum(x => x.Credit);
            var depNonCash = bEntries.Where(x => x.EntryType == SavingsLedgerEntryType.Deposit && x.PaymentMode != SavingsPaymentMode.Cash).Sum(x => x.Credit);
            return new SavingsBranchReportRowDto(
                bId,
                branchNames.GetValueOrDefault(bId, string.Empty),
                Money.Round2(depCash + depNonCash),
                Money.Round2(depCash),
                Money.Round2(depNonCash),
                Money.Round2(bEntries.Where(x => x.EntryType == SavingsLedgerEntryType.Redemption).Sum(x => x.Debit)),
                Money.Round2(bEntries.Where(x => x.EntryType == SavingsLedgerEntryType.RedemptionReversal).Sum(x => x.Credit)),
                Money.Round2(bEntries.Where(x => x.EntryType == SavingsLedgerEntryType.Withdrawal).Sum(x => x.Debit)),
                Money.Round2(bEntries.Where(x => x.EntryType == SavingsLedgerEntryType.UdhaarSettlement).Sum(x => x.Debit)),
                Money.Round2(bEntries.Where(x => x.EntryType == SavingsLedgerEntryType.Bonus).Sum(x => x.Credit)),
                bGifts.Count,
                Money.Round2(bGifts.Sum(x => x.EstimatedValue)));
        })
        .OrderBy(r => r.BranchName)
        .ToList();

        var isReconciled = totalLiability >= 0m;
        if (!request.FromDate.HasValue && !request.ToDate.HasValue && !request.BranchId.HasValue)
        {
            if (_scope.AllBranches)
            {
                var transfersIn = entries.Where(e => e.EntryType == SavingsLedgerEntryType.TransferIn).Sum(e => e.Credit);
                var transfersOut = entries.Where(e => e.EntryType == SavingsLedgerEntryType.TransferOut).Sum(e => e.Debit);
                var expectedLiability = Money.Round2(
                    totalOpeningBalances + totalDeposits + totalBonuses + transfersIn + totalRedemptionReversals
                    - totalRedemptions - totalWithdrawals - transfersOut - totalSettlements);
                isReconciled = totalLiability >= 0m && transfersIn == transfersOut && expectedLiability == totalLiability;
            }
            else
            {
                var allRows = await _db.Set<CustomerSavingsLedgerEntry>()
                    .AsNoTracking()
                    .Where(e => e.TenantId == _scope.TenantId)
                    .GroupBy(e => e.EntryType)
                    .Select(g => new { EntryType = g.Key, Credit = g.Sum(e => e.Credit), Debit = g.Sum(e => e.Debit) })
                    .ToListAsync(ct);
                var allBreakdown = SavingsHelper.ComputeBreakdownFromRows(allRows.Select(r => (r.EntryType, r.Debit, r.Credit)));
                var allTransfersIn = allRows.Where(r => r.EntryType == SavingsLedgerEntryType.TransferIn).Sum(r => r.Credit);
                var allTransfersOut = allRows.Where(r => r.EntryType == SavingsLedgerEntryType.TransferOut).Sum(r => r.Debit);
                isReconciled = totalLiability >= 0m && allTransfersIn == allTransfersOut && allBreakdown.IsReconciled;
            }
        }

        return new SavingsReportDto(
            request.FromDate,
            request.ToDate,
            activeAccountCount,
            totalLiability,
            Money.Round2(totalDeposits),
            Money.Round2(totalDepositsCash),
            Money.Round2(totalDepositsNonCash),
            Money.Round2(totalRedemptions),
            Money.Round2(totalRedemptionReversals),
            Money.Round2(totalWithdrawals),
            Money.Round2(totalTransfers),
            Money.Round2(totalSettlements),
            Money.Round2(totalBonuses),
            gifts.Count,
            Money.Round2(gifts.Sum(g => g.EstimatedValue)),
            isReconciled,
            byBranch,
            Money.Round2(totalOpeningBalances));
    }
}
