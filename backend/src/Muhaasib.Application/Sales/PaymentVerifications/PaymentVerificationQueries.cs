using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.PaymentVerifications;

internal static class PaymentVerificationMapper
{
    public static Task<IReadOnlyList<PaymentVerificationDto>> MapAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyList<PaymentVerification> items,
        CancellationToken ct)
        => MapAsync(
            db.Set<Branch>(),
            db.Set<Sale>(),
            db.Set<FinancialAccount>(),
            tenantId,
            items,
            ct);

    public static Task<IReadOnlyList<PaymentVerificationDto>> MapAsync(
        IReportingDbContext db,
        Guid tenantId,
        IReadOnlyList<PaymentVerification> items,
        CancellationToken ct)
        => MapAsync(
            db.Set<Branch>(),
            db.Set<Sale>(),
            db.Set<FinancialAccount>(),
            tenantId,
            items,
            ct);

    private static async Task<IReadOnlyList<PaymentVerificationDto>> MapAsync(
        IQueryable<Branch> branchesQuery,
        IQueryable<Sale> salesQuery,
        IQueryable<FinancialAccount> accountsQuery,
        Guid tenantId,
        IReadOnlyList<PaymentVerification> items,
        CancellationToken ct)
    {
        if (items.Count == 0)
            return Array.Empty<PaymentVerificationDto>();

        var branchIds = items.Select(x => x.BranchId).Distinct().ToList();
        var saleIds = items.Select(x => x.SaleId).Distinct().ToList();
        var accountIds = items.Select(x => x.ClearingAccountId)
            .Concat(items.Where(x => x.SettlementAccountId.HasValue).Select(x => x.SettlementAccountId!.Value))
            .Distinct()
            .ToList();

        var branches = await branchesQuery
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && branchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var invoices = await salesQuery
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && saleIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.InvoiceNumber, ct);

        var accounts = await accountsQuery
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => new { a.Code, a.Name }, ct);

        return items.Select(v => new PaymentVerificationDto(
            v.Id,
            v.BranchId,
            branches.GetValueOrDefault(v.BranchId),
            v.CustomerPaymentId,
            v.SaleId,
            invoices.GetValueOrDefault(v.SaleId),
            v.PaymentMode,
            v.Amount,
            v.ClearingAccountId,
            accounts.GetValueOrDefault(v.ClearingAccountId)?.Code,
            v.SettlementAccountId,
            v.SettlementAccountId.HasValue ? accounts.GetValueOrDefault(v.SettlementAccountId.Value)?.Name : null,
            v.PaymentReference,
            v.MaskedPayerDetails,
            v.Status,
            v.DeviceId,
            v.OperationId,
            v.RecordedByUserId,
            v.RecordedAt,
            v.VerificationEvidence,
            v.VerifiedAmount,
            v.MismatchReason,
            v.VerifiedByUserId,
            v.VerifiedAt,
            v.SettlementTransferId,
            v.ExceptionApprovalRequestId)).ToList();
    }
}

public record ListPaymentVerificationsQuery(
    string? Status = null,
    Guid? BranchId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null)
    : IRequest<PaymentVerificationSummaryDto>, IRequiresPermission, IReportingRequest
{
    public string RequiredPermission => "pos:checkout";
}

public class ListPaymentVerificationsHandler
    : IRequestHandler<ListPaymentVerificationsQuery, PaymentVerificationSummaryDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public ListPaymentVerificationsHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PaymentVerificationSummaryDto> Handle(ListPaymentVerificationsQuery request, CancellationToken ct)
    {
        var baseQuery = _db.Set<PaymentVerification>()
            .AsNoTracking()
            .Where(v => v.TenantId == _scope.TenantId);

        if (request.BranchId.HasValue)
            baseQuery = baseQuery.Where(v => v.BranchId == request.BranchId.Value);

        if (request.FromDate.HasValue)
        {
            var (fromUtc, _) = Muhaasib.Application.Cash.CashHelper.ResolveBusinessDayUtcBounds(request.FromDate.Value);
            baseQuery = baseQuery.Where(v => v.RecordedAt >= fromUtc);
        }

        if (request.ToDate.HasValue)
        {
            var (_, toExclusiveUtc) = Muhaasib.Application.Cash.CashHelper.ResolveBusinessDayUtcBounds(request.ToDate.Value);
            baseQuery = baseQuery.Where(v => v.RecordedAt < toExclusiveUtc);
        }

        var allFiltered = await baseQuery
            .OrderByDescending(v => v.RecordedAt)
            .ToListAsync(ct);

        var pending = allFiltered.Where(x => x.Status == PaymentVerificationStatus.PendingVerification).ToList();
        var mismatchCount = allFiltered.Count(x => x.Status == PaymentVerificationStatus.Mismatch);
        var reversedCount = allFiltered.Count(x => x.Status == PaymentVerificationStatus.Reversed);
        var verifiedCount = allFiltered.Count(x => x.Status == PaymentVerificationStatus.Verified);

        IReadOnlyList<PaymentVerification> displayed = allFiltered;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!PaymentVerificationStatus.TryNormalize(request.Status, out var canonical))
            {
                throw new DomainValidationException(
                    "invalid_payment_verification_status",
                    $"Unknown payment verification status '{request.Status}'.");
            }
            displayed = allFiltered.Where(x => x.Status == canonical).ToList();
        }

        var dtos = await PaymentVerificationMapper.MapAsync(_db, _scope.TenantId, displayed, ct);
        return new PaymentVerificationSummaryDto(
            PendingCount: pending.Count,
            PendingTotal: pending.Sum(x => x.Amount),
            MismatchCount: mismatchCount,
            ReversedCount: reversedCount,
            VerifiedCount: verifiedCount,
            Items: dtos);
    }
}

public record GetPaymentVerificationByIdQuery(Guid Id)
    : IRequest<PaymentVerificationDto>, IRequiresPermission, IReportingRequest
{
    public string RequiredPermission => "pos:checkout";
}

public class GetPaymentVerificationByIdHandler
    : IRequestHandler<GetPaymentVerificationByIdQuery, PaymentVerificationDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetPaymentVerificationByIdHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PaymentVerificationDto> Handle(GetPaymentVerificationByIdQuery request, CancellationToken ct)
    {
        var item = await _db.Set<PaymentVerification>()
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.TenantId == _scope.TenantId && v.Id == request.Id, ct)
            ?? throw new DomainValidationException("payment_verification_not_found", "Payment verification record not found.");

        var dtos = await PaymentVerificationMapper.MapAsync(_db, _scope.TenantId, new[] { item }, ct);
        return dtos[0];
    }
}
