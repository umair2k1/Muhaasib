using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tax;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Reporting.Gstr1Export;

public record GetGstr1ExportQuery(DateOnly From, DateOnly To) : IRequest<Gstr1ExportDto>, IReportingRequest;

public sealed class GetGstr1ExportValidator : AbstractValidator<GetGstr1ExportQuery>
{
    public GetGstr1ExportValidator()
    {
        RuleFor(x => x.From)
            .LessThanOrEqualTo(x => x.To)
            .WithMessage("Start date must be on or before end date.");
        RuleFor(x => x.To)
            .LessThan(DateOnly.MaxValue)
            .WithMessage("End date must be earlier than 9999-12-31.");
        RuleFor(x => x)
            .Must(x => x.To.DayNumber - x.From.DayNumber < ReportAggregationHelpers.MaxRangeDays)
            .When(x => x.From <= x.To)
            .WithMessage($"Date range cannot exceed {ReportAggregationHelpers.MaxRangeDays} days.");
    }
}

public record Gstr1RowDto(
    string InvoiceNumber,
    DateOnly Date,
    string CustomerName,
    string? CustomerGstin,
    decimal TaxableValue,
    decimal Cgst,
    decimal Sgst,
    decimal TotalValue,
    string? HsnOrSac,
    string Category,
    decimal Igst = 0m,
    string DocumentType = InvoiceType.TaxInvoice,
    string? PlaceOfSupplyStateCode = null,
    string SupplyType = "INTRA");

public record Gstr1GroupDto(
    string Gstin,
    IReadOnlyList<Gstr1RowDto> Rows,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal GrandTotal,
    decimal TotalIgst = 0m);

public record Gstr1ExportDto(
    IReadOnlyList<Gstr1GroupDto> ByGstin,
    bool IsDraftPendingCaReview = true,
    string ComplianceNotice = GstSummary.GetGstSummaryReportHandler.DraftComplianceNotice);

