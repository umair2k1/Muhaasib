using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;

namespace Muhaasib.Api.Controllers;

internal static class ControllerExtensions
{
    public static void ApplyIdempotentReplayHeader(this ControllerBase controller, IdempotencyReplayFlag replayFlag)
    {
        if (replayFlag.Replayed)
        {
            controller.Response.Headers["Idempotent-Replayed"] = "true";
        }
    }
}

public record CreatedIdResponse(Guid Id);
