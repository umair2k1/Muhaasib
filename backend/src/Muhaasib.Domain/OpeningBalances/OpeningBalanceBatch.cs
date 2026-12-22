using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.OpeningBalances;

/// <summary>
/// Tracks one manual or CSV/XLSX opening-balance import submission through staging, validation,
/// commit, or discard. Financial ledgers are only touched when <see cref="MarkPosted"/> commits a valid batch.
/// </summary>
public class OpeningBalanceBatch
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SessionId { get; private set; }
    public string BatchNumber { get; private set; } = default!;
    public string Category { get; private set; } = default!;
    public string SourceFormat { get; private set; } = default!;
    public string? FileName { get; private set; }
    public string Status { get; private set; } = OpeningBalanceBatchStatus.Staged;
    public DateOnly AsOfDate { get; private set; }
    public string PayloadHash { get; private set; } = default!;
    public int TotalRows { get; private set; }
    public int ValidRows { get; private set; }
    public int InvalidRows { get; private set; }
    public int DuplicateRows { get; private set; }
    public decimal TotalAmount { get; private set; }
    public Guid SubmittedByUserId { get; private set; }
    public string? SubmittedByDeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public Guid? PostedByUserId { get; private set; }
    public string? PostedByDeviceId { get; private set; }
    public DateTimeOffset? PostedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    public bool CanCommit => Status == OpeningBalanceBatchStatus.Staged && InvalidRows == 0 && DuplicateRows == 0;

    private OpeningBalanceBatch() { }

    public static OpeningBalanceBatch CreateStaged(
        Guid tenantId,
        Guid sessionId,
        string batchNumber,
        string category,
        string sourceFormat,
        string? fileName,
        DateOnly asOfDate,
        string payloadHash,
        int totalRows,
        int validRows,
        int invalidRows,
        int duplicateRows,
        decimal totalAmount,
        Guid submittedByUserId,
        string? submittedByDeviceId,
        string? operationId,
        DateTimeOffset now)
    {
        return Build(
            Guid.NewGuid(),
            tenantId,
            sessionId,
            batchNumber,
            category,
            sourceFormat,
            fileName,
            OpeningBalanceBatchStatus.Staged,
            asOfDate,
            payloadHash,
            totalRows,
            validRows,
            invalidRows,
            duplicateRows,
            totalAmount,
            submittedByUserId,
            submittedByDeviceId,
            operationId,
            postedByUserId: null,
            postedByDeviceId: null,
            postedAt: null,
            now,
            now);
    }

    public static OpeningBalanceBatch Rehydrate(
        Guid id,
        Guid tenantId,
        Guid sessionId,
        string batchNumber,
        string category,
        string sourceFormat,
        string? fileName,
        string status,
        DateOnly asOfDate,
        string payloadHash,
        int totalRows,
        int validRows,
        int invalidRows,
        int duplicateRows,
        decimal totalAmount,
        Guid submittedByUserId,
        string? submittedByDeviceId,
        string? operationId,
        Guid? postedByUserId,
        string? postedByDeviceId,
        DateTimeOffset? postedAt,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        return Build(
            id, tenantId, sessionId, batchNumber, category, sourceFormat, fileName,
            status, asOfDate, payloadHash, totalRows, validRows, invalidRows, duplicateRows,
            totalAmount, submittedByUserId, submittedByDeviceId, operationId,
            postedByUserId, postedByDeviceId, postedAt, createdAt, updatedAt);
    }

    public void MarkPosted(Guid postedByUserId, string? postedByDeviceId, decimal postedTotalAmount, DateTimeOffset now)
    {
        if (Status == OpeningBalanceBatchStatus.Posted)
            return; // idempotent guard
        if (Status != OpeningBalanceBatchStatus.Staged)
            throw new DomainValidationException("opening_balance_batch_not_staged", $"Cannot commit batch in status '{Status}'.");
        if (InvalidRows > 0 || DuplicateRows > 0)
            throw new DomainValidationException("opening_balance_batch_has_errors", "Resolve validation errors and duplicates before committing this batch.");
        if (postedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Posted-by user ID is required.");

        Status = OpeningBalanceBatchStatus.Posted;
        TotalAmount = Money.Round2(postedTotalAmount);
        PostedByUserId = postedByUserId;
        PostedByDeviceId = AttributionNormalizer.Normalize(postedByDeviceId);
        PostedAt = now;
        UpdatedAt = now;
    }

    public void Discard(DateTimeOffset now)
    {
        if (Status == OpeningBalanceBatchStatus.Posted)
            throw new DomainValidationException("opening_balance_batch_already_posted", "Posted opening-balance batches cannot be discarded.");
        if (Status == OpeningBalanceBatchStatus.Discarded)
            return;

        Status = OpeningBalanceBatchStatus.Discarded;
        UpdatedAt = now;
    }

    private static OpeningBalanceBatch Build(
        Guid id,
        Guid tenantId,
        Guid sessionId,
        string batchNumber,
        string category,
        string sourceFormat,
        string? fileName,
        string status,
        DateOnly asOfDate,
        string payloadHash,
        int totalRows,
        int validRows,
        int invalidRows,
        int duplicateRows,
        decimal totalAmount,
        Guid submittedByUserId,
        string? submittedByDeviceId,
        string? operationId,
        Guid? postedByUserId,
        string? postedByDeviceId,
        DateTimeOffset? postedAt,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_opening_balance_batch", "Batch ID is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (sessionId == Guid.Empty)
            throw new DomainValidationException("invalid_opening_balance_session", "Session ID is required.");
        if (submittedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Submitted-by user ID is required.");
        if (asOfDate == default)
            throw new DomainValidationException("invalid_opening_balance_date", "As-of date is required.");
        if (totalRows < 0 || validRows < 0 || invalidRows < 0 || duplicateRows < 0)
            throw new DomainValidationException("invalid_opening_balance_batch", "Batch row counts cannot be negative.");
        if (totalAmount < 0m || totalAmount > OpeningBalanceLimits.MaxAmount || decimal.Round(totalAmount, 2) != totalAmount)
            throw new DomainValidationException("invalid_opening_balance_amount", "Batch total amount must be non-negative with at most 2 decimal places.");

        var canonicalCategory = OpeningBalanceCategory.NormalizeOrThrow(category);
        var canonicalFormat = OpeningBalanceSourceFormat.NormalizeOrThrow(sourceFormat);
        if (!OpeningBalanceBatchStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_opening_balance_batch", $"Invalid batch status '{status}'.");
        if (string.IsNullOrWhiteSpace(batchNumber) || batchNumber.Length > OpeningBalanceLimits.MaxBatchNumberLength)
            throw new DomainValidationException("invalid_opening_balance_batch", "Batch number is required.");
        if (string.IsNullOrWhiteSpace(payloadHash) || payloadHash.Length > OpeningBalanceLimits.MaxPayloadHashLength)
            throw new DomainValidationException("invalid_opening_balance_batch", "Payload hash is required.");

        return new OpeningBalanceBatch
        {
            Id = id,
            TenantId = tenantId,
            SessionId = sessionId,
            BatchNumber = batchNumber.Trim(),
            Category = canonicalCategory,
            SourceFormat = canonicalFormat,
            FileName = OpeningBalanceText.NormalizeOptional(fileName, OpeningBalanceLimits.MaxFileNameLength, "invalid_opening_balance_file", "File name"),
            Status = canonicalStatus,
            AsOfDate = asOfDate,
            PayloadHash = payloadHash.Trim().ToLowerInvariant(),
            TotalRows = totalRows,
            ValidRows = validRows,
            InvalidRows = invalidRows,
            DuplicateRows = duplicateRows,
            TotalAmount = Money.Round2(totalAmount),
            SubmittedByUserId = submittedByUserId,
            SubmittedByDeviceId = AttributionNormalizer.Normalize(submittedByDeviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            PostedByUserId = postedByUserId,
            PostedByDeviceId = AttributionNormalizer.Normalize(postedByDeviceId),
            PostedAt = postedAt,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt
        };
    }
}
