using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Suppliers.CreateReturn;

using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Suppliers.GetReturnById;
using Muhaasib.Application.Suppliers.GetReturns;
using Muhaasib.Infrastructure.Printing;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/supplier-returns")]
public class SupplierReturnsController : ControllerBase
{
    private readonly IMediator _mediator;

    public SupplierReturnsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<SupplierReturnSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<SupplierReturnSummaryDto>>> List(
        [FromQuery] Guid? supplierId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? settlementType = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(
            new GetSupplierReturnsQuery(supplierId, branchId, settlementType, fromDate, toDate, page, pageSize),
            ct));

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
