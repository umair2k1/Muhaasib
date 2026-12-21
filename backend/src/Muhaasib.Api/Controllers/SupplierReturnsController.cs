using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Suppliers.CreateReturn;

using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Suppliers.GetReturnById;
using Muhaasib.Infrastructure.Printing;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/supplier-returns")]
public class SupplierReturnsController : ControllerBase
{
    private readonly IMediator _mediator;

    public SupplierReturnsController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateSupplierReturnCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("{id:guid}/note.pdf")]
    public async Task<IActionResult> GetReturnNotePdf(
        Guid id,
        [FromServices] SupplierReturnPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var ret = await _mediator.Send(new GetSupplierReturnByIdQuery(id), ct);
        var dto = await MapToSupplierReturnPdfDto(ret, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        var bytes = renderer.Render(dto);
        return File(bytes, "application/pdf", $"return-{ret.ReturnNumber}.pdf");
    }

    [HttpPost("{id:guid}/note/archive")]
    [ProducesResponseType(typeof(Muhaasib.Application.Documents.DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Documents.DocumentAttachmentDto>> ArchiveReturnNotePdf(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] SupplierReturnPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var ret = await _mediator.Send(new GetSupplierReturnByIdQuery(id), ct);
        var dto = await MapToSupplierReturnPdfDto(ret, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        var bytes = renderer.Render(dto);
        var sha256 = Muhaasib.Domain.Documents.DocumentFileValidator.ComputeSha256Hex(bytes);
        var result = await _mediator.Send(
            new Muhaasib.Application.Documents.ArchiveGeneratedDocument.ArchiveGeneratedDocumentCommand(
                Muhaasib.Domain.Documents.DocumentOwnerType.SupplierReturn,
                id,
                bytes,
                sha256,
                $"return-{ret.ReturnNumber}.pdf",
                "application/pdf")
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    private static async Task<SupplierReturnPdfDto> MapToSupplierReturnPdfDto(
        SupplierReturnDto ret,
        IAppDbContext db,
        IObjectStorageService storage,
        Guid tenantId,
        string? mediaBucket,
        CancellationToken ct)
    {
        var branding = await ShopBrandingHelper.ResolveAsync(ret.BranchId, db, ct, storage, tenantId, mediaBucket);

        var lines = ret.Items.Select(i => new SupplierReturnLineDto(
            ItemName: i.ItemName,
            Qty: i.Qty,
            ReturnRate: i.ReturnRate,
            LineTotal: i.LineTotal,
            ImeiNumbers: i.ImeiNumbers
        )).ToList();

        return new SupplierReturnPdfDto(
            ShopName: branding.ShopName,
            ReturnNumber: ret.ReturnNumber,
            ReturnDate: ret.ReturnDate,
            SupplierName: ret.SupplierName,
            SupplierPhone: ret.SupplierPhone,
            SupplierAddress: ret.SupplierAddress,
            Lines: lines,
            TotalAmount: ret.TotalAmount,
            SettlementType: ret.SettlementType,
            Reason: ret.Reason,
            LogoBytes: branding.LogoBytes,
            ShopAddress: branding.Address,
            ShopPhone: branding.Phone
        );
    }
}
