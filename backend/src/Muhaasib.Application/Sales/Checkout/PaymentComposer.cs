using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.Checkout;

public static class PaymentComposer
{
    public static (IReadOnlyList<CustomerPayment> Payments, decimal TotalPaid) Compose(
        Guid tenantId, Guid saleId, IReadOnlyList<CheckoutPayment> requested, DateOnly paymentDate, Guid receivedBy,
        string? deviceId = null, string? operationId = null, DateTimeOffset? createdAt = null,
        Guid? offlineClearingAccountId = null)
    {
        var payments = requested.Select(p =>
        {
            if (string.IsNullOrWhiteSpace(p.PaymentMode) || !PaymentMode.CheckoutTenderModes.Contains(p.PaymentMode.Trim()))
            {
                throw new DomainValidationException(
                    "invalid_payment_mode",
                    $"Payment mode '{p.PaymentMode}' cannot be recorded as paid tender.");
            }

            var isOfflineElectronic = offlineClearingAccountId.HasValue
                && PaymentVerification.IsElectronicPaymentMode(p.PaymentMode);
            var accountId = isOfflineElectronic ? offlineClearingAccountId : p.PaymentAccountId;
            return CustomerPayment.Create(
                tenantId, saleId, p.Amount, p.PaymentMode, paymentDate, receivedBy,
                createdAt: createdAt, deviceId: deviceId, operationId: operationId, paymentAccountId: accountId);
        }).ToList();
        var total = payments.Sum(p => p.Amount);
        return (payments, total);
    }
}
