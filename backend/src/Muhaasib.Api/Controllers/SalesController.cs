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
            Category: item.Category,
            UnitOfMeasure: item.UnitOfMeasure,
            EnteredQty: item.EnteredQty,
            EnteredUnit: item.EnteredUnit,
            Igst: item.Igst,
            GstRate: item.GstRateSnapshot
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
            CustomerPhone: null,
            TotalIgst: detail.TotalIgst,
            PlaceOfSupplyStateCode: detail.PlaceOfSupplyStateCode
        );
    }


    public record RecordPaymentBody(
        decimal Amount,
        string PaymentMode,
        Guid? PaymentAccountId = null,
        string? PaymentReference = null,
        string? MaskedPayerDetails = null);

    [HttpPost("{id:guid}/payments")]
    public async Task<ActionResult<RecordPaymentResult>> RecordPayment(
        Guid id,
        [FromBody] RecordPaymentBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new RecordPaymentCommand(
            id,
            body.Amount,
            body.PaymentMode,
            body.PaymentAccountId,
            body.PaymentReference,
            body.MaskedPayerDetails)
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

    // ── Credit Notes (§6.3, §6.5) ─────────────────────────────────────────────

    [HttpGet("credit-notes")]
    [ProducesResponseType(typeof(PagedResult<Muhaasib.Application.Sales.CreditNotes.CreditNoteSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<Muhaasib.Application.Sales.CreditNotes.CreditNoteSummaryDto>>> GetCreditNotes(
        [FromQuery] Guid? branchId = null,
        [FromQuery] Guid? originalSaleId = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] bool? noBillOnly = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new Muhaasib.Application.Sales.CreditNotes.GetCreditNotesQuery(
            branchId, originalSaleId, customerId, noBillOnly, fromDate, toDate, page, pageSize), ct));

    [HttpGet("credit-notes/{id:guid}")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.CreditNotes.CreditNoteDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Sales.CreditNotes.CreditNoteDetailDto>> GetCreditNoteById(
        Guid id,
        CancellationToken ct)
        => Ok(await _mediator.Send(new Muhaasib.Application.Sales.CreditNotes.GetCreditNoteByIdQuery(id), ct));

    [HttpPost("credit-notes")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.CreditNotes.CreditNoteDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<Muhaasib.Application.Sales.CreditNotes.CreditNoteDetailDto>> CreateCreditNote(
        [FromBody] Muhaasib.Application.Sales.CreditNotes.CreateCreditNoteCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Created($"/api/sales/credit-notes/{result.Id}", result);
    }

    [HttpGet("credit-notes/{id:guid}/pdf")]
    public async Task<IActionResult> GetCreditNotePdf(
        Guid id,
        [FromServices] GstDocumentPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var cn = await _mediator.Send(new Muhaasib.Application.Sales.CreditNotes.GetCreditNoteByIdQuery(id), ct);
        var bytes = await RenderCreditNotePdfAsync(cn, renderer, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        return File(bytes, "application/pdf", $"{cn.CreditNoteNumber}.pdf");
    }

    [HttpPost("credit-notes/{id:guid}/archive")]
    [ProducesResponseType(typeof(Muhaasib.Application.Documents.DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Documents.DocumentAttachmentDto>> ArchiveCreditNotePdf(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] GstDocumentPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var cn = await _mediator.Send(new Muhaasib.Application.Sales.CreditNotes.GetCreditNoteByIdQuery(id), ct);
        var bytes = await RenderCreditNotePdfAsync(cn, renderer, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        var sha256 = Muhaasib.Domain.Documents.DocumentFileValidator.ComputeSha256Hex(bytes);
        var result = await _mediator.Send(
            new Muhaasib.Application.Documents.ArchiveGeneratedDocument.ArchiveGeneratedDocumentCommand(
                Muhaasib.Domain.Documents.DocumentOwnerType.CreditNote, id, bytes, sha256, $"{cn.CreditNoteNumber}.pdf", "application/pdf")
            { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    // ── Delivery Challans (§6.3, Rule 55) ─────────────────────────────────────

    [HttpGet("delivery-challans")]
    [ProducesResponseType(typeof(PagedResult<Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanSummaryDto>>> GetDeliveryChallans(
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? status = null,
        [FromQuery] string? challanType = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new Muhaasib.Application.Sales.DeliveryChallans.GetDeliveryChallansQuery(
            branchId, status, challanType, fromDate, toDate, page, pageSize), ct));

    [HttpGet("delivery-challans/{id:guid}")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanDetailDto>> GetDeliveryChallanById(
        Guid id,
        CancellationToken ct)
        => Ok(await _mediator.Send(new Muhaasib.Application.Sales.DeliveryChallans.GetDeliveryChallanByIdQuery(id), ct));

    [HttpPost("delivery-challans")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanDetailDto>> CreateDeliveryChallan(
        [FromBody] Muhaasib.Application.Sales.DeliveryChallans.CreateDeliveryChallanCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Created($"/api/sales/delivery-challans/{result.Id}", result);
    }

    public record CancelDeliveryChallanBody(string? Reason = null);

    [HttpPost("delivery-challans/{id:guid}/cancel")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanDetailDto>> CancelDeliveryChallan(
        Guid id,
        [FromBody] CancelDeliveryChallanBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new Muhaasib.Application.Sales.DeliveryChallans.CancelDeliveryChallanCommand(id, body?.Reason)
            { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("delivery-challans/{id:guid}/pdf")]
    public async Task<IActionResult> GetDeliveryChallanPdf(
        Guid id,
        [FromServices] GstDocumentPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var dc = await _mediator.Send(new Muhaasib.Application.Sales.DeliveryChallans.GetDeliveryChallanByIdQuery(id), ct);
        var bytes = await RenderDeliveryChallanPdfAsync(dc, renderer, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        return File(bytes, "application/pdf", $"{dc.ChallanNumber}.pdf");
    }

    [HttpPost("delivery-challans/{id:guid}/archive")]
    [ProducesResponseType(typeof(Muhaasib.Application.Documents.DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Documents.DocumentAttachmentDto>> ArchiveDeliveryChallanPdf(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] GstDocumentPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var dc = await _mediator.Send(new Muhaasib.Application.Sales.DeliveryChallans.GetDeliveryChallanByIdQuery(id), ct);
        var bytes = await RenderDeliveryChallanPdfAsync(dc, renderer, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        var sha256 = Muhaasib.Domain.Documents.DocumentFileValidator.ComputeSha256Hex(bytes);
        var result = await _mediator.Send(
            new Muhaasib.Application.Documents.ArchiveGeneratedDocument.ArchiveGeneratedDocumentCommand(
                Muhaasib.Domain.Documents.DocumentOwnerType.DeliveryChallan, id, bytes, sha256, $"{dc.ChallanNumber}.pdf", "application/pdf")
            { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    // ── Payment Receipts (§6.3) ───────────────────────────────────────────────

    [HttpGet("payment-receipts")]
    [ProducesResponseType(typeof(PagedResult<Muhaasib.Application.Sales.PaymentReceipts.PaymentReceiptDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<Muhaasib.Application.Sales.PaymentReceipts.PaymentReceiptDto>>> GetPaymentReceipts(
        [FromQuery] Guid? branchId = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] Guid? saleId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new Muhaasib.Application.Sales.PaymentReceipts.GetPaymentReceiptsQuery(
            branchId, customerId, saleId, fromDate, toDate, page, pageSize), ct));

    [HttpGet("payment-receipts/{id:guid}")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.PaymentReceipts.PaymentReceiptDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Sales.PaymentReceipts.PaymentReceiptDto>> GetPaymentReceiptById(
        Guid id,
        CancellationToken ct)
        => Ok(await _mediator.Send(new Muhaasib.Application.Sales.PaymentReceipts.GetPaymentReceiptByIdQuery(id), ct));

    [HttpPost("payment-receipts")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.PaymentReceipts.PaymentReceiptDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<Muhaasib.Application.Sales.PaymentReceipts.PaymentReceiptDto>> IssuePaymentReceipt(
        [FromBody] Muhaasib.Application.Sales.PaymentReceipts.IssuePaymentReceiptCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Created($"/api/sales/payment-receipts/{result.Id}", result);
    }

    [HttpGet("payment-receipts/{id:guid}/pdf")]
    public async Task<IActionResult> GetPaymentReceiptPdf(
        Guid id,
        [FromServices] GstDocumentPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var pr = await _mediator.Send(new Muhaasib.Application.Sales.PaymentReceipts.GetPaymentReceiptByIdQuery(id), ct);
        var bytes = await RenderPaymentReceiptPdfAsync(pr, renderer, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        return File(bytes, "application/pdf", $"{pr.ReceiptNumber}.pdf");
    }

    [HttpPost("payment-receipts/{id:guid}/archive")]
    [ProducesResponseType(typeof(Muhaasib.Application.Documents.DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<Muhaasib.Application.Documents.DocumentAttachmentDto>> ArchivePaymentReceiptPdf(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] GstDocumentPdfRenderer renderer,
        [FromServices] IAppDbContext db,
        [FromServices] IObjectStorageService storage,
        [FromServices] IAccessScope scope,
        [FromServices] Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        CancellationToken ct)
    {
        var pr = await _mediator.Send(new Muhaasib.Application.Sales.PaymentReceipts.GetPaymentReceiptByIdQuery(id), ct);
        var bytes = await RenderPaymentReceiptPdfAsync(pr, renderer, db, storage, scope.TenantId, storageOptions.Value.MediaBucket, ct);
        var sha256 = Muhaasib.Domain.Documents.DocumentFileValidator.ComputeSha256Hex(bytes);
        var result = await _mediator.Send(
            new Muhaasib.Application.Documents.ArchiveGeneratedDocument.ArchiveGeneratedDocumentCommand(
                Muhaasib.Domain.Documents.DocumentOwnerType.PaymentReceipt, id, bytes, sha256, $"{pr.ReceiptNumber}.pdf", "application/pdf")
            { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    private static async Task<byte[]> RenderCreditNotePdfAsync(
        Muhaasib.Application.Sales.CreditNotes.CreditNoteDetailDto cn,
        GstDocumentPdfRenderer renderer,
        IAppDbContext db,
        IObjectStorageService storage,
        Guid tenantId,
        string? mediaBucket,
        CancellationToken ct)
    {
        var branding = await ShopBrandingHelper.ResolveAsync(cn.BranchId, db, ct, storage, tenantId, mediaBucket);
        return renderer.RenderCreditNote(new CreditNotePdfDto(
            branding.ShopName, branding.Address, branding.Phone, branding.Email, branding.Gstin, branding.LogoBytes,
            cn.CreditNoteNumber, cn.CreditNoteDate, cn.OriginalInvoiceNumber, cn.IsNoBillReturn, cn.NoBillApprovalRequestId,
            cn.EvidenceNotes, cn.CustomerName, cn.CustomerGstin, cn.PlaceOfSupplyStateCode, cn.IsInterState, cn.Reason,
            cn.TotalTaxable, cn.TotalCgst, cn.TotalSgst, cn.TotalIgst, cn.GrandTotal,
            cn.Items.Select(i => new CreditNotePdfLineDto(
                i.ItemName, i.HsnSnapshot, i.GstRate, i.Qty, i.UnitPrice, i.Taxable, i.Cgst, i.Sgst, i.Igst, i.LineTotal, i.IsDamaged, i.Imei)).ToList()));
    }

    private static async Task<byte[]> RenderDeliveryChallanPdfAsync(
        Muhaasib.Application.Sales.DeliveryChallans.DeliveryChallanDetailDto dc,
        GstDocumentPdfRenderer renderer,
        IAppDbContext db,
        IObjectStorageService storage,
        Guid tenantId,
        string? mediaBucket,
        CancellationToken ct)
    {
        var branding = await ShopBrandingHelper.ResolveAsync(dc.BranchId, db, ct, storage, tenantId, mediaBucket);
        return renderer.RenderDeliveryChallan(new DeliveryChallanPdfDto(
            branding.ShopName, branding.Address, branding.Phone, branding.Email, branding.Gstin, branding.LogoBytes,
            dc.ChallanNumber, dc.ChallanDate, dc.ChallanType, dc.RecipientName, dc.RecipientGstin, dc.RecipientAddress,
            dc.PlaceOfSupplyStateCode, dc.VehicleNumber, dc.TransporterName, dc.Notes, dc.Status, dc.TotalQty, dc.DeclaredValue,
            dc.Items.Select(i => new DeliveryChallanPdfLineDto(i.ItemName, i.HsnSnapshot, i.Qty, i.UnitValue, i.LineTotal, i.Imei)).ToList()));
    }

    private static async Task<byte[]> RenderPaymentReceiptPdfAsync(
        Muhaasib.Application.Sales.PaymentReceipts.PaymentReceiptDto pr,
        GstDocumentPdfRenderer renderer,
        IAppDbContext db,
        IObjectStorageService storage,
        Guid tenantId,
        string? mediaBucket,
        CancellationToken ct)
    {
        var branding = await ShopBrandingHelper.ResolveAsync(pr.BranchId, db, ct, storage, tenantId, mediaBucket);
        return renderer.RenderPaymentReceipt(new PaymentReceiptPdfDto(
            branding.ShopName, branding.Address, branding.Phone, branding.Email, branding.Gstin, branding.LogoBytes,
            pr.ReceiptNumber, pr.ReceiptDate, pr.CustomerName, pr.InvoiceNumber, pr.PaymentMode, pr.Amount, pr.Notes));
    }
}
