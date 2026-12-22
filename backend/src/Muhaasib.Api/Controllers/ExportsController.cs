using System.Text;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Reporting;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.Gstr1Export;
using Muhaasib.Application.Reporting.InventoryExport;
using Muhaasib.Application.Reporting.MonthlySales;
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

            var targetBranchId = branchIds != null && branchIds.Length > 0 ? branchIds[0] : (Guid?)null;
            var branding = db != null ? await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, _scope.TenantId) : null;
            var pdfBytes = (renderer ?? new Muhaasib.Infrastructure.Printing.ReportPdfRenderer()).RenderInventoryExport(result, branding);
            return File(pdfBytes, "application/pdf", $"inventory-{_clock.BusinessDate:yyyyMMdd}.pdf");
        }

        bool canViewCost = _scope.HasPermission(PermissionCatalog.InventoryCostView);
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
        var targetBranchId = branchIds is { Length: > 0 } ? branchIds[0] : (Guid?)null;
        var branding = db != null ? await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, _scope.TenantId) : null;
        return render(renderer ?? new Muhaasib.Infrastructure.Printing.ReportPdfRenderer(), branding);
    }
}
