using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Settings.GetCreditLimitPolicy;
using Muhaasib.Application.Settings.SetCreditLimitPolicy;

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

    [HttpGet("credit-limit-policy")]
    public async Task<ActionResult<CreditLimitPolicyDto>> GetCreditLimitPolicy(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetCreditLimitPolicyQuery(), ct);
        return Ok(result);
    }

    [HttpPut("credit-limit-policy")]
    public async Task<ActionResult<CreditLimitPolicyDto>> SetCreditLimitPolicy(
        [FromBody] SetCreditLimitPolicyRequest request,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new SetCreditLimitPolicyCommand(request.DefaultBreachMode), ct);
        return Ok(result);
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

public record SetCreditLimitPolicyRequest(string DefaultBreachMode);
