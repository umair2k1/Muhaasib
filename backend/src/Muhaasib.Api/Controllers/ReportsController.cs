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
using Muhaasib.Application.Reporting.MonthlySales;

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
}
