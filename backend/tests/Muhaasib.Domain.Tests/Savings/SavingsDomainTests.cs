using FluentAssertions;
using Muhaasib.Application.Savings;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Domain.Tests.Savings;

public class SavingsDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Fact]
    public void CustomerSavingsAccount_CloseAndReopen_EnforcesStateAndClosedAt()
    {
        var account = CustomerSavingsAccount.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "dev-1", Now);

        account.IsActive.Should().BeTrue();
        account.ClosedAt.Should().BeNull();

        account.Close(Now.AddHours(1));
        account.IsActive.Should().BeFalse();
        account.Status.Should().Be(SavingsAccountStatus.Closed);
        account.ClosedAt.Should().Be(Now.AddHours(1));

        Action closeAgain = () => account.Close(Now.AddHours(2));
        closeAgain.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("savings_account_already_closed");

        account.Reopen(Now.AddHours(3));
        account.IsActive.Should().BeTrue();
        account.ClosedAt.Should().BeNull();
    }

    [Fact]
    public void LedgerEntry_DepositAndBonus_AreCreditsAndEnforcePaymentModeRules()
    {
        var tenantId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var deposit = CustomerSavingsLedgerEntry.CreateDeposit(
            tenantId, accountId, customerId, branchId, 2500.50m, Today, "cash",
            null, "DEP-1", "Monthly deposit", userId, "dev-1", "op-1", Now);

        deposit.EntryType.Should().Be(SavingsLedgerEntryType.Deposit);
        deposit.Credit.Should().Be(2500.50m);
        deposit.Debit.Should().Be(0m);
        deposit.PaymentMode.Should().Be(SavingsPaymentMode.Cash);

        var bonus = CustomerSavingsLedgerEntry.CreateBonus(
            tenantId, accountId, customerId, branchId, 250m, Today, "BON-1",
            "Annual bonus", userId, "dev-owner", "op-2", Now);
        bonus.Credit.Should().Be(250m);
        bonus.Debit.Should().Be(0m);
        bonus.ApprovedByUserId.Should().Be(userId);

        Action badPrecision = () => CustomerSavingsLedgerEntry.CreateDeposit(
            tenantId, accountId, customerId, branchId, 10.123m, Today, "Cash",
            null, null, null, userId, "dev-1", null, Now);
        badPrecision.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_savings_amount");
    }

    [Fact]
    public void LedgerEntry_ApprovalRequiredTypes_RejectMissingApproverMetadata()
    {
        var tenantId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        Action missingApprover = () => CustomerSavingsLedgerEntry.Rehydrate(
            Guid.NewGuid(), tenantId, accountId, customerId, branchId,
            SavingsLedgerEntryType.Withdrawal, 500m, 0m, Today, "Cash",
            null, null, null, null, null, null, null,
            approvalRequestId: null, approvedByUserId: null, approvedByDeviceId: null, approvedAt: null,
            recordedByUserId: userId, deviceId: "dev-1", operationId: "op-1", createdAt: Now);
        missingApprover.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("savings_owner_approval_required");

        Action settlementWithCashMode = () => CustomerSavingsLedgerEntry.Rehydrate(
            Guid.NewGuid(), tenantId, accountId, customerId, branchId,
            SavingsLedgerEntryType.UdhaarSettlement, 500m, 0m, Today, "Cash",
            null, null, null, null, null, null, null,
            approvalRequestId: null, approvedByUserId: userId, approvedByDeviceId: "dev-owner", approvedAt: Now,
            recordedByUserId: userId, deviceId: "dev-1", operationId: "op-2", createdAt: Now);
        settlementWithCashMode.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_savings_payment_mode");
    }

    [Fact]
    public void LedgerEntry_TransferPair_SharesGroupAndRejectsSameCustomer()
    {
        var tenantId = Guid.NewGuid();
        var fromAcc = Guid.NewGuid();
        var toAcc = Guid.NewGuid();
        var fromCust = Guid.NewGuid();
        var toCust = Guid.NewGuid();
        var owner = Guid.NewGuid();

        Action sameCustomer = () => CustomerSavingsLedgerEntry.CreateTransferPair(
            tenantId, fromAcc, fromCust, toAcc, fromCust, null, 100m, Today,
            null, null, null, owner, "dev-owner", Now, owner, "dev-owner", "op-1", Now);
        sameCustomer.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("savings_transfer_same_customer");

        var (outEntry, inEntry) = CustomerSavingsLedgerEntry.CreateTransferPair(
            tenantId, fromAcc, fromCust, toAcc, toCust, null, 1000m, Today,
            "TRF-1", "Family transfer", null, owner, "dev-owner", Now, owner, "dev-owner", "op-2", Now);

        outEntry.TransferGroupId.Should().Be(inEntry.TransferGroupId);
        outEntry.EntryType.Should().Be(SavingsLedgerEntryType.TransferOut);
        outEntry.Debit.Should().Be(1000m);
        outEntry.CounterpartyCustomerId.Should().Be(toCust);
        inEntry.EntryType.Should().Be(SavingsLedgerEntryType.TransferIn);
        inEntry.Credit.Should().Be(1000m);
        inEntry.CounterpartyCustomerId.Should().Be(fromCust);
    }

    [Fact]
    public void LedgerEntry_CreditsAndDebits_ReconcileToExpectedBalance()
    {
        var tenantId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var custA = Guid.NewGuid();
        var custB = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var saleId = Guid.NewGuid();

        var deposit1 = CustomerSavingsLedgerEntry.CreateDeposit(tenantId, accountId, custA, branchId, 5000m, Today, "Cash", null, null, null, owner, "dev-1", "op-1", Now);
        var deposit2 = CustomerSavingsLedgerEntry.CreateDeposit(tenantId, accountId, custA, branchId, 2000m, Today, "UPI", null, null, null, owner, "dev-1", "op-2", Now);
        var bonus = CustomerSavingsLedgerEntry.CreateBonus(tenantId, accountId, custA, branchId, 300m, Today, null, null, owner, "dev-o", "op-3", Now);
        var redemption = CustomerSavingsLedgerEntry.CreateRedemption(tenantId, accountId, custA, branchId, saleId, 1800m, Today, null, null, owner, "dev-1", "op-4", Now);
        var reversal = CustomerSavingsLedgerEntry.CreateRedemptionReversal(tenantId, accountId, custA, branchId, saleId, redemption.Id, 300m, Today, null, null, owner, "dev-1", "op-5", Now);
        var withdrawal = CustomerSavingsLedgerEntry.CreateWithdrawal(tenantId, accountId, custA, branchId, 1000m, Today, "Cash", null, null, null, null, owner, "dev-o", Now, owner, "dev-o", "op-6", Now);
        var (trfOut, _) = CustomerSavingsLedgerEntry.CreateTransferPair(tenantId, accountId, custA, Guid.NewGuid(), custB, branchId, 400m, Today, null, null, null, owner, "dev-o", Now, owner, "dev-o", "op-7", Now);
        var (_, trfIn) = CustomerSavingsLedgerEntry.CreateTransferPair(tenantId, Guid.NewGuid(), custB, accountId, custA, branchId, 500m, Today, null, null, null, owner, "dev-o", Now, owner, "dev-o", "op-8", Now);
        var settlement = CustomerSavingsLedgerEntry.CreateUdhaarSettlement(tenantId, accountId, custA, branchId, 600m, Today, null, null, null, owner, "dev-o", Now, owner, "dev-o", "op-9", Now);

        var entries = new[] { deposit1, deposit2, bonus, redemption, reversal, withdrawal, trfOut, trfIn, settlement };
        entries.Sum(e => e.Credit - e.Debit).Should().Be(4300m);
        entries.Where(e => e.EntryType == SavingsLedgerEntryType.RedemptionReversal).Single().ReversedEntryId.Should().Be(redemption.Id);
    }

    [Fact]
    public void CustomerSavingsGift_WithPurchaseRequiresSaleId_SpecialOccasionAllowsNoSale()
    {
        Action missingSale = () => CustomerSavingsGift.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            SavingsGiftType.WithPurchase, saleId: null, occasionName: null,
            productId: null, productVariantId: null, "Steel Bowl", 1, 150m,
            stockDeducted: false, null, Today, Guid.NewGuid(), "dev-1", "op-1", Now);
        missingSale.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_savings_gift");

        var occasionGift = CustomerSavingsGift.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            SavingsGiftType.SpecialOccasion, saleId: null, occasionName: "Diwali 2026",
            productId: null, productVariantId: null, "Sweet Box", 1, 450m,
            stockDeducted: false, "Festive gift", Today, Guid.NewGuid(), "dev-1", "op-2", Now);
        occasionGift.SaleId.Should().BeNull();
        occasionGift.OccasionName.Should().Be("Diwali 2026");
        occasionGift.EstimatedValue.Should().Be(450m);
    }

    [Fact]
    public void PaymentMode_And_SaleItem_SpecialPriceSnapshot_WorkCorrectly()
    {
        PaymentMode.All.Contains(PaymentMode.SavingsRedemption).Should().BeTrue();
        PaymentMode.Normalize("savingsredemption").Should().Be(PaymentMode.SavingsRedemption);

        var item = SaleItem.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "Mixer Grinder", "Appliances", 1, 2500m, 1800m, "8509",
            false, 2118.64m, 190.68m, 190.68m, null,
            listPricePerUnit: 3000m,
            isSavingsSpecialPriceApplied: true,
            savingsSpecialPriceSnapshot: 2500m);

        item.ListPricePerUnit.Should().Be(3000m);
        item.PricePerUnit.Should().Be(2500m);
        item.IsSavingsSpecialPriceApplied.Should().BeTrue();
        item.SavingsSpecialPriceSnapshot.Should().Be(2500m);
    }

    [Fact]
    public void ProductAndVariant_Rehydrate_RejectNegativeOrExcessPrecisionSavingsSpecialPrice()
    {
        Action negProd = () => Muhaasib.Domain.Catalog.Product.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), "Cooker", "Cookware", 1000m, 600m, 18m, true, null, null, true, Now,
            savingsSpecialPrice: -1m);
        negProd.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_savings_special_price");

        Action precProd = () => Muhaasib.Domain.Catalog.Product.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), "Cooker", "Cookware", 1000m, 600m, 18m, true, null, null, true, Now,
            savingsSpecialPrice: 100.123m);
        precProd.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_savings_special_price");

        Action negVar = () => Muhaasib.Domain.Catalog.ProductVariant.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "SKU-1", "5L", 1000m, 600m, null, true, true, Now,
            savingsSpecialPrice: -5m);
        negVar.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_savings_special_price");

        Action precVar = () => Muhaasib.Domain.Catalog.ProductVariant.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "SKU-1", "5L", 1000m, 600m, null, true, true, Now,
            savingsSpecialPrice: 50.999m);
        precVar.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_savings_special_price");
    }

    [Fact]
    public void ComputeBreakdownFromRows_IncludesOpeningBalance_AndReconciles()
    {
        var breakdown = SavingsHelper.ComputeBreakdownFromRows(new[]
        {
            (SavingsLedgerEntryType.OpeningBalance, 0m, 1500m),
            (SavingsLedgerEntryType.Deposit, 0m, 500m),
            (SavingsLedgerEntryType.Withdrawal, 300m, 0m)
        });

        breakdown.OpeningBalances.Should().Be(1500m);
        breakdown.Deposits.Should().Be(500m);
        breakdown.Withdrawals.Should().Be(300m);
        breakdown.Balance.Should().Be(1700m);
        breakdown.IsReconciled.Should().BeTrue();
    }
}
