using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.Search;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Sales.ReconcilePayment;
using Muhaasib.Application.Sales.VoidSale;
using Muhaasib.Application.Sales.RefundSale;
using Muhaasib.Application.Sales.ExchangeSale;
using Muhaasib.Application.Sales.WhatsAppShare;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Sales.RecordPayment;
using Muhaasib.Application.Sales.SetSaleDueDate;

using Muhaasib.Infrastructure.Printing;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/sales")]
public class SalesController : ControllerBase
{
    private readonly IMediator _mediator;

    public SalesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<SaleSummaryDto>>> GetSales(
        [FromQuery] GetSalesQuery query,
        CancellationToken ct)
    {
        var result = await _mediator.Send(query, ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SaleDetailDto>> GetSaleById(
        Guid id,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new GetSaleByIdQuery(id), ct);
        return Ok(result);
    }
    [HttpGet("{id:guid}/invoice.pdf")]
    public async Task<IActionResult> GetInvoicePdf(
        Guid id,
        [FromServices] InvoicePdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var detail = await _mediator.Send(new GetSaleByIdQuery(id), ct);
        var dto = await MapToInvoicePdfDto(detail, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        var bytes = renderer.Render(dto);
        return File(bytes, "application/pdf", $"{detail.InvoiceNumber}.pdf");
    }

    [HttpPost("{id:guid}/invoice/archive")]
    [ProducesResponseType(typeof(Muhaasib.Application.Documents.DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Documents.DocumentAttachmentDto>> ArchiveInvoicePdf(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] InvoicePdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var detail = await _mediator.Send(new GetSaleByIdQuery(id), ct);
        var dto = await MapToInvoicePdfDto(detail, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        var bytes = renderer.Render(dto);
        var sha256 = Muhaasib.Domain.Documents.DocumentFileValidator.ComputeSha256Hex(bytes);
        var result = await _mediator.Send(
            new Muhaasib.Application.Documents.ArchiveGeneratedDocument.ArchiveGeneratedDocumentCommand(
                Muhaasib.Domain.Documents.DocumentOwnerType.SaleInvoice,
                id,
                bytes,
                sha256,
                $"{detail.InvoiceNumber}.pdf",
                "application/pdf")
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    private static async Task<InvoicePdfDto> MapToInvoicePdfDto(
        SaleDetailDto detail,
        IAppDbContext db,
        IObjectStorageService storage,
        Guid tenantId,
        string? mediaBucket,
        CancellationToken ct)
    {
        var branding = await ShopBrandingHelper.ResolveAsync(detail.BranchId, db, ct, storage, tenantId, mediaBucket);

        var lines = detail.Items.Select(item => new InvoicePdfLineDto(
            ItemName: item.ItemName,
            Hsn: item.HsnSnapshot,
            Qty: item.Qty,
            PricePerUnit: item.PricePerUnit,
            Taxable: item.Taxable,
            Cgst: item.Cgst,
            Sgst: item.Sgst,
            Imei: item.Imei,
            IsGift: item.IsGift,
            UnitOfMeasure: item.UnitOfMeasure,
            EnteredQty: item.EnteredQty,
            EnteredUnit: item.EnteredUnit
        )).ToList();

        return new InvoicePdfDto(
            ShopName: branding.ShopName,
            ShopAddress: branding.Address,
            ShopPhone: branding.Phone,
            ShopEmail: branding.Email,
            ShopGstin: branding.Gstin,
            InvoiceNumber: detail.InvoiceNumber,
            InvoiceType: detail.InvoiceType,
            SaleDate: detail.SaleDate,
            CustomerName: string.IsNullOrWhiteSpace(detail.CustomerName) ? "Walk-in Customer" : detail.CustomerName,
            CustomerGstin: detail.CustomerGstin,
            Lines: lines,
            TotalTaxable: detail.TotalTaxable,
            TotalCgst: detail.TotalCgst,
            TotalSgst: detail.TotalSgst,
            Discount: detail.Discount,
            GrandTotal: detail.GrandTotal,
            AmountPaid: detail.AmountPaid,
            Balance: detail.Balance,
            PaymentMode: detail.PaymentMode,
            Description: detail.Description,
            IrnDisplay: null,
            IrnQrDataUrl: null,
            LogoBytes: branding.LogoBytes,
            CustomerPhone: null
        );
    }


    public record RecordPaymentBody(decimal Amount, string PaymentMode, Guid? PaymentAccountId = null);

    [HttpPost("{id:guid}/payments")]
    public async Task<ActionResult<RecordPaymentResult>> RecordPayment(
        Guid id,
        [FromBody] RecordPaymentBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new RecordPaymentCommand(id, body.Amount, body.PaymentMode, body.PaymentAccountId)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);

        if (replayFlag.Replayed)
        {
            Response.Headers["Idempotent-Replayed"] = "true";
        }

        return Ok(result);
    }

    public record ReconcilePaymentBody(string? OperationId = null, string? IdempotencyKey = null);

    [HttpPost("{id:guid}/payments/reconcile")]
    [AllowNullBranchContext]
    public async Task<ActionResult<ReconcilePaymentResult>> ReconcilePayment(
        Guid id,
        [FromBody] ReconcilePaymentBody body,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new ReconcilePaymentCommand(id, body.OperationId, body.IdempotencyKey), ct);
        return Ok(result);
    }

    public record VoidSaleBody(string Reason, Guid? ReturnBranchId = null);

    [HttpPost("{id:guid}/void")]
    public async Task<IActionResult> VoidSale(
        Guid id,
        [FromBody] VoidSaleBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        await _mediator.Send(new VoidSaleCommand(id, body.Reason, body.ReturnBranchId) { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok();
    }

    public record RefundSaleBody(
        IReadOnlyList<Guid>? SaleItemIds,
        string Reason,
        decimal RefundAmount,
        Guid? ReturnBranchId = null,
        IReadOnlyList<Guid>? DamagedSaleItemIds = null);

    [HttpPost("{id:guid}/refund")]
    public async Task<IActionResult> RefundSale(
        Guid id,
        [FromBody] RefundSaleBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        await _mediator.Send(new RefundSaleCommand(id, body.SaleItemIds, body.Reason, body.RefundAmount, body.ReturnBranchId, body.DamagedSaleItemIds)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok();
    }

    public record ExchangeSaleBody(
        IReadOnlyList<Guid> ReturnSaleItemIds,
        IReadOnlyList<CheckoutCartLine> ReplacementLines,
        string Reason,
        decimal? ReturnAmount = null,
        IReadOnlyList<Guid>? DamagedSaleItemIds = null,
        Guid? ReturnBranchId = null,
        decimal ReplacementInvoiceDiscount = 0m,
        IReadOnlyList<CheckoutPayment>? SettlementPayments = null,
        decimal? RefundSettlementAmount = null,
        string? RefundSettlementPaymentMode = null,
        string? Description = null,
        Guid? BelowMspApprovalRequestId = null,
        Guid? ExcessDiscountApprovalRequestId = null,
        Guid? CreditLimitApprovalRequestId = null);

    [HttpPost("{id:guid}/exchange")]
    public async Task<ActionResult<ExchangeSaleResult>> ExchangeSale(
        Guid id,
        [FromBody] ExchangeSaleBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new ExchangeSaleCommand(
            id,
            body.ReturnSaleItemIds,
            body.ReplacementLines,
            body.Reason,
            body.ReturnAmount,
            body.DamagedSaleItemIds,
            body.ReturnBranchId,
            body.ReplacementInvoiceDiscount,
            body.SettlementPayments,
            body.RefundSettlementAmount,
            body.RefundSettlementPaymentMode,
            body.Description,
            body.BelowMspApprovalRequestId,
            body.ExcessDiscountApprovalRequestId,
            body.CreditLimitApprovalRequestId)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("{id:guid}/exchanges")]
    public async Task<ActionResult<IReadOnlyList<SaleExchangeDto>>> GetSaleExchanges(
        Guid id,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new GetSaleExchangesQuery(id), ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}/whatsapp-share")]
    public async Task<ActionResult<WhatsAppBillShareDto>> GetWhatsAppBillShare(
        Guid id,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new GetWhatsAppBillShareQuery(id), ct);
        return Ok(result);
    }

    public record SetSaleDueDateBody(DateOnly? DueDate);

    [HttpPatch("{id:guid}/due-date")]
    public async Task<ActionResult<SaleDueDateResult>> SetSaleDueDate(
        Guid id,
        [FromBody] SetSaleDueDateBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new SetSaleDueDateCommand(id, body.DueDate)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}
