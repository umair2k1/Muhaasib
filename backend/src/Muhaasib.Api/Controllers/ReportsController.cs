using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.FinanceOps.EmployeeAdvances;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.GetEmployeeAdvanceBalancesReport;
using Muhaasib.Application.Reporting.Compare;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.Dashboard;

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
        var targetBranchId = branchIds != null && branchIds.Length > 0 ? branchIds[0] : (Guid?)null;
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
}
