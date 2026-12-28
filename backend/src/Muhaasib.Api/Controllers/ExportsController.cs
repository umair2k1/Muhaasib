using System.Text;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Reporting;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.DateRangeSales;
using Muhaasib.Application.Reporting.DiscountsAndReturns;
using Muhaasib.Application.Reporting.Gstr1Export;
using Muhaasib.Application.Reporting.InventoryExport;
using Muhaasib.Application.Reporting.MonthlySales;
using Muhaasib.Application.Reporting.ProfitAndLoss;
using Muhaasib.Application.Reporting.StockAdjustments;
using Muhaasib.Application.Reporting.SupplierOutstanding;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/exports")]
public class ExportsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;

    public ExportsController(IMediator mediator, IAccessScope scope, IBusinessClock clock)
    {
        _mediator = mediator;
        _scope = scope;
        _clock = clock;
    }

    [HttpGet("inventory")]
    public async Task<IActionResult> ExportInventory(
        [FromQuery] string[]? categories,
        [FromQuery] Guid[]? branchIds,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var cats = categories ?? Array.Empty<string>();
        var result = await _mediator.Send(new GetInventoryExportQuery(cats, branchIds), ct);

        bool wantsJson = string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            || (format == null && Request.Headers.Accept.ToString().Contains("application/json"));

        if (wantsJson)
        {
            return Ok(result);
        }

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var db = HttpContext.RequestServices.GetService(typeof(IAppDbContext)) as IAppDbContext;
            var storage = HttpContext.RequestServices.GetService(typeof(IObjectStorageService)) as IObjectStorageService;
            var renderer = HttpContext.RequestServices.GetService(typeof(Muhaasib.Infrastructure.Printing.ReportPdfRenderer)) as Muhaasib.Infrastructure.Printing.ReportPdfRenderer;

            var targetBranchId = ShopBrandingHelper.ResolveAuthorizedBranchId(branchIds, _scope);
            var branding = db != null ? await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, _scope.TenantId) : null;
            var pdfBytes = (renderer ?? new Muhaasib.Infrastructure.Printing.ReportPdfRenderer()).RenderInventoryExport(result, branding);
            return File(pdfBytes, "application/pdf", $"inventory-{_clock.BusinessDate:yyyyMMdd}.pdf");
        }

        var canViewCost = false;
        var costDb = HttpContext.RequestServices.GetService(typeof(IAppDbContext)) as IAppDbContext;
        if (costDb != null && _scope.IsAuthenticated)
        {
            await using var costTx = costDb.Database.CurrentTransaction is null
                ? await costDb.Database.BeginTransactionAsync(ct)
                : null;
            if (costTx is not null)
            {
                await costDb.ExecuteRawSqlAsync("SET LOCAL transaction_read_only = on", Array.Empty<object>(), ct);
            }
            canViewCost = await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
                costDb, _scope.TenantId, _scope.UserId, PermissionCatalog.InventoryCostView, ct);
            if (costTx is not null)
            {
                await costTx.CommitAsync(ct);
            }
        }
        var csv = InventoryCsvWriter.ToCsv(result, canViewCost);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var preamble = encoding.GetPreamble();
        var data = encoding.GetBytes(csv);
        var bytes = new byte[preamble.Length + data.Length];
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
        Buffer.BlockCopy(data, 0, bytes, preamble.Length, data.Length);
        return File(bytes, "text/csv; charset=utf-8", $"inventory-{_clock.BusinessDate:yyyyMMdd}.csv");
    }

    [HttpGet("gstr1")]
    public async Task<IActionResult> ExportGstr1(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetGstr1ExportQuery(from, to), ct);

        bool wantsJson = string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            || (format == null && Request.Headers.Accept.ToString().Contains("application/json"));

        if (wantsJson)
        {
            return Ok(result);
        }

        var csv = Gstr1CsvWriter.ToCsv(result);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var preamble = encoding.GetPreamble();
        var data = encoding.GetBytes(csv);
        var bytes = new byte[preamble.Length + data.Length];
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
        Buffer.BlockCopy(data, 0, bytes, preamble.Length, data.Length);
        return File(bytes, "text/csv; charset=utf-8", $"gstr1-{from:yyyyMMdd}-{to:yyyyMMdd}.csv");
    }

    [HttpGet("monthly-sales")]
    public async Task<IActionResult> ExportMonthlySales(
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var today = _clock.BusinessDate;
        var targetYear = year ?? today.Year;
        var targetMonth = month ?? today.Month;
        var result = await _mediator.Send(new GetMonthlySalesReportQuery(targetYear, targetMonth, branchIds), ct);

        if (WantsJson(format))
            return Ok(result);

        var fileStem = $"monthly-sales-{targetYear:0000}{targetMonth:00}";
        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            return File(MonthlySalesExportWriter.ToXlsx(result), OpeningBalanceXlsxCodec.ContentType, $"{fileStem}.xlsx");
        }

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfBytes = await RenderPdfAsync(branchIds, (r, b) => r.RenderMonthlySales(result, b), ct);
            return File(pdfBytes, "application/pdf", $"{fileStem}.pdf");
        }

        var csvBytes = ReportAggregationHelpers.ToUtf8CsvBytes(MonthlySalesExportWriter.ToCsv(result));
        return File(csvBytes, "text/csv; charset=utf-8", $"{fileStem}.csv");
    }

    [HttpGet("business-ledger")]
    public async Task<IActionResult> ExportBusinessLedger(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string[]? classifications = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var today = _clock.BusinessDate;
        var startDate = from ?? new DateOnly(today.Year, today.Month, 1);
        var endDate = to ?? today;
        var result = await _mediator.Send(
            new GetCompleteBusinessLedgerQuery(startDate, endDate, branchIds, classifications), ct);

        if (WantsJson(format))
            return Ok(result);

        var fileStem = $"business-ledger-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}";
        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            return File(BusinessLedgerExportWriter.ToXlsx(result), OpeningBalanceXlsxCodec.ContentType, $"{fileStem}.xlsx");
        }

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfBytes = await RenderPdfAsync(branchIds, (r, b) => r.RenderBusinessLedger(result, b), ct);
            return File(pdfBytes, "application/pdf", $"{fileStem}.pdf");
        }

        var csvBytes = ReportAggregationHelpers.ToUtf8CsvBytes(BusinessLedgerExportWriter.ToCsv(result));
        return File(csvBytes, "text/csv; charset=utf-8", $"{fileStem}.csv");
    }

    [HttpGet("date-range-sales")]
    public async Task<IActionResult> ExportDateRangeSales(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string? category = null,
        [FromQuery] Guid? productId = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(
            new GetDateRangeSalesReportQuery(startDate, endDate, branchIds, category, productId), ct);

        return await FormatExportResponseAsync(
            result,
            $"date-range-sales-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}",
            format,
            branchIds,
            () => DateRangeSalesExportWriter.ToCsv(result),
            () => DateRangeSalesExportWriter.ToXlsx(result),
            (r, b) => r.RenderDateRangeSales(result, b),
            ct);
    }

    [HttpGet("discounts-returns")]
    public async Task<IActionResult> ExportDiscountsAndReturns(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(new GetDiscountsAndReturnsReportQuery(startDate, endDate, branchIds), ct);

        return await FormatExportResponseAsync(
            result,
            $"discounts-returns-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}",
            format,
            branchIds,
            () => DiscountsAndReturnsExportWriter.ToCsv(result),
            () => DiscountsAndReturnsExportWriter.ToXlsx(result),
            (r, b) => r.RenderDiscountsAndReturns(result, b),
            ct);
    }

    [HttpGet("supplier-outstanding")]
    public async Task<IActionResult> ExportSupplierOutstanding(
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool includeZeroBalance = false,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new GetSupplierOutstandingReportQuery(branchId, includeZeroBalance, search), ct);
        var branchIds = branchId.HasValue ? new[] { branchId.Value } : null;

        return await FormatExportResponseAsync(
            result,
            $"supplier-outstanding-{_clock.BusinessDate:yyyyMMdd}",
            format,
            branchIds,
            () => SupplierOutstandingExportWriter.ToCsv(result),
            () => SupplierOutstandingExportWriter.ToXlsx(result),
            (r, b) => r.RenderSupplierOutstanding(result, b),
            ct);
    }

    [HttpGet("stock-adjustments")]
    public async Task<IActionResult> ExportStockAdjustments(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string[]? movementTypes = null,
        [FromQuery] Guid? productId = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] string? deviceId = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(
            new GetStockAdjustmentsReportQuery(startDate, endDate, branchIds, movementTypes, productId, userId, deviceId), ct);

        return await FormatExportResponseAsync(
            result,
            $"stock-adjustments-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}",
            format,
            branchIds,
            () => StockAdjustmentsExportWriter.ToCsv(result),
            () => StockAdjustmentsExportWriter.ToXlsx(result),
            (r, b) => r.RenderStockAdjustments(result, b),
            ct);
    }

    [HttpGet("profit-and-loss")]
    public async Task<IActionResult> ExportProfitAndLoss(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(new GetProfitAndLossReportQuery(startDate, endDate, branchIds), ct);

        return await FormatExportResponseAsync(
            result,
            $"profit-and-loss-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}",
            format,
            branchIds,
            () => ProfitAndLossExportWriter.ToCsv(result),
            () => ProfitAndLossExportWriter.ToXlsx(result),
            (r, b) => r.RenderProfitAndLoss(result, b),
            ct);
    }

    [HttpGet("gst-summary")]
    public async Task<IActionResult> ExportGstSummary(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(
            new Muhaasib.Application.Reporting.GstSummary.GetGstSummaryReportQuery(startDate, endDate, branchIds), ct);

        return await FormatExportResponseAsync(
            result,
            $"gst-summary-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}",
            format,
            branchIds,
            () => Muhaasib.Application.Reporting.GstSummary.GstSummaryExportWriter.ToCsv(result),
            () => Muhaasib.Application.Reporting.GstSummary.GstSummaryExportWriter.ToXlsx(result),
            (r, b) => r.RenderGstSummary(result, b),
            ct);
    }

    private (DateOnly StartDate, DateOnly EndDate) ResolveDefaultPeriod(DateOnly? from, DateOnly? to)
    {
        var today = _clock.BusinessDate;
        return (from ?? new DateOnly(today.Year, today.Month, 1), to ?? today);
    }

    private async Task<IActionResult> FormatExportResponseAsync<T>(
        T result,
        string fileStem,
        string? format,
        Guid[]? branchIds,
        Func<string> toCsv,
        Func<byte[]> toXlsx,
        Func<Muhaasib.Infrastructure.Printing.ReportPdfRenderer, Muhaasib.Infrastructure.Printing.ShopBranding?, byte[]> toPdf,
        CancellationToken ct)
    {
        if (WantsJson(format))
            return Ok(result);

        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            return File(toXlsx(), OpeningBalanceXlsxCodec.ContentType, $"{fileStem}.xlsx");
        }

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var pdfBytes = await RenderPdfAsync(branchIds, toPdf, ct);
            return File(pdfBytes, "application/pdf", $"{fileStem}.pdf");
        }

        return File(ReportAggregationHelpers.ToUtf8CsvBytes(toCsv()), "text/csv; charset=utf-8", $"{fileStem}.csv");
    }

    private bool WantsJson(string? format)
        => string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            || (format == null && Request.Headers.Accept.ToString().Contains("application/json"));

    private async Task<byte[]> RenderPdfAsync(
        Guid[]? branchIds,
        Func<Muhaasib.Infrastructure.Printing.ReportPdfRenderer, Muhaasib.Infrastructure.Printing.ShopBranding?, byte[]> render,
        CancellationToken ct)
    {
        var db = HttpContext.RequestServices.GetService(typeof(IAppDbContext)) as IAppDbContext;
        var storage = HttpContext.RequestServices.GetService(typeof(IObjectStorageService)) as IObjectStorageService;
        var renderer = HttpContext.RequestServices.GetService(typeof(Muhaasib.Infrastructure.Printing.ReportPdfRenderer)) as Muhaasib.Infrastructure.Printing.ReportPdfRenderer;
        var targetBranchId = ShopBrandingHelper.ResolveAuthorizedBranchId(branchIds, _scope);
        var branding = db != null ? await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, _scope.TenantId) : null;
        return render(renderer ?? new Muhaasib.Infrastructure.Printing.ReportPdfRenderer(), branding);
    }
}
