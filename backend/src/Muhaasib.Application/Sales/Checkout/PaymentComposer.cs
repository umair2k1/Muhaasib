namespace Muhaasib.Application.Sales.Checkout;

public static class PaymentComposer
{
    public static (IReadOnlyList<Muhaasib.Domain.Sales.CustomerPayment> Payments, decimal TotalPaid) Compose(
        Guid tenantId, Guid saleId, IReadOnlyList<CheckoutPayment> requested, DateOnly paymentDate, Guid receivedBy,
        string? deviceId = null, string? operationId = null, DateTimeOffset? createdAt = null,
        Guid? offlineClearingAccountId = null)
    {
        var payments = requested.Select(p =>
        {
            var isOfflineElectronic = offlineClearingAccountId.HasValue
                && Muhaasib.Domain.Sales.PaymentVerification.IsElectronicPaymentMode(p.PaymentMode);
            var accountId = isOfflineElectronic ? offlineClearingAccountId : p.PaymentAccountId;
            return Muhaasib.Domain.Sales.CustomerPayment.Create(
                tenantId, saleId, p.Amount, p.PaymentMode, paymentDate, receivedBy,
                createdAt: createdAt, deviceId: deviceId, operationId: operationId, paymentAccountId: accountId);
        }).ToList();
        var total = payments.Sum(p => p.Amount);
        return (payments, total);
    }
}