public class GetGstr1ExportHandler : IRequestHandler<GetGstr1ExportQuery, Gstr1ExportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetGstr1ExportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<Gstr1ExportDto> Handle(GetGstr1ExportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (!await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
                _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct))
        {
            throw new DomainException("forbidden", "GSTR-1 export requires Owner access or reports:profit:view permission.");
        }

        var tenant = await _db.Set<Tenant>()
            .Where(t => t.Id == _scope.TenantId)
            .Select(t => new { t.Timezone })
            .FirstOrDefaultAsync(ct);

        var timezoneId = tenant?.Timezone ?? "Asia/Kolkata";
        if (!string.Equals(timezoneId, "Asia/Kolkata", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                "unsupported_timezone",
                $"Tenant timezone '{timezoneId}' is not supported. Only 'Asia/Kolkata' is currently supported.");
        }

        var tz = ResolveTimeZone("Asia/Kolkata");

        // Convert [From, To] date bounds in tenant timezone to UTC
        var startLocal = request.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startOffset = tz.GetUtcOffset(startLocal);
        var startUtc = new DateTimeOffset(startLocal, startOffset).ToUniversalTime();

        var endLocal = request.To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endOffset = tz.GetUtcOffset(endLocal);
        var endUtc = new DateTimeOffset(endLocal, endOffset).ToUniversalTime();

        // 1. Fetch branches accessible to caller to know each branch's GSTIN
        var branchesQuery = _db.Set<Branch>().AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId);

        if (!_scope.AllBranches)
        {
            branchesQuery = branchesQuery.Where(b => _scope.BranchIds.Contains(b.Id));
        }

        var branches = await branchesQuery.ToListAsync(ct);
        var branchDict = branches.ToDictionary(b => b.Id);
        var accessibleBranchIds = branchDict.Keys.ToHashSet();

        // 2. Query Credit Notes issued in [From, To] (deducted in this period).
        var creditNotes = accessibleBranchIds.Count == 0
            ? new List<CreditNote>()
            : await _db.Set<CreditNote>().AsNoTracking()
                .Where(cn => cn.CreditNoteDate >= request.From
                          && cn.CreditNoteDate <= request.To
                          && accessibleBranchIds.Contains(cn.BranchId))
                .ToListAsync(ct);
        var creditNoteIds = creditNotes.Select(cn => cn.Id).ToList();

        // Any Refunded sale backed by ANY linked Credit Note (same or later period) remains in its
        // invoice period's gross outward supplies so cross-period returns never double-subtract.
        var candidateSales = await _db.Set<Sale>().AsNoTracking()
            .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                     && (s.Status == SaleStatus.Active || s.Status == SaleStatus.Refunded)
                     && s.SaleDate >= startUtc
                     && s.SaleDate < endUtc
                     && accessibleBranchIds.Contains(s.BranchId))
            .ToListAsync(ct);

        var refundedCandidateIds = candidateSales
            .Where(s => s.Status == SaleStatus.Refunded)
            .Select(s => s.Id)
            .ToList();
        var saleIdsWithAnyCreditNote = refundedCandidateIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.Set<CreditNote>().AsNoTracking()
                .Where(cn => cn.OriginalSaleId.HasValue && refundedCandidateIds.Contains(cn.OriginalSaleId.Value))
                .Select(cn => cn.OriginalSaleId!.Value)
                .Distinct()
                .ToListAsync(ct)).ToHashSet();

        var sales = candidateSales
            .Where(s => s.Status == SaleStatus.Active || saleIdsWithAnyCreditNote.Contains(s.Id))
            .ToList();
        var saleIds = sales.Select(s => s.Id).ToList();

        // 3. Query sale line items to obtain HSN and Category per invoice
        var lines = saleIds.Count == 0
            ? new List<SaleItem>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => saleIds.Contains(si.SaleId))
                .ToListAsync(ct);

        var linesBySaleId = lines.GroupBy(l => l.SaleId).ToDictionary(g => g.Key, g => g.ToList());

        var cnLines = creditNoteIds.Count == 0
            ? new List<CreditNoteItem>()
            : await _db.Set<CreditNoteItem>().AsNoTracking()
                .Where(ci => creditNoteIds.Contains(ci.CreditNoteId))
                .ToListAsync(ct);
        var cnLinesById = cnLines.GroupBy(l => l.CreditNoteId).ToDictionary(g => g.Key, g => g.ToList());

        // 4. Group rows by SELLING branch's GSTIN (branches.gstin, NOT customer GSTIN)
        // Branches sharing the same GSTIN are combined into one group.
        var rowsWithGstin = sales.Select(s =>
        {
            branchDict.TryGetValue(s.BranchId, out var branch);
            var gstin = branch?.Gstin?.Trim() ?? "UNREGISTERED";
            if (string.IsNullOrWhiteSpace(gstin)) gstin = "UNREGISTERED";

            linesBySaleId.TryGetValue(s.Id, out var sLines);
            sLines ??= new List<SaleItem>();

            var hsnList = sLines
                .Select(l => l.HsnSnapshot)
                .Where(h => !string.IsNullOrWhiteSpace(h))
                .Distinct()
                .ToList();
            var hsnOrSac = hsnList.Count > 0 ? string.Join(", ", hsnList) : null;

            var catList = sLines
                .Select(l => l.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct()
                .ToList();
            var category = catList.Count > 0 ? string.Join(", ", catList) : "";

            var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.SaleDate, tz).DateTime);
            var (_, resolvedInterState) = GstSupplyContext.Resolve(branch?.Gstin, s.CustomerGstin, s.PlaceOfSupplyStateCode);
            var supplyType = s.InvoiceType == InvoiceType.BillOfSupply
                ? "EXEMPT"
                : (s.TotalIgst > 0m || resolvedInterState) ? "INTER" : "INTRA";

            var row = new Gstr1RowDto(
                InvoiceNumber: s.InvoiceNumber,
                Date: localDate,
                CustomerName: s.CustomerName ?? "",
                CustomerGstin: s.CustomerGstin,
                TaxableValue: s.TotalTaxable,
                Cgst: s.TotalCgst,
                Sgst: s.TotalSgst,
                TotalValue: s.GrandTotal,
                HsnOrSac: hsnOrSac,
                Category: category,
                Igst: s.TotalIgst,
                DocumentType: s.InvoiceType,
                PlaceOfSupplyStateCode: s.PlaceOfSupplyStateCode,
                SupplyType: supplyType);

            return new { Gstin = gstin, Row = row };
        }).ToList();

        foreach (var cn in creditNotes)
        {
            branchDict.TryGetValue(cn.BranchId, out var branch);
            var gstin = branch?.Gstin?.Trim() ?? "UNREGISTERED";
            if (string.IsNullOrWhiteSpace(gstin)) gstin = "UNREGISTERED";

            cnLinesById.TryGetValue(cn.Id, out var cLines);
            cLines ??= new List<CreditNoteItem>();
            var hsnList = cLines.Select(l => l.HsnSnapshot).Where(h => !string.IsNullOrWhiteSpace(h)).Distinct().ToList();
            var catList = cLines.Select(l => l.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToList();

            var row = new Gstr1RowDto(
                InvoiceNumber: cn.CreditNoteNumber,
                Date: cn.CreditNoteDate,
                CustomerName: cn.CustomerName,
                CustomerGstin: cn.CustomerGstin,
                TaxableValue: -cn.TotalTaxable,
                Cgst: -cn.TotalCgst,
                Sgst: -cn.TotalSgst,
                TotalValue: -cn.GrandTotal,
                HsnOrSac: hsnList.Count > 0 ? string.Join(", ", hsnList) : null,
                Category: catList.Count > 0 ? string.Join(", ", catList) : "",
                Igst: -cn.TotalIgst,
                DocumentType: "CreditNote",
                PlaceOfSupplyStateCode: cn.PlaceOfSupplyStateCode,
                SupplyType: cn.IsInterState ? "INTER" : "INTRA");

            rowsWithGstin.Add(new { Gstin = gstin, Row = row });
        }

        var groups = rowsWithGstin
            .GroupBy(x => x.Gstin)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.Select(x => x.Row).OrderBy(r => r.InvoiceNumber).ToList();
                decimal totalTaxable = rows.Sum(r => r.TaxableValue);
                decimal totalCgst = rows.Sum(r => r.Cgst);
                decimal totalSgst = rows.Sum(r => r.Sgst);
                decimal totalIgst = rows.Sum(r => r.Igst);
                decimal grandTotal = rows.Sum(r => r.TotalValue);

                return new Gstr1GroupDto(
                    Gstin: g.Key,
                    Rows: rows,
                    TotalTaxable: totalTaxable,
                    TotalCgst: totalCgst,
                    TotalSgst: totalSgst,
                    GrandTotal: grandTotal,
                    TotalIgst: totalIgst);
            })
            .ToList();

        return new Gstr1ExportDto(groups, IsDraftPendingCaReview: true, GstSummary.GetGstSummaryReportHandler.DraftComplianceNotice);
    }

    private static TimeZoneInfo ResolveTimeZone(string timezoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            if (string.Equals(timezoneId, "Asia/Kolkata", StringComparison.OrdinalIgnoreCase))
            {
                return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            }
            throw;
        }
    }
}
