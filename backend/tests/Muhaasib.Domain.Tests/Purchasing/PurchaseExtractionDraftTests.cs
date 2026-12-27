using FluentAssertions;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Domain.Tests.Purchasing;

public class PurchaseExtractionDraftTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DocumentOwnerType_And_Kind_Support_Extraction_Source()
    {
        DocumentOwnerType.TryNormalize("purchase_extraction_draft", out var owner).Should().BeTrue();
        owner.Should().Be(DocumentOwnerType.PurchaseExtractionDraft);

        DocumentKind.TryNormalize("purchase_extraction_source", out var kind).Should().BeTrue();
        kind.Should().Be(DocumentKind.PurchaseExtractionSource);

        DocumentKind.IsValidForOwner(owner, kind).Should().BeTrue();
        DocumentKind.DefaultForOwner(owner).Should().Be(kind);
        DocumentKind.IsValidForOwner(DocumentOwnerType.Purchase, kind).Should().BeFalse();
    }

    [Fact]
    public void Create_Rejects_Cloud_Extraction_And_Missing_Source_Attachment()
    {
        var actCloud = () => PurchaseExtractionDraft.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            PurchaseExtractionSource.OnDeviceOcr, "cloud-ocr", "1.0",
            onDeviceProcessed: false,
            "{}", null, "INV-1", "Acme", new DateOnly(2026, 12, 26),
            lineCount: 1, uncertainLineCount: 0, unmatchedLineCount: 0,
            Guid.NewGuid(), "dev-1", "op-1", Now);
        actCloud.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_must_be_on_device");

        var actBadSource = () => PurchaseExtractionDraft.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "CLOUD_API", "mlkit", "1.0",
            onDeviceProcessed: true,
            "{}", null, "INV-1", "Acme", new DateOnly(2026, 12, 26),
            lineCount: 1, uncertainLineCount: 0, unmatchedLineCount: 0,
            Guid.NewGuid(), "dev-1", "op-1", Now);
        actBadSource.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_invalid_source");

        var actNoAttachment = () => PurchaseExtractionDraft.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.Empty,
            PurchaseExtractionSource.OnDeviceOcr, "mlkit-text-recognition-latin", "16.0.1",
            onDeviceProcessed: true,
            "{}", null, "INV-1", "Acme", new DateOnly(2026, 12, 26),
            lineCount: 1, uncertainLineCount: 0, unmatchedLineCount: 0,
            Guid.NewGuid(), "dev-1", "op-1", Now);
        actNoAttachment.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_source_attachment_required");
    }

    [Fact]
    public void StateMachine_Enforces_Review_And_Explicit_Human_Confirmation()
    {
        var draft = CreatePendingDraft();

        // Cannot confirm directly from DRAFT_PENDING_REVIEW even with humanConfirmed=true
        var actSkipReview = () => draft.EnsureReadyToConfirm(humanConfirmed: true, confirmedLineCount: 1, confirmedTotalAmount: 118m);
        actSkipReview.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_review_required");

        // Review resolves uncertainty and locks authoritative total
        draft.ApplyReview(
            reviewedPayloadJson: "{\"lines\":[{\"qty\":1}]}",
            supplierInvoiceNo: "INV-100",
            supplierName: "Acme Corp",
            purchaseDate: new DateOnly(2026, 12, 26),
            lineCount: 1,
            computedTotalAmount: 118.00m,
            reviewedByUserId: Guid.NewGuid(),
            reviewedByDeviceId: "dev-1",
            reviewedAt: Now.AddMinutes(1));

        draft.Status.Should().Be(PurchaseExtractionDraftStatus.ReviewedAwaitingConfirmation);
        draft.AllUncertainLinesResolved.Should().BeTrue();
        draft.UncertainLineCount.Should().Be(0);
        draft.UnmatchedLineCount.Should().Be(0);

        // Cannot confirm with humanConfirmed=false
        var actNoConfirm = () => draft.EnsureReadyToConfirm(humanConfirmed: false, confirmedLineCount: 1, confirmedTotalAmount: 118.00m);
        actNoConfirm.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_human_confirmation_required");

        // Cannot confirm with mismatched line count or total
        var actBadCount = () => draft.EnsureReadyToConfirm(humanConfirmed: true, confirmedLineCount: 2, confirmedTotalAmount: 118.00m);
        actBadCount.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_confirmation_mismatch");

        var actBadTotal = () => draft.EnsureReadyToConfirm(humanConfirmed: true, confirmedLineCount: 1, confirmedTotalAmount: 117.99m);
        actBadTotal.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_confirmation_mismatch");

        // Valid confirmation transitions to terminal CONFIRMED_POSTED
        var invoiceId = Guid.NewGuid();
        draft.ConfirmAndPost(
            humanConfirmed: true,
            confirmedLineCount: 1,
            confirmedTotalAmount: 118.00m,
            postedPurchaseInvoiceId: invoiceId,
            confirmedByUserId: Guid.NewGuid(),
            confirmedByDeviceId: "dev-1",
            confirmedAt: Now.AddMinutes(2));

        draft.Status.Should().Be(PurchaseExtractionDraftStatus.ConfirmedPosted);
        draft.PostedPurchaseInvoiceId.Should().Be(invoiceId);

        // Cannot re-review, re-confirm, or reject after posting
        var actReConfirm = () => draft.EnsureReadyToConfirm(true, 1, 118.00m);
        actReConfirm.Should().Throw<DomainException>()
            .Which.Code.Should().Be("extraction_draft_already_posted");

        var actRejectPosted = () => draft.Reject(Guid.NewGuid(), "dev-1", Now.AddMinutes(3), "mistake");
        actRejectPosted.Should().Throw<DomainException>()
            .Which.Code.Should().Be("extraction_draft_already_posted");
    }

    [Fact]
    public void Rejected_Draft_Cannot_Be_Reviewed_Or_Confirmed()
    {
        var draft = CreatePendingDraft();
        draft.Reject(Guid.NewGuid(), "dev-1", Now.AddMinutes(1), "Unreadable scan");

        draft.Status.Should().Be(PurchaseExtractionDraftStatus.Rejected);
        draft.RejectionReason.Should().Be("Unreadable scan");

        var actReview = () => draft.ApplyReview("{}", "INV-1", "Acme", new DateOnly(2026, 12, 26), 1, 100m, Guid.NewGuid(), "dev-1", Now.AddMinutes(2));
        actReview.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_draft_rejected");

        var actConfirm = () => draft.EnsureReadyToConfirm(true, 1, 100m);
        actConfirm.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("extraction_draft_rejected");
    }

    [Fact]
    public void PurchaseInvoice_Create_Requires_Both_Extraction_Draft_And_Source_Attachment_Or_Neither()
    {
        var spec = new[] { new PurchaseInvoiceLineSpec(Guid.NewGuid(), null, 1m, 100m) };

        var actOnlyDraft = () => PurchaseInvoice.Create(
            Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 26), Guid.NewGuid(), spec,
            sourceExtractionDraftId: Guid.NewGuid(), sourceAttachmentId: null);
        actOnlyDraft.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_extraction_source_link");

        var actOnlyAttachment = () => PurchaseInvoice.Create(
            Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 26), Guid.NewGuid(), spec,
            sourceExtractionDraftId: null, sourceAttachmentId: Guid.NewGuid());
        actOnlyAttachment.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_extraction_source_link");

        var draftId = Guid.NewGuid();
        var attachmentId = Guid.NewGuid();
        var valid = PurchaseInvoice.Create(
            Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 26), Guid.NewGuid(), spec,
            sourceExtractionDraftId: draftId, sourceAttachmentId: attachmentId);
        valid.SourceExtractionDraftId.Should().Be(draftId);
        valid.SourceAttachmentId.Should().Be(attachmentId);
    }

    private static PurchaseExtractionDraft CreatePendingDraft() =>
        PurchaseExtractionDraft.Create(
            id: Guid.NewGuid(),
            tenantId: Guid.NewGuid(),
            branchId: Guid.NewGuid(),
            sourceAttachmentId: Guid.NewGuid(),
            extractionSource: PurchaseExtractionSource.OnDeviceOcr,
            extractionEngine: "mlkit-text-recognition-latin",
            extractionEngineVersion: "16.0.1",
            onDeviceProcessed: true,
            extractedPayloadJson: "{\"lines\":[]}",
            rawOcrText: "Sample OCR text",
            supplierInvoiceNo: "INV-100",
            supplierName: "Acme Corp",
            purchaseDate: new DateOnly(2026, 12, 26),
            lineCount: 1,
            uncertainLineCount: 1,
            unmatchedLineCount: 0,
            createdByUserId: Guid.NewGuid(),
            createdByDeviceId: "dev-1",
            operationId: "op-1",
            createdAt: Now);
}
