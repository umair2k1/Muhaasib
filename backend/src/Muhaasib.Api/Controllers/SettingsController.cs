using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Settings.FinanceProviders;
using Muhaasib.Application.Settings.FinanceProviders.AddFinanceProvider;
using Muhaasib.Application.Settings.FinanceProviders.GetFinanceProviders;
using Muhaasib.Application.Settings.FinanceProviders.RemoveFinanceProvider;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/settings")]
public class SettingsController : ControllerBase
{
    private readonly IMediator _mediator;

    public SettingsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("finance-providers")]
    public async Task<ActionResult<IReadOnlyList<FinanceProviderDto>>> GetFinanceProviders(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetFinanceProvidersQuery(), ct);
        return Ok(result);
    }

    public record AddFinanceProviderRequest(string DisplayName);

    [HttpPost("finance-providers")]
    public async Task<IActionResult> AddFinanceProvider([FromBody] AddFinanceProviderRequest request, CancellationToken ct)
    {
        await _mediator.Send(new AddFinanceProviderCommand(request.DisplayName), ct);
        return Ok();
    }

    [HttpDelete("finance-providers/{normalizedName}")]
    public async Task<IActionResult> RemoveFinanceProvider(string normalizedName, CancellationToken ct)
    {
        await _mediator.Send(new RemoveFinanceProviderCommand(normalizedName), ct);
        return NoContent();
    }

    [HttpGet("{key}")]
    public async Task<IActionResult> GetSetting(string key, [FromQuery] Guid? branchId, CancellationToken ct)
    {
        var json = await _mediator.Send(new Muhaasib.Application.Settings.GetSetting.GetSettingQuery(key, branchId), ct);
        if (json == null)
        {
            return NotFound();
        }
        return Content(json, "application/json");
    }


    [HttpPatch("{key}")]
    public async Task<IActionResult> PatchSetting(string key, [FromBody] System.Text.Json.JsonElement body, [FromQuery] Guid? branchId, CancellationToken ct)
    {
        var rawJson = body.GetRawText();
        await _mediator.Send(new Muhaasib.Application.Settings.PatchSetting.PatchSettingCommand(key, rawJson, branchId), ct);
        return NoContent();
    }
}
