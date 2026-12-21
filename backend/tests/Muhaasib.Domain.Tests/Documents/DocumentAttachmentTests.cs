using FluentAssertions;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Documents;

public class DocumentAttachmentTests
{
    private static readonly byte[] ValidPdf = "%PDF-1.7\n1 0 obj\n<<>>\nendobj\n"u8.ToArray();
    private static readonly byte[] ValidPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static readonly byte[] ValidJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    private static readonly byte[] ValidWebp = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];

    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FileValidator_Accepts_Valid_Magic_Bytes_And_Computes_Sha256()
    {
        var pdfHash = DocumentFileValidator.ValidateAndComputeSha256(ValidPdf, "application/pdf");
        var pngHash = DocumentFileValidator.ValidateAndComputeSha256(ValidPng, "image/png");
        var jpegHash = DocumentFileValidator.ValidateAndComputeSha256(ValidJpeg, "image/jpeg");
        var webpHash = DocumentFileValidator.ValidateAndComputeSha256(ValidWebp, "image/webp");

        pdfHash.Should().HaveLength(64);
        pngHash.Should().HaveLength(64);
        jpegHash.Should().HaveLength(64);
        webpHash.Should().HaveLength(64);
    }

    [Fact]
    public void FileValidator_Rejects_Empty_Oversize_WrongMime_And_MagicMismatch()
    {
        var actEmpty = () => DocumentFileValidator.ValidateAndComputeSha256([], "application/pdf");
        actEmpty.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_empty");

        var oversize = new byte[1025];
        ValidPdf.CopyTo(oversize, 0);
        var actOversize = () => DocumentFileValidator.ValidateAndComputeSha256(oversize, "application/pdf", maxSizeBytes: 1024);
        actOversize.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_too_large");

        var actWrongMime = () => DocumentFileValidator.ValidateAndComputeSha256(ValidPdf, "text/html");
        actWrongMime.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_invalid_type");

        var actSpoofedPdf = () => DocumentFileValidator.ValidateAndComputeSha256("<html>evil</html>"u8.ToArray(), "application/pdf");
        actSpoofedPdf.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_magic_bytes_mismatch");

        var actSpoofedPng = () => DocumentFileValidator.ValidateAndComputeSha256(ValidJpeg, "image/png");
        actSpoofedPng.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_magic_bytes_mismatch");
    }

    [Theory]
    [InlineData("../../etc/passwd.pdf", "application/pdf", "passwd.pdf")]
    [InlineData("C:\\temp\\inv:001*.jpg", "image/jpeg", "inv001.jpg")]
    [InlineData(". foo .", "application/pdf", "foo")]
    [InlineData("", "image/png", "document.png")]
    [InlineData("   ", "image/webp", "document.webp")]
    [InlineData("...", "application/pdf", "document.pdf")]
    public void SanitizeFileName_Strips_Paths_And_Unsafe_Characters_Idempotently(string raw, string mime, string expected)
    {
        var once = DocumentFileValidator.SanitizeFileName(raw, mime);
        once.Should().Be(expected);
        DocumentFileValidator.SanitizeFileName(once, mime).Should().Be(once);
    }

    [Fact]
    public void SanitizeFileName_Does_Not_Split_Surrogate_Pair_On_Truncation()
    {
        var raw = new string('a', 195) + "😀.pdf";
        var sanitized = DocumentFileValidator.SanitizeFileName(raw, "application/pdf");
        sanitized.Length.Should().BeLessOrEqualTo(DocumentAttachment.MaxFileNameLength);
        sanitized.EndsWith(".pdf", StringComparison.Ordinal).Should().BeTrue();
        char.IsHighSurrogate(sanitized[^5]).Should().BeFalse("truncation must not leave a lone high surrogate");
        DocumentFileValidator.SanitizeFileName(sanitized, "application/pdf").Should().Be(sanitized);
    }

    [Fact]
    public void DocumentAttachment_Create_Enforces_Invariants()
    {
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var plainHash = DocumentFileValidator.ComputeSha256Hex(ValidPdf);
        var storageHash = DocumentFileValidator.ComputeSha256Hex("encrypted-envelope"u8.ToArray());

        var attachment = DocumentAttachment.Create(
            id, tenantId, branchId,
            "purchase", ownerId, "purchase_invoice",
            "../../supplier/bill-01.pdf", "APPLICATION/PDF", ValidPdf.Length,
            plainHash, "muhaasib-documents", $"tenants/{tenantId}/purchase/{ownerId}/{id}.enc.json",
            storageHash, isEncrypted: true, encryptionKeyVersion: 1, encryptionEnvelopeVersion: "1.0",
            uploadedByUserId: userId, uploadedByDeviceId: "  dev-01  ", operationId: "  op-01  ", uploadedAt: Now);

        attachment.OwnerType.Should().Be(DocumentOwnerType.Purchase);
        attachment.DocumentKind.Should().Be(DocumentKind.PurchaseInvoice);
        attachment.OriginalFileName.Should().Be("bill-01.pdf");
        attachment.ContentType.Should().Be("application/pdf");
        attachment.UploadedByDeviceId.Should().Be("dev-01");
        attachment.OperationId.Should().Be("op-01");
        attachment.Status.Should().Be(DocumentAttachmentStatus.Active);

        // Mismatched owner/kind rejected
        var actBadKind = () => DocumentAttachment.Create(
            Guid.NewGuid(), tenantId, branchId,
            DocumentOwnerType.Purchase, ownerId, DocumentKind.ExpenseReceipt,
            "bill.pdf", "application/pdf", ValidPdf.Length, plainHash,
            "muhaasib-documents", "key", storageHash, true, 1, "1.0",
            userId, null, null, Now);
        actBadKind.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_invalid_kind");

        // Incomplete encryption tuple rejected
        var actBadEnc = () => DocumentAttachment.Create(
            Guid.NewGuid(), tenantId, branchId,
            DocumentOwnerType.Purchase, ownerId, DocumentKind.PurchaseInvoice,
            "bill.pdf", "application/pdf", ValidPdf.Length, plainHash,
            "muhaasib-documents", "key", storageHash, true, null, "1.0",
            userId, null, null, Now);
        actBadEnc.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_attachment_record");

        // Unencrypted with key version rejected
        var actUnencWithKey = () => DocumentAttachment.Create(
            Guid.NewGuid(), tenantId, branchId,
            DocumentOwnerType.Purchase, ownerId, DocumentKind.PurchaseInvoice,
            "bill.pdf", "application/pdf", ValidPdf.Length, plainHash,
            "muhaasib-documents", "key", storageHash, false, 1, null,
            userId, null, null, Now);
        actUnencWithKey.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_attachment_record");
    }

    [Fact]
    public void DocumentAttachment_MarkRemoved_Is_OneWay_And_Audited()
    {
        var attachment = DocumentAttachment.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            DocumentOwnerType.Expense, Guid.NewGuid(), DocumentKind.ExpenseReceipt,
            "receipt.png", "image/png", ValidPng.Length,
            DocumentFileValidator.ComputeSha256Hex(ValidPng),
            "muhaasib-documents", "tenants/t/expense/o/a.enc.json",
            DocumentFileValidator.ComputeSha256Hex(ValidPng),
            true, 1, "1.0", Guid.NewGuid(), "dev-1", "op-1", Now);

        var actBlankReason = () => attachment.MarkRemoved(Guid.NewGuid(), "dev-2", Now.AddMinutes(5), "  ");
        actBlankReason.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_removal_reason_required");

        var actSelfReplace = () => attachment.MarkRemoved(Guid.NewGuid(), "dev-2", Now.AddMinutes(5), "mistake", attachment.Id);
        actSelfReplace.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_attachment_record");

        var removerId = Guid.NewGuid();
        var replacementId = Guid.NewGuid();
        attachment.MarkRemoved(removerId, "dev-2", Now.AddMinutes(5), "Blurry scan replaced", replacementId);

        attachment.Status.Should().Be(DocumentAttachmentStatus.Removed);
        attachment.RemovedByUserId.Should().Be(removerId);
        attachment.RemovedByDeviceId.Should().Be("dev-2");
        attachment.RemovalReason.Should().Be("Blurry scan replaced");
        attachment.ReplacedByAttachmentId.Should().Be(replacementId);

        var actSecond = () => attachment.MarkRemoved(removerId, "dev-2", Now.AddMinutes(6), "Again");
        actSecond.Should().Throw<DomainValidationException>().Which.Code.Should().Be("attachment_already_removed");
    }

    [Fact]
    public void DocumentAttachment_Rehydrate_Enforces_Removal_Evidence_Consistency()
    {
        var hash = DocumentFileValidator.ComputeSha256Hex(ValidPdf);
        var actActiveWithRemoval = () => DocumentAttachment.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null,
            DocumentOwnerType.Report, Guid.NewGuid(), DocumentKind.ReportArchive,
            "report.pdf", "application/pdf", ValidPdf.Length, hash,
            "muhaasib-documents", "k", hash, false, null, null,
            Guid.NewGuid(), null, null, Now,
            DocumentAttachmentStatus.Active, Guid.NewGuid(), null, Now, "bad", null);
        actActiveWithRemoval.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_attachment_record");

        var actRemovedMissingReason = () => DocumentAttachment.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null,
            DocumentOwnerType.Report, Guid.NewGuid(), DocumentKind.ReportArchive,
            "report.pdf", "application/pdf", ValidPdf.Length, hash,
            "muhaasib-documents", "k", hash, false, null, null,
            Guid.NewGuid(), null, null, Now,
            DocumentAttachmentStatus.Removed, Guid.NewGuid(), null, Now, null, null);
        actRemovedMissingReason.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_attachment_record");
    }
}
