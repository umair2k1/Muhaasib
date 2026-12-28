namespace Muhaasib.Domain.Customers;

public sealed record OpenInvoiceForAllocation(
    Guid SaleId,
    Guid BranchId,
    DateTimeOffset SaleDate,
    DateTimeOffset CreatedAt,
    decimal RemainingBalance);

/// <summary>
/// Unified open receivable target (either a POS <see cref="Sales.Sale"/> invoice or a standalone
/// <see cref="CustomerUdhaari"/> entry) ordered deterministically for FIFO allocation.
/// </summary>
public sealed record OpenReceivableForAllocation(
    Guid TargetId,
    bool IsUdhaari,
    Guid BranchId,
    DateOnly TargetDate,
    DateTimeOffset CreatedAt,
    decimal RemainingBalance,
    DateTimeOffset? OrderingInstant = null);

public sealed record OpenPaymentForAllocation(
    Guid PaymentId,
    Guid BranchId,
    DateOnly PaymentDate,
    DateTimeOffset CreatedAt,
    decimal RemainingUnallocated);

public sealed record PlannedPaymentAllocation(
    Guid PaymentId,
    Guid SourceBranchId,
    Guid? SaleId,
    Guid TargetBranchId,
    decimal Amount,
    Guid? CustomerUdhaariId = null);

/// <summary>
/// Pure deterministic FIFO allocator: oldest unpaid invoices / standalone udhaari entries first
/// (<c>TargetDate ASC, CreatedAt ASC, TargetId ASC</c>) and, when allocating across
/// multiple payments, oldest unallocated payments first
/// (<c>PaymentDate ASC, CreatedAt ASC, PaymentId ASC</c>).
/// </summary>
public static class CustomerPaymentFifoPlanner
{
    public static IReadOnlyList<PlannedPaymentAllocation> PlanSinglePayment(
        OpenPaymentForAllocation payment,
        IEnumerable<OpenInvoiceForAllocation> candidateInvoices,
        TimeZoneInfo? timeZone = null)
    {
        return PlanMultiplePayments(new[] { payment }, candidateInvoices, timeZone);
    }

    public static IReadOnlyList<PlannedPaymentAllocation> PlanMultiplePayments(
        IEnumerable<OpenPaymentForAllocation> candidatePayments,
        IEnumerable<OpenInvoiceForAllocation> candidateInvoices,
        TimeZoneInfo? timeZone = null)
    {
        var effectiveTimeZone = timeZone ?? ResolveDefaultTimeZone();
        var targets = candidateInvoices.Select(i => new OpenReceivableForAllocation(
            TargetId: i.SaleId,
            IsUdhaari: false,
            BranchId: i.BranchId,
            TargetDate: DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(i.SaleDate, effectiveTimeZone).DateTime),
            CreatedAt: i.CreatedAt,
            RemainingBalance: i.RemainingBalance,
            OrderingInstant: i.SaleDate));
        return PlanMultiplePaymentsForReceivables(candidatePayments, targets);
    }

    private static TimeZoneInfo ResolveDefaultTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }

    public static IReadOnlyList<PlannedPaymentAllocation> PlanSinglePaymentForReceivables(
        OpenPaymentForAllocation payment,
        IEnumerable<OpenReceivableForAllocation> candidateTargets)
    {
        return PlanMultiplePaymentsForReceivables(new[] { payment }, candidateTargets);
    }

    public static IReadOnlyList<PlannedPaymentAllocation> PlanMultiplePaymentsForReceivables(
        IEnumerable<OpenPaymentForAllocation> candidatePayments,
        IEnumerable<OpenReceivableForAllocation> candidateTargets)
    {
        var payments = candidatePayments
            .Where(p => p.RemainingUnallocated > 0m)
            .OrderBy(p => p.PaymentDate)
            .ThenBy(p => p.CreatedAt)
            .ThenBy(p => p.PaymentId)
            .Select(p => (Payment: p, Remaining: p.RemainingUnallocated))
            .ToList();

        var targets = candidateTargets
            .Where(t => t.RemainingBalance > 0m)
            .OrderBy(t => t.TargetDate)
            .ThenBy(t => t.OrderingInstant ?? t.CreatedAt)
            .ThenBy(t => t.TargetId)
            .Select(t => (Target: t, Remaining: t.RemainingBalance))
            .ToList();

        var planned = new List<PlannedPaymentAllocation>();
        var targetIndex = 0;

        for (var pIdx = 0; pIdx < payments.Count && targetIndex < targets.Count; pIdx++)
        {
            var (payment, paymentRemaining) = payments[pIdx];

            while (paymentRemaining > 0m && targetIndex < targets.Count)
            {
                var (target, targetRemaining) = targets[targetIndex];
                if (targetRemaining <= 0m)
                {
                    targetIndex++;
                    continue;
                }

                var allocate = Math.Min(paymentRemaining, targetRemaining);
                planned.Add(new PlannedPaymentAllocation(
                    payment.PaymentId,
                    payment.BranchId,
                    target.IsUdhaari ? null : target.TargetId,
                    target.BranchId,
                    allocate,
                    target.IsUdhaari ? target.TargetId : null));

                paymentRemaining -= allocate;
                targetRemaining -= allocate;
                targets[targetIndex] = (target, targetRemaining);

                if (targetRemaining <= 0m)
                {
                    targetIndex++;
                }
            }
        }

        return planned;
    }
}
