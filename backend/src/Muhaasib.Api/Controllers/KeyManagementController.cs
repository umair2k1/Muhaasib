using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Security;
using Muhaasib.Application.Security.ConfigureRecoveryKey;
using Muhaasib.Application.Security.GetKeyStatus;
using Muhaasib.Application.Security.RevokeTenantKey;
using Muhaasib.Application.Security.RotateTenantKey;
using Muhaasib.Application.Security.VerifyRecoveryPassphrase;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/security/keys")]
public class KeyManagementController : ControllerBase
{
    private readonly IMediator _mediator;

    public KeyManagementController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TenantEncryptionKeyDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TenantEncryptionKeyDto>>> List(CancellationToken ct)
        => Ok(await _mediator.Send(new GetKeyStatusQuery(), ct));

    [HttpPost("rotate")]
    [ProducesResponseType(typeof(TenantEncryptionKeyDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TenantEncryptionKeyDto>> Rotate(
        [FromBody] RotateTenantKeyBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new RotateTenantKeyCommand(body?.RecoveryPassphrase, body?.Reason)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("recovery")]
    [ProducesResponseType(typeof(TenantEncryptionKeyDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TenantEncryptionKeyDto>> ConfigureRecovery(
        [FromBody] ConfigureRecoveryKeyBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new ConfigureRecoveryKeyCommand(body.RecoveryPassphrase)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("recovery/verify")]
    [ProducesResponseType(typeof(RecoveryVerificationResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<RecoveryVerificationResult>> VerifyRecovery(
        [FromBody] VerifyRecoveryPassphraseBody body,
        CancellationToken ct)
        => Ok(await _mediator.Send(new VerifyRecoveryPassphraseQuery(body.RecoveryPassphrase, body.KeyVersion), ct));

    [HttpPost("{version:int}/revoke")]
    [ProducesResponseType(typeof(RevokeTenantKeyResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<RevokeTenantKeyResult>> Revoke(
        int version,
        [FromBody] RevokeTenantKeyBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new RevokeTenantKeyCommand(version, body?.Reason, body?.ReplacementRecoveryPassphrase)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}

public record RotateTenantKeyBody(string? RecoveryPassphrase = null, string? Reason = null);

public record ConfigureRecoveryKeyBody(string RecoveryPassphrase);

public record VerifyRecoveryPassphraseBody(string RecoveryPassphrase, int? KeyVersion = null);

public record RevokeTenantKeyBody(string? Reason = null, string? ReplacementRecoveryPassphrase = null);
