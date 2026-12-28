using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

public class Sale
{
    private readonly List<SaleItem> _items = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string InvoiceNumber { get; private set; } = default!;
    public string InvoiceType { get; private set; } = default!;
    public DateTimeOffset SaleDate { get; private set; }
    public Guid? CustomerId { get; private set; }
    public string? CustomerName { get; private set; }
    public string? CustomerGstin { get; private set; }
    public decimal TotalTaxable { get; private set; }
    public decimal TotalCgst { get; private set; }
    public decimal TotalSgst { get; private set; }
    public decimal TotalIgst { get; private set; }
    public string? PlaceOfSupplyStateCode { get; private set; }
    public decimal GrandTotal { get; private set; }
    public decimal Discount { get; private set; }
    public decimal AmountPaid { get; private set; }
    public decimal ExchangeCreditApplied { get; private set; }
    public string Status { get; private set; } = default!;
    public string? PaymentMode { get; private set; }
    public string? GiftDetailsJson { get; private set; }
    public string? Description { get; private set; }
    public string? Irn { get; private set; }
    public string? IrnAckNo { get; private set; }
    public string? IrnQrData { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? ConvertedFromEstimateId { get; private set; }
    public Guid? LinkedTaxInvoiceId { get; private set; }
    public string? OriginalInvoiceNumber { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public Guid? BelowMspApprovalRequestId { get; private set; }
    public Guid? ExcessDiscountApprovalRequestId { get; private set; }
    public Guid? CreditLimitApprovalRequestId { get; private set; }
    public decimal SavingsBenefitDiscountAmount { get; private set; }
    public decimal SavingsBenefitPercent { get; private set; }
    public Guid? SavingsStackOverrideApprovalRequestId { get; private set; }
    public DateOnly? DueDate { get; private set; }

    public IReadOnlyList<SaleItem> Items => _items.AsReadOnly();

    private Sale() { }

    private static Sale CreateInternal(
        Guid tenantId,
        Guid branchId,
        string invoiceNumber,
        string invoiceType,
        DateTimeOffset saleDate,
        Guid? customerId,
        string? customerName,
        string? customerGstin,
        decimal totalTaxable,
        decimal totalCgst,
        decimal totalSgst,
        decimal grandTotal,
        decimal discount,
        decimal amountPaid,
        string? paymentMode,
        string? giftDetailsJson,
        string? description,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        decimal totalIgst = 0m,
        string? placeOfSupplyStateCode = null)
    {
        if (totalTaxable < 0m || totalCgst < 0m || totalSgst < 0m || totalIgst < 0m || grandTotal < 0m || discount < 0m || amountPaid < 0m)
        {
            throw new DomainValidationException("invalid_sale_amount", "Sale monetary amounts cannot be negative.");
        }

        if (amountPaid > grandTotal)
        {
            throw new DomainValidationException("payment_exceeds_balance", "Initial amount paid cannot exceed grand total.");
        }

        if (paymentMode != null && !Sales.PaymentMode.All.Contains(paymentMode))
        {
            throw new DomainValidationException("invalid_payment_mode", $"Unknown payment mode '{paymentMode}'.");
        }

        return new Sale
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            InvoiceNumber = invoiceNumber,
            InvoiceType = invoiceType,
            SaleDate = saleDate,
            CustomerId = customerId,
            CustomerName = customerName,
            CustomerGstin = customerGstin,
            TotalTaxable = totalTaxable,
            TotalCgst = totalCgst,
            TotalSgst = totalSgst,
            TotalIgst = totalIgst,
            PlaceOfSupplyStateCode = placeOfSupplyStateCode,
            GrandTotal = grandTotal,
            Discount = discount,
            AmountPaid = amountPaid,
            Status = SaleStatus.Active,
            PaymentMode = paymentMode,
            GiftDetailsJson = giftDetailsJson,
            Description = description,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static Sale Rehydrate(
        Guid id, Guid tenantId, Guid branchId, string invoiceNumber, string invoiceType,
        DateTimeOffset saleDate, Guid? customerId, string? customerName, string? customerGstin,
        decimal totalTaxable, decimal totalCgst, decimal totalSgst, decimal grandTotal,
        decimal discount, decimal amountPaid, string status, string? paymentMode,
        string? giftDetailsJson, string? description,
        string? irn, string? irnAckNo, string? irnQrData,
        Guid createdBy, DateTimeOffset createdAt, Guid? convertedFromEstimateId, Guid? linkedTaxInvoiceId,
        string? originalInvoiceNumber = null, string? deviceId = null, string? operationId = null,
        decimal exchangeCreditApplied = 0m,
        DateOnly? dueDate = null,
        decimal savingsBenefitDiscountAmount = 0m,
        decimal savingsBenefitPercent = 0m,
        Guid? savingsStackOverrideApprovalRequestId = null,
        decimal totalIgst = 0m,
        string? placeOfSupplyStateCode = null)
    {
        return new Sale
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            InvoiceNumber = invoiceNumber,
            InvoiceType = invoiceType,
            SaleDate = saleDate,
            CustomerId = customerId,
            CustomerName = customerName,
            CustomerGstin = customerGstin,
            TotalTaxable = totalTaxable,
            TotalCgst = totalCgst,
            TotalSgst = totalSgst,
            TotalIgst = totalIgst,
            PlaceOfSupplyStateCode = placeOfSupplyStateCode,
            GrandTotal = grandTotal,
            Discount = discount,
            AmountPaid = amountPaid,
            ExchangeCreditApplied = exchangeCreditApplied,
            Status = status,
            PaymentMode = paymentMode,
            GiftDetailsJson = giftDetailsJson,
            Description = description,
            Irn = irn,
            IrnAckNo = irnAckNo,
            IrnQrData = irnQrData,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            ConvertedFromEstimateId = convertedFromEstimateId,
            LinkedTaxInvoiceId = linkedTaxInvoiceId,
            OriginalInvoiceNumber = originalInvoiceNumber,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            DueDate = dueDate,
            SavingsBenefitDiscountAmount = savingsBenefitDiscountAmount,
            SavingsBenefitPercent = savingsBenefitPercent,
            SavingsStackOverrideApprovalRequestId = savingsStackOverrideApprovalRequestId
        };
    }

    public void SetOriginalInvoiceNumber(string? originalInvoiceNumber) => OriginalInvoiceNumber = originalInvoiceNumber;

    public void AttachPricingApprovals(Guid? belowMspApprovalRequestId, Guid? excessDiscountApprovalRequestId)
    {
        BelowMspApprovalRequestId = belowMspApprovalRequestId;
        ExcessDiscountApprovalRequestId = excessDiscountApprovalRequestId;
    }

    public void AttachCreditLimitApproval(Guid? creditLimitApprovalRequestId)
    {
        CreditLimitApprovalRequestId = creditLimitApprovalRequestId;
    }

    public void AttachSavingsBenefit(
        decimal benefitDiscountAmount,
        decimal benefitPercent,
        Guid? stackOverrideApprovalRequestId = null)
    {
        if (benefitDiscountAmount < 0m)
            throw new DomainValidationException("invalid_savings_amount", "Savings benefit discount cannot be negative.");
        if (benefitPercent < 0m || benefitPercent > 100m)
            throw new DomainValidationException("invalid_savings_discount_percent", "Savings benefit percent must be between 0 and 100.");

        SavingsBenefitDiscountAmount = benefitDiscountAmount;
        SavingsBenefitPercent = benefitPercent;
        SavingsStackOverrideApprovalRequestId = stackOverrideApprovalRequestId;
    }

    public void SetDueDate(DateOnly? dueDate)
    {
        if (dueDate is null)
        {
            DueDate = null;
            return;
        }

        if (InvoiceType != Muhaasib.Domain.Sales.InvoiceType.TaxInvoice
            && InvoiceType != Muhaasib.Domain.Sales.InvoiceType.BillOfSupply)
        {
            throw new DomainValidationException(
                "due_date_requires_tax_invoice",
                "Due dates can only be set on tax invoices or bills of supply.");
        }

        if (Status != SaleStatus.Active)
        {
            throw new DomainValidationException(
                "sale_not_active",
                $"Cannot set due date on sale with status '{Status}'.");
        }

        if (CustomerId is null)
        {
            throw new DomainValidationException(
                "due_date_requires_customer",
                "Due dates can only be set on customer credit (udhaar) sales.");
        }

        var remaining = GrandTotal - AmountPaid - ExchangeCreditApplied;
        if (remaining <= 0m)
        {
            throw new DomainValidationException(
                "due_date_requires_unpaid_balance",
                "Due dates can only be set on sales with an outstanding balance.");
        }

        DueDate = dueDate;
    }

    public static Sale CreateTaxInvoice(
        Guid tenantId,
        Guid branchId,
        string invoiceNumber,
        DateTimeOffset saleDate,
        Guid? customerId,
        string? customerName,
        string? customerGstin,
        decimal totalTaxable,
        decimal totalCgst,
        decimal totalSgst,
        decimal grandTotal,
        decimal discount,
        decimal amountPaid,
        string? paymentMode,
        string? giftDetailsJson,
        string? description,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        decimal totalIgst = 0m,
        string? placeOfSupplyStateCode = null)
    {
        return CreateInternal(
            tenantId, branchId, invoiceNumber, Sales.InvoiceType.TaxInvoice, saleDate,
            customerId, customerName, customerGstin, totalTaxable, totalCgst, totalSgst,
            grandTotal, discount, amountPaid, paymentMode, giftDetailsJson, description, createdBy, createdAt, deviceId, operationId,
            totalIgst, placeOfSupplyStateCode);
    }

    public static Sale CreateBillOfSupply(
        Guid tenantId,
        Guid branchId,
        string invoiceNumber,
        DateTimeOffset saleDate,
        Guid? customerId,
        string? customerName,
        string? customerGstin,
        decimal totalTaxable,
        decimal grandTotal,
        decimal discount,
        decimal amountPaid,
        string? paymentMode,
        string? giftDetailsJson,
        string? description,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        string? placeOfSupplyStateCode = null)
    {
        return CreateInternal(
            tenantId, branchId, invoiceNumber, Sales.InvoiceType.BillOfSupply, saleDate,
            customerId, customerName, customerGstin, totalTaxable, 0m, 0m,
            grandTotal, discount, amountPaid, paymentMode, giftDetailsJson, description, createdBy, createdAt, deviceId, operationId,
            0m, placeOfSupplyStateCode);
    }

    public static Sale CreateCashMemo(
        Guid tenantId,
        Guid branchId,
        string invoiceNumber,
        DateTimeOffset saleDate,
        Guid? customerId,
        string? customerName,
        string? customerGstin,
        decimal totalTaxable,
        decimal totalCgst,
        decimal totalSgst,
        decimal grandTotal,
        decimal discount,
        decimal amountPaid,
        string? paymentMode,
        string? giftDetailsJson,
        string? description,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        decimal totalIgst = 0m,
        string? placeOfSupplyStateCode = null)
    {
        return CreateInternal(
            tenantId, branchId, invoiceNumber, Sales.InvoiceType.CashMemo, saleDate,
            customerId, customerName, customerGstin, totalTaxable, totalCgst, totalSgst,
            grandTotal, discount, amountPaid, paymentMode, giftDetailsJson, description, createdBy, createdAt, deviceId, operationId,
            totalIgst, placeOfSupplyStateCode);
    }

    public static Sale CreateEstimate(
        Guid tenantId,
        Guid branchId,
        string invoiceNumber,
        DateTimeOffset saleDate,
        Guid? customerId,
        string? customerName,
        string? customerGstin,
        decimal totalTaxable,
        decimal totalCgst,
        decimal totalSgst,
        decimal grandTotal,
        decimal discount,
        decimal amountPaid,
        string? paymentMode,
        string? giftDetailsJson,
        string? description,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        decimal totalIgst = 0m,
        string? placeOfSupplyStateCode = null)
    {
        return CreateInternal(
            tenantId, branchId, invoiceNumber, Sales.InvoiceType.Estimate, saleDate,
            customerId, customerName, customerGstin, totalTaxable, totalCgst, totalSgst,
            grandTotal, discount, amountPaid, paymentMode, giftDetailsJson, description, createdBy, createdAt, deviceId, operationId,
            totalIgst, placeOfSupplyStateCode);
    }

    public static Sale CreateQuotation(
        Guid tenantId,
        Guid branchId,
        string invoiceNumber,
        DateTimeOffset saleDate,
        Guid? customerId,
        string? customerName,
        string? customerGstin,
        decimal totalTaxable,
        decimal totalCgst,
        decimal totalSgst,
        decimal grandTotal,
        decimal discount,
        decimal amountPaid,
        string? paymentMode,
        string? giftDetailsJson,
        string? description,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        decimal totalIgst = 0m,
        string? placeOfSupplyStateCode = null)
    {
        return CreateInternal(
            tenantId, branchId, invoiceNumber, Sales.InvoiceType.Quotation, saleDate,
            customerId, customerName, customerGstin, totalTaxable, totalCgst, totalSgst,
            grandTotal, discount, amountPaid, paymentMode, giftDetailsJson, description, createdBy, createdAt, deviceId, operationId,
            totalIgst, placeOfSupplyStateCode);
    }

    public void AddItem(SaleItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        _items.Add(item);
    }

    public void MarkVoided()
    {
        if (Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", $"Cannot void sale with status '{Status}'.");
        }

        Status = SaleStatus.Voided;
    }

    public void MarkRefunded()
    {
        if (Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", $"Cannot refund sale with status '{Status}'.");
        }

        Status = SaleStatus.Refunded;
    }

    public void ApplyPayment(decimal amount)
    {
        if (Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", $"Cannot apply payment to sale with status '{Status}'.");
        }

        if (amount <= 0)
        {
            throw new DomainValidationException("invalid_payment_amount", "Payment amount must be greater than zero.");
        }

        var remaining = GrandTotal - AmountPaid - ExchangeCreditApplied;
        if (amount > remaining)
        {
            throw new DomainValidationException("payment_exceeds_balance", $"Payment amount {amount} exceeds remaining balance {remaining}.");
        }

        AmountPaid += amount;
    }

    public void ApplyExchangeCredit(decimal amount)
    {
        if (Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", $"Cannot apply exchange credit to sale with status '{Status}'.");
        }

        if (amount < 0)
        {
            throw new DomainValidationException("invalid_exchange_credit", "Exchange credit applied cannot be negative.");
        }

        var remaining = GrandTotal - AmountPaid - ExchangeCreditApplied;
        if (amount > remaining)
        {
            throw new DomainValidationException("exchange_credit_exceeds_balance", $"Exchange credit {amount} exceeds remaining balance {remaining}.");
        }

        ExchangeCreditApplied += amount;
    }

    public void SetIrn(string irn, string irnAckNo, string irnQrData)
    {
        Irn = irn;
        IrnAckNo = irnAckNo;
        IrnQrData = irnQrData;
    }

    public void MarkConvertedFrom(Guid estimateId) => ConvertedFromEstimateId = estimateId;

    public void MarkConvertedToTaxInvoice(Guid taxInvoiceId)
    {
        if (!Muhaasib.Domain.Sales.InvoiceType.IsQuote(InvoiceType))
            throw new Muhaasib.Domain.Exceptions.DomainValidationException("not_an_estimate",
                "Only an Estimate or Quotation can be marked as converted.");
        if (LinkedTaxInvoiceId is not null)
            throw new Muhaasib.Domain.Exceptions.DomainValidationException("estimate_already_converted",
                "This estimate or quotation has already been converted to an invoice.");
        LinkedTaxInvoiceId = taxInvoiceId;
    }

    /// <summary>
    /// Sole legally-mandated DPDP Act exception to Invariant 4 snapshot immutability.
    /// Scrubs only the customer name display snapshot, never fiscal or invoice figures.
    /// </summary>
    public void ScrubCustomerNameSnapshot(string replacement)
    {
        CustomerName = replacement;
    }
}
