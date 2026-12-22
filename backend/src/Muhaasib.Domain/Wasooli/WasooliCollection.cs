using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Wasooli;

/// <summary>
/// Immutable record of a customer collection captured through wasooli (either worker-declared
/// or entered directly by an owner when cash is handed over physically).
/// Linked 1:1 to a <see cref="CustomerAccountPayment"/> row so the customer ledger is credited
/// while cash collections route through the worker cash-in-hand ledger instead of shop cash.
/// </summary>
public class WasooliCollection
{
    public const int MaxReferenceLength = 120;
    public const int MaxNotesLength = 500;
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CustomerAccountPaymentId { get; private set; }
    public Guid? AssignmentId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid WorkerUserId { get; private set; }
    public Guid EnteredByUserId { get; private set; }
    public string Source { get; private set; } = default!;
    public decimal Amount { get; private set; }
    public string PaymentMode { get; private set; } = default!;
    public DateOnly CollectionDate { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private WasooliCollection() { }

    public static WasooliCollection Create(
        Guid tenantId,
        Guid customerAccountPaymentId,
        Guid? assignmentId,
        Guid customerId,
        Guid branchId,
        Guid workerUserId,
        Guid enteredByUserId,
        string source,
        decimal amount,
        string paymentMode,
        DateOnly collectionDate,
        DateTimeOffset createdAt,
        string? reference = null,
        string? notes = null,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        return Build(
            Guid.NewGuid(),
            tenantId,
            customerAccountPaymentId,
            assignmentId,
            customerId,
            branchId,
            workerUserId,
            enteredByUserId,
            source,
            amount,
            paymentMode,
            collectionDate,
            createdAt,
            reference,
            notes,
            deviceId,
            operationId,
            idempotencyKey);
    }

    public static WasooliCollection Rehydrate(
        Guid id,
        Guid tenantId,
        Guid customerAccountPaymentId,
        Guid? assignmentId,
        Guid customerId,
        Guid branchId,
        Guid workerUserId,
        Guid enteredByUserId,
        string source,
        decimal amount,
        string paymentMode,
        DateOnly collectionDate,
        DateTimeOffset createdAt,
        string? reference = null,
        string? notes = null,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        return Build(
            id,
            tenantId,
            customerAccountPaymentId,
            assignmentId,
            customerId,
            branchId,
            workerUserId,
            enteredByUserId,
            source,
            decimal.Round(amount, 2) == amount
                ? amount
                : throw new DomainValidationException("invalid_payment_amount", "Collection amount must have at most 2 decimal places."),
            paymentMode,
            collectionDate,
            createdAt,
            reference,
            notes,
            deviceId,
            operationId,
            idempotencyKey);
    }

    public bool IsCash => string.Equals(PaymentMode, Sales.PaymentMode.Cash, StringComparison.OrdinalIgnoreCase);

    private static WasooliCollection Build(
        Guid id,
        Guid tenantId,
        Guid customerAccountPaymentId,
        Guid? assignmentId,
        Guid customerId,
        Guid branchId,
        Guid workerUserId,
        Guid enteredByUserId,
        string source,
        decimal amount,
        string paymentMode,
        DateOnly collectionDate,
        DateTimeOffset createdAt,
        string? reference,
        string? notes,
        string? deviceId,
        string? operationId,
        string? idempotencyKey)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (customerAccountPaymentId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_id", "Linked customer account payment ID is required.");
        if (assignmentId == Guid.Empty)
            throw new DomainValidationException("invalid_wasooli_assignment_id", "Assignment ID cannot be empty when supplied.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required.");
        if (workerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_worker_user_id", "Worker user ID is required.");
        if (enteredByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Entered-by user ID is required.");
        if (!WasooliCollectionSource.TryNormalize(source, out var canonicalSource))
            throw new DomainValidationException("invalid_wasooli_source", $"Unknown collection source '{source}'.");

        var roundedAmount = Money.Round2(amount);
        if (roundedAmount <= 0m || roundedAmount > MaxAmount)
            throw new DomainValidationException("invalid_payment_amount", "Collection amount must be positive and within numeric(18,2).");

        var normalizedMode = CustomerAccountPayment.ValidatePaymentMode(paymentMode);
        var normalizedReference = CustomerAccountPayment.NormalizeText(reference, MaxReferenceLength, "invalid_payment_reference", "Collection reference");
        var normalizedNotes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_wasooli_notes", "Collection notes");

        return new WasooliCollection
        {
            Id = id,
            TenantId = tenantId,
            CustomerAccountPaymentId = customerAccountPaymentId,
            AssignmentId = assignmentId,
            CustomerId = customerId,
            BranchId = branchId,
            WorkerUserId = workerUserId,
            EnteredByUserId = enteredByUserId,
            Source = canonicalSource,
            Amount = roundedAmount,
            PaymentMode = normalizedMode,
            CollectionDate = collectionDate,
            Reference = normalizedReference,
            Notes = normalizedNotes,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey),
            CreatedAt = createdAt
        };
    }
}
