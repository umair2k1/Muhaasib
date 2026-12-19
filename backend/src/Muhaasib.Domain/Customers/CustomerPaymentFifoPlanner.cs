namespace Muhaasib.Domain.Customers;

public sealed record OpenInvoiceForAllocation(
    Guid SaleId,
    Guid BranchId,
    DateTimeOffset SaleDate,
    DateTimeOffset CreatedAt,
    decimal RemainingBalance);

public sealed record OpenPaymentForAllocation(
    Guid PaymentId,
    Guid BranchId,
    DateOnly PaymentDate,
    DateTimeOffset CreatedAt,
    decimal RemainingUnallocated);

public sealed record PlannedPaymentAllocation(
    Guid PaymentId,
    Guid SourceBranchId,
    Guid SaleId,
    Guid TargetBranchId,
    decimal Amount);

/// <summary>
/// Pure deterministic FIFO allocator: oldest unpaid invoices first
/// (<c>SaleDate ASC, CreatedAt ASC, SaleId ASC</c>) and, when allocating across
/// multiple payments, oldest unallocated payments first
/// (<c>PaymentDate ASC, CreatedAt ASC, PaymentId ASC</c>).
/// </summary>
public static class CustomerPaymentFifoPlanner
{
    public static IReadOnlyList<PlannedPaymentAllocation> PlanSinglePayment(
        OpenPaymentForAllocation payment,
        IEnumerable<OpenInvoiceForAllocation> candidateInvoices)
    {
        return PlanMultiplePayments(new[] { payment }, candidateInvoices);
    }

    public static IReadOnlyList<PlannedPaymentAllocation> PlanMultiplePayments(
        IEnumerable<OpenPaymentForAllocation> candidatePayments,
        IEnumerable<OpenInvoiceForAllocation> candidateInvoices)
    {
        var payments = candidatePayments
            .Where(p => p.RemainingUnallocated > 0m)
            .OrderBy(p => p.PaymentDate)
            .ThenBy(p => p.CreatedAt)
            .ThenBy(p => p.PaymentId)
            .Select(p => (Payment: p, Remaining: p.RemainingUnallocated))
            .ToList();

        var invoices = candidateInvoices
            .Where(i => i.RemainingBalance > 0m)
            .OrderBy(i => i.SaleDate)
            .ThenBy(i => i.CreatedAt)
            .ThenBy(i => i.SaleId)
            .Select(i => (Invoice: i, Remaining: i.RemainingBalance))
            .ToList();

        var planned = new List<PlannedPaymentAllocation>();
        var invoiceIndex = 0;

        for (var pIdx = 0; pIdx < payments.Count && invoiceIndex < invoices.Count; pIdx++)
        {
            var (payment, paymentRemaining) = payments[pIdx];

            while (paymentRemaining > 0m && invoiceIndex < invoices.Count)
            {
                var (invoice, invoiceRemaining) = invoices[invoiceIndex];
                if (invoiceRemaining <= 0m)
                {
                    invoiceIndex++;
                    continue;
                }

                var allocate = Math.Min(paymentRemaining, invoiceRemaining);
                planned.Add(new PlannedPaymentAllocation(
                    payment.PaymentId,
                    payment.BranchId,
                    invoice.SaleId,
                    invoice.BranchId,
                    allocate));

                paymentRemaining -= allocate;
                invoiceRemaining -= allocate;
                invoices[invoiceIndex] = (invoice, invoiceRemaining);

                if (invoiceRemaining <= 0m)
                {
                    invoiceIndex++;
                }
            }
        }

        return planned;
    }
}
