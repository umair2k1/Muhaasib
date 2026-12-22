using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.FinanceOps;

public class Expense
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string Description { get; private set; } = default!;
    public decimal Amount { get; private set; }
    public string Category { get; private set; } = default!;
    public Guid? CategoryId { get; private set; }
    public string PaymentMode { get; private set; } = ExpensePaymentMode.Cash;
    public Guid? PaymentAccountId { get; private set; }
    public DateOnly ExpenseDate { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public Guid? ApprovalRequestId { get; private set; }

    private Expense() { }

    public static Expense Create(
        Guid tenantId,
        Guid? branchId,
        string description,
        decimal amount,
        string category,
        DateOnly expenseDate,
        string? notes,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        Guid? categoryId = null,
        string? paymentMode = ExpensePaymentMode.Cash,
        Guid? paymentAccountId = null,
        Guid? approvalRequestId = null)
    {
        if (string.IsNullOrWhiteSpace(description))
            throw new DomainValidationException("expense_description_required", "Description is required.");

        if (amount <= 0)
            throw new DomainValidationException("expense_invalid_amount", "Amount must be greater than zero.");

        if (string.IsNullOrWhiteSpace(category))
            throw new DomainValidationException("expense_category_required", "Category is required.");

        if (expenseDate == default)
            throw new DomainValidationException("expense_date_required", "Expense date is required.");

        if (categoryId == Guid.Empty)
            throw new DomainValidationException("invalid_expense_category", "Category ID cannot be empty.");

        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        if (approvalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Approval request ID cannot be empty.");

        var normalizedPaymentMode = ExpensePaymentMode.ValidateOrThrow(paymentMode);

        return new Expense
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            Description = description.Trim(),
            Amount = amount,
            Category = category.Trim(),
            CategoryId = categoryId,
            PaymentMode = normalizedPaymentMode,
            PaymentAccountId = paymentAccountId,
            ExpenseDate = expenseDate,
            Notes = notes,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            ApprovalRequestId = approvalRequestId
        };
    }

    public static Expense Rehydrate(
        Guid id, Guid tenantId, Guid? branchId, string description,
        decimal amount, string category, DateOnly expenseDate, string? notes,
        Guid createdBy, DateTimeOffset createdAt,
        string? deviceId = null, string? operationId = null,
        Guid? categoryId = null, string? paymentMode = ExpensePaymentMode.Cash,
        Guid? paymentAccountId = null, Guid? approvalRequestId = null)
    {
        if (categoryId == Guid.Empty)
            throw new DomainValidationException("invalid_expense_category", "Category ID cannot be empty.");

        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        if (approvalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Approval request ID cannot be empty.");

        var normalizedPaymentMode = ExpensePaymentMode.ValidateOrThrow(paymentMode ?? ExpensePaymentMode.Cash);

        return new Expense
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            Description = description,
            Amount = amount,
            Category = category,
            CategoryId = categoryId,
            PaymentMode = normalizedPaymentMode,
            PaymentAccountId = paymentAccountId,
            ExpenseDate = expenseDate,
            Notes = notes,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            ApprovalRequestId = approvalRequestId
        };
    }
}
