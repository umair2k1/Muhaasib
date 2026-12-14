using MediatR;
using Microsoft.AspNetCore.Mvc;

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
