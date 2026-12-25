using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.FinanceOps.EmployeeAdvances;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.GetEmployeeAdvanceBalancesReport;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.Compare;
using Muhaasib.Application.Reporting.CustomerOutstanding;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.Dashboard;
using Muhaasib.Application.Reporting.DateRangeSales;
using Muhaasib.Application.Reporting.DiscountsAndReturns;
using Muhaasib.Application.Reporting.MonthlySales;
using Muhaasib.Application.Reporting.ProfitAndLoss;
using Muhaasib.Application.Reporting.StockAdjustments;
using Muhaasib.Application.Reporting.SupplierOutstanding;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/reports")]
public class ReportsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IBusinessClock _clock;

    public ReportsController(IMediator mediator, IBusinessClock clock)
    {
        _mediator = mediator;
        _clock = clock;
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard([FromQuery] Guid[]? branchIds, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetDashboardQuery(branchIds), ct);
        return Ok(result);
    }

    [HttpGet("daily-sales")]
    public async Task<IActionResult> GetDailySales(
        [FromQuery] DateOnly? date,
        [FromQuery] Guid[]? branchIds,
        CancellationToken ct)
    {
        var targetDate = date ?? _clock.BusinessDate;
        var result = await _mediator.Send(new GetDailySalesReportQuery(targetDate, branchIds), ct);
        return Ok(result);
    }

    [HttpGet("daily-sales.pdf")]
    public async Task<IActionResult> GetDailySalesPdf(
        [FromQuery] DateOnly? date,
        [FromQuery] Guid[]? branchIds,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] Muhaasib.Application.Abstractions.IAppDbContext db,
        [FromServices] Muhaasib.Application.Abstractions.IObjectStorageService storage,
        [FromServices] Muhaasib.Application.Abstractions.IAccessScope scope,
        CancellationToken ct)
    {
        var targetDate = date ?? _clock.BusinessDate;
        var result = await _mediator.Send(new GetDailySalesReportQuery(targetDate, branchIds), ct);
        var targetBranchId = ShopBrandingHelper.ResolveAuthorizedBranchId(branchIds, scope);
        var branding = await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, scope.TenantId);
        var bytes = renderer.RenderDailySales(result, branding);
        return File(bytes, "application/pdf", $"daily-sales-{targetDate:yyyyMMdd}.pdf");
    }

    [HttpGet("compare")]
    public async Task<IActionResult> GetBranchComparison(
        [FromQuery] DateOnly? date,
        CancellationToken ct)
    {
        var targetDate = date ?? _clock.BusinessDate;
        var result = await _mediator.Send(new GetBranchComparisonQuery(targetDate), ct);
        return Ok(result);
    }

    [HttpGet("employee-advances")]
    [ProducesResponseType(typeof(EmployeeAdvanceBalancesReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EmployeeAdvanceBalancesReportDto>> GetEmployeeAdvanceBalances(
        [FromQuery] DateOnly? asOfDate = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] Guid? employeeUserId = null,
        [FromQuery] bool includeSettled = true,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetEmployeeAdvanceBalancesReportQuery(
            asOfDate, branchId, employeeUserId, includeSettled), ct));

    [HttpGet("savings")]
    [ProducesResponseType(typeof(Muhaasib.Application.Savings.SavingsReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Savings.SavingsReportDto>> GetSavingsReport(
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] Guid? branchId = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new Muhaasib.Application.Savings.GetSavingsReportQuery(
            fromDate, toDate, branchId), ct));

    [HttpGet("day-end-closing")]
    [ProducesResponseType(typeof(Muhaasib.Application.Cash.DayEndClosingReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Cash.DayEndClosingReportDto>> GetDayEndClosing(
        [FromQuery] Guid branchId,
        [FromQuery] DateOnly? date = null,
        CancellationToken ct = default)
    {
        var targetDate = date ?? _clock.BusinessDate;
        return Ok(await _mediator.Send(
            new Muhaasib.Application.Reporting.DayEndClosing.GetDayEndClosingReportQuery(branchId, targetDate),
            ct));
    }

    [HttpGet("monthly-sales")]
    [ProducesResponseType(typeof(MonthlySalesReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<MonthlySalesReportDto>> GetMonthlySales(
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        [FromQuery] Guid[]? branchIds = null,
        CancellationToken ct = default)
    {
        var today = _clock.BusinessDate;
        var result = await _mediator.Send(
            new GetMonthlySalesReportQuery(year ?? today.Year, month ?? today.Month, branchIds), ct);
        return Ok(result);
    }

    [HttpGet("monthly-sales.pdf")]
    public async Task<IActionResult> GetMonthlySalesPdf(
        [FromQuery] int? year,
        [FromQuery] int? month,
        [FromQuery] Guid[]? branchIds,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var today = _clock.BusinessDate;
        var targetYear = year ?? today.Year;
        var targetMonth = month ?? today.Month;
        var result = await _mediator.Send(new GetMonthlySalesReportQuery(targetYear, targetMonth, branchIds), ct);
        var targetBranchId = ShopBrandingHelper.ResolveAuthorizedBranchId(branchIds, scope);
        var branding = await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, scope.TenantId);
        var bytes = renderer.RenderMonthlySales(result, branding);
        return File(bytes, "application/pdf", $"monthly-sales-{targetYear:0000}{targetMonth:00}.pdf");
    }

    [HttpGet("business-ledger")]
    [ProducesResponseType(typeof(CompleteBusinessLedgerDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CompleteBusinessLedgerDto>> GetBusinessLedger(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string[]? classifications = null,
        CancellationToken ct = default)
    {
        var today = _clock.BusinessDate;
        var startDate = from ?? new DateOnly(today.Year, today.Month, 1);
        var endDate = to ?? today;
        var result = await _mediator.Send(
            new GetCompleteBusinessLedgerQuery(startDate, endDate, branchIds, classifications), ct);
        return Ok(result);
    }

    [HttpGet("business-ledger.pdf")]
    public async Task<IActionResult> GetBusinessLedgerPdf(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid[]? branchIds,
        [FromQuery] string[]? classifications,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var today = _clock.BusinessDate;
        var startDate = from ?? new DateOnly(today.Year, today.Month, 1);
        var endDate = to ?? today;
        var result = await _mediator.Send(
            new GetCompleteBusinessLedgerQuery(startDate, endDate, branchIds, classifications), ct);
        var targetBranchId = ShopBrandingHelper.ResolveAuthorizedBranchId(branchIds, scope);
        var branding = await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, scope.TenantId);
        var bytes = renderer.RenderBusinessLedger(result, branding);
        return File(bytes, "application/pdf", $"business-ledger-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}.pdf");
    }

    [HttpGet("customer-outstanding")]
    [ProducesResponseType(typeof(CustomerOutstandingReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CustomerOutstandingReportDto>> GetCustomerOutstanding(
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool includeZeroBalance = false,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(
            new GetCustomerOutstandingReportQuery(branchId, includeZeroBalance, search), ct));

    [HttpGet("date-range-sales")]
    [ProducesResponseType(typeof(DateRangeSalesReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DateRangeSalesReportDto>> GetDateRangeSales(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string? category = null,
        [FromQuery] Guid? productId = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        return Ok(await _mediator.Send(
            new GetDateRangeSalesReportQuery(startDate, endDate, branchIds, category, productId), ct));
    }

    [HttpGet("date-range-sales.pdf")]
    public async Task<IActionResult> GetDateRangeSalesPdf(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid[]? branchIds,
        [FromQuery] string? category,
        [FromQuery] Guid? productId,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(
            new GetDateRangeSalesReportQuery(startDate, endDate, branchIds, category, productId), ct);
        var branding = await ResolveBrandingAsync(branchIds, db, storage, scope, ct);
        var bytes = renderer.RenderDateRangeSales(result, branding);
        return File(bytes, "application/pdf", $"date-range-sales-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}.pdf");
    }

    [HttpGet("discounts-returns")]
    [ProducesResponseType(typeof(DiscountsAndReturnsReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DiscountsAndReturnsReportDto>> GetDiscountsAndReturns(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        return Ok(await _mediator.Send(
            new GetDiscountsAndReturnsReportQuery(startDate, endDate, branchIds), ct));
    }

    [HttpGet("discounts-returns.pdf")]
    public async Task<IActionResult> GetDiscountsAndReturnsPdf(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid[]? branchIds,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(new GetDiscountsAndReturnsReportQuery(startDate, endDate, branchIds), ct);
        var branding = await ResolveBrandingAsync(branchIds, db, storage, scope, ct);
        var bytes = renderer.RenderDiscountsAndReturns(result, branding);
        return File(bytes, "application/pdf", $"discounts-returns-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}.pdf");
    }

    [HttpGet("supplier-outstanding")]
    [ProducesResponseType(typeof(SupplierOutstandingReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<SupplierOutstandingReportDto>> GetSupplierOutstanding(
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool includeZeroBalance = false,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(
            new GetSupplierOutstandingReportQuery(branchId, includeZeroBalance, search), ct));

    [HttpGet("supplier-outstanding.pdf")]
    public async Task<IActionResult> GetSupplierOutstandingPdf(
        [FromQuery] Guid? branchId,
        [FromQuery] bool includeZeroBalance,
        [FromQuery] string? search,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new GetSupplierOutstandingReportQuery(branchId, includeZeroBalance, search), ct);
        var branchIds = branchId.HasValue ? new[] { branchId.Value } : null;
        var branding = await ResolveBrandingAsync(branchIds, db, storage, scope, ct);
        var bytes = renderer.RenderSupplierOutstanding(result, branding);
        return File(bytes, "application/pdf", $"supplier-outstanding-{_clock.BusinessDate:yyyyMMdd}.pdf");
    }

    [HttpGet("stock-adjustments")]
    [ProducesResponseType(typeof(StockAdjustmentsReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockAdjustmentsReportDto>> GetStockAdjustments(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        [FromQuery] string[]? movementTypes = null,
        [FromQuery] Guid? productId = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] string? deviceId = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        return Ok(await _mediator.Send(
            new GetStockAdjustmentsReportQuery(startDate, endDate, branchIds, movementTypes, productId, userId, deviceId), ct));
    }

    [HttpGet("stock-adjustments.pdf")]
    public async Task<IActionResult> GetStockAdjustmentsPdf(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid[]? branchIds,
        [FromQuery] string[]? movementTypes,
        [FromQuery] Guid? productId,
        [FromQuery] Guid? userId,
        [FromQuery] string? deviceId,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(
            new GetStockAdjustmentsReportQuery(startDate, endDate, branchIds, movementTypes, productId, userId, deviceId), ct);
        var branding = await ResolveBrandingAsync(branchIds, db, storage, scope, ct);
        var bytes = renderer.RenderStockAdjustments(result, branding);
        return File(bytes, "application/pdf", $"stock-adjustments-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}.pdf");
    }

    [HttpGet("profit-and-loss")]
    [ProducesResponseType(typeof(ProfitAndLossReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProfitAndLossReportDto>> GetProfitAndLoss(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        return Ok(await _mediator.Send(
            new GetProfitAndLossReportQuery(startDate, endDate, branchIds), ct));
    }

    [HttpGet("profit-and-loss.pdf")]
    public async Task<IActionResult> GetProfitAndLossPdf(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid[]? branchIds,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(new GetProfitAndLossReportQuery(startDate, endDate, branchIds), ct);
        var branding = await ResolveBrandingAsync(branchIds, db, storage, scope, ct);
        var bytes = renderer.RenderProfitAndLoss(result, branding);
        return File(bytes, "application/pdf", $"profit-and-loss-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}.pdf");
    }

    [HttpGet("gst-summary")]
    [ProducesResponseType(typeof(Muhaasib.Application.Reporting.GstSummary.GstSummaryReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Reporting.GstSummary.GstSummaryReportDto>> GetGstSummary(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid[]? branchIds = null,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        return Ok(await _mediator.Send(
            new Muhaasib.Application.Reporting.GstSummary.GetGstSummaryReportQuery(startDate, endDate, branchIds), ct));
    }

    [HttpGet("gst-summary.pdf")]
    public async Task<IActionResult> GetGstSummaryPdf(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid[]? branchIds,
        [FromServices] Muhaasib.Infrastructure.Printing.ReportPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        CancellationToken ct = default)
    {
        var (startDate, endDate) = ResolveDefaultPeriod(from, to);
        var result = await _mediator.Send(
            new Muhaasib.Application.Reporting.GstSummary.GetGstSummaryReportQuery(startDate, endDate, branchIds), ct);
        var branding = await ResolveBrandingAsync(branchIds, db, storage, scope, ct);
        var bytes = renderer.RenderGstSummary(result, branding);
        return File(bytes, "application/pdf", $"gst-summary-{startDate:yyyyMMdd}-{endDate:yyyyMMdd}.pdf");
    }

    private (DateOnly StartDate, DateOnly EndDate) ResolveDefaultPeriod(DateOnly? from, DateOnly? to)
    {
        var today = _clock.BusinessDate;
        return (from ?? new DateOnly(today.Year, today.Month, 1), to ?? today);
    }

    private static async Task<Muhaasib.Infrastructure.Printing.ShopBranding?> ResolveBrandingAsync(
        Guid[]? branchIds,
        IAppDbContext db,
        IObjectStorageService storage,
        IAccessScope scope,
        CancellationToken ct)
    {
        var targetBranchId = ShopBrandingHelper.ResolveAuthorizedBranchId(branchIds, scope);
        return await ShopBrandingHelper.ResolveAsync(targetBranchId, db, ct, storage, scope.TenantId);
    }
}
