using FluentAssertions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Customers;

public class CustomerAndLedgerTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();

    [Fact]
    public void Customer_Create_ShouldInitializeCorrectly()
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", "9876543210", "29AAAAA0000A1Z5");

        customer.TenantId.Should().Be(_tenantId);
        customer.Name.Should().Be("Aarav Sharma");
        customer.Phone.Should().Be("9876543210");
        customer.Gstin.Should().Be("29AAAAA0000A1Z5");
        customer.TotalPurchases.Should().Be(0m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Customer_Create_EmptyName_ShouldThrowArgumentException(string? invalidName)
    {
        var act = () => Customer.Create(_tenantId, invalidName!, "9876543210", null);
        act.Should().Throw<ArgumentException>()
            .WithParameterName("name");
    }

    [Fact]
    public void Customer_UpdateProfile_ShouldUpdateFields()
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", "9876543210", null);
        customer.UpdateProfile("Aarav S.", "9999999999", "29AAAAA0000A1Z5");

        customer.Name.Should().Be("Aarav S.");
        customer.Phone.Should().Be("9999999999");
        customer.Gstin.Should().Be("29AAAAA0000A1Z5");
    }

    [Fact]
    public void Customer_UpdateProfile_EmptyName_ShouldThrowArgumentException()
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", "9876543210", null);
        var act = () => customer.UpdateProfile("   ", "9876543210", null);
        act.Should().Throw<ArgumentException>()
            .WithParameterName("name");
    }

    [Fact]
    public void Customer_AddToTotalPurchases_ShouldIncreaseTotalPurchases()
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", null, null);
        customer.AddToTotalPurchases(1500m);
        customer.TotalPurchases.Should().Be(1500m);

        customer.AddToTotalPurchases(500m);
        customer.TotalPurchases.Should().Be(2000m);
    }

    [Fact]
    public void Customer_AddToTotalPurchases_NegativeAmount_ShouldThrowDomainValidationException()
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", null, null);
        var act = () => customer.AddToTotalPurchases(-100m);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_amount");
    }

    [Fact]
    public void Customer_SubtractFromTotalPurchases_ShouldDecreaseTotalPurchases_NeverBelowZero()
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", null, null);
        customer.AddToTotalPurchases(1000m);

        customer.SubtractFromTotalPurchases(400m);
        customer.TotalPurchases.Should().Be(600m);

        customer.SubtractFromTotalPurchases(1000m);
        customer.TotalPurchases.Should().Be(0m);
    }

    [Fact]
    public void Customer_SubtractFromTotalPurchases_NegativeAmount_ShouldThrowDomainValidationException()
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", null, null);
        var act = () => customer.SubtractFromTotalPurchases(-50m);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_amount");
    }

    [Fact]
    public void CustomerLedgerEntry_CreateDebit_ShouldSetDebitAndZeroCredit()
    {
        var entryDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var entry = CustomerLedgerEntry.CreateDebit(
            _tenantId, _customerId, saleId: null,
            CustomerLedgerEntryType.Invoice, 2500m, _branchId, entryDate, "INV-101");

        entry.TenantId.Should().Be(_tenantId);
        entry.CustomerId.Should().Be(_customerId);
        entry.EntryType.Should().Be(CustomerLedgerEntryType.Invoice);
        entry.Debit.Should().Be(2500m);
        entry.Credit.Should().Be(0m);
        entry.BranchId.Should().Be(_branchId);
        entry.EntryDate.Should().Be(entryDate);
        entry.RefId.Should().Be("INV-101");
    }

    [Fact]
    public void CustomerLedgerEntry_CreateCredit_ShouldSetCreditAndZeroDebit()
    {
        var entryDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var entry = CustomerLedgerEntry.CreateCredit(
            _tenantId, _customerId, saleId: null,
            CustomerLedgerEntryType.Payment, 1500m, _branchId, entryDate, "PAY-202");

        entry.TenantId.Should().Be(_tenantId);
        entry.CustomerId.Should().Be(_customerId);
        entry.EntryType.Should().Be(CustomerLedgerEntryType.Payment);
        entry.Debit.Should().Be(0m);
        entry.Credit.Should().Be(1500m);
        entry.BranchId.Should().Be(_branchId);
        entry.EntryDate.Should().Be(entryDate);
        entry.RefId.Should().Be("PAY-202");
    }

    [Fact]
    public void CustomerLedgerEntry_InvalidEntryType_ShouldThrowDomainValidationException()
    {
        var entryDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var act = () => CustomerLedgerEntry.CreateDebit(
            _tenantId, _customerId, saleId: null,
            "InvalidType", 100m, _branchId, entryDate, null);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_ledger_entry_type");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public void CustomerLedgerEntry_NonPositiveAmount_ShouldThrowDomainValidationException(decimal invalidAmount)
    {
        var entryDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var actDebit = () => CustomerLedgerEntry.CreateDebit(
            _tenantId, _customerId, saleId: null,
            CustomerLedgerEntryType.Invoice, invalidAmount, _branchId, entryDate, null);

        actDebit.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_amount");

        var actCredit = () => CustomerLedgerEntry.CreateCredit(
            _tenantId, _customerId, saleId: null,
            CustomerLedgerEntryType.Payment, invalidAmount, _branchId, entryDate, null);

        actCredit.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_amount");
    }

    [Fact]
    public void Customer_Create_WithAddressAndLabels_NormalizesAndDeduplicates()
    {
        var customer = Customer.Create(
            _tenantId,
            "Aarav Sharma",
            "9876543210",
            "29AAAAA0000A1Z5",
            address: "  14 MG Road, Bengaluru  ",
            labels: new[] { "  VIP ", "vip", "Wholesale", "WHOLESALE" });

        customer.Address.Should().Be("14 MG Road, Bengaluru");
        customer.Labels.Should().Equal("VIP", "Wholesale");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Customer_Create_BlankOrNullAddress_BecomesNull(string? address)
    {
        var customer = Customer.Create(_tenantId, "Aarav Sharma", null, null, address: address);
        customer.Address.Should().BeNull();
        customer.Labels.Should().BeEmpty();
    }

    [Fact]
    public void Customer_Create_InvalidAddress_ThrowsDomainValidationException()
    {
        var tooLong = new string('a', Customer.MaxAddressLength + 1);
        var actLong = () => Customer.Create(_tenantId, "Aarav", null, null, address: tooLong);
        actLong.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_address");

        var actNul = () => Customer.Create(_tenantId, "Aarav", null, null, address: "bad\0addr");
        actNul.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_address");

        var actSurrogate = () => Customer.Create(_tenantId, "Aarav", null, null, address: "bad\uD800addr");
        actSurrogate.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_address");
    }

    [Fact]
    public void Customer_Create_InvalidLabels_ThrowsDomainValidationException()
    {
        var actNull = () => Customer.Create(_tenantId, "Aarav", null, null, labels: new string?[] { "VIP", null }!);
        actNull.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_label");

        var actBlank = () => Customer.Create(_tenantId, "Aarav", null, null, labels: new[] { "   " });
        actBlank.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_label");

        var actNul = () => Customer.Create(_tenantId, "Aarav", null, null, labels: new[] { "bad\0lbl" });
        actNul.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_label");

        var actSurrogate = () => Customer.Create(_tenantId, "Aarav", null, null, labels: new[] { "bad\uDC00lbl" });
        actSurrogate.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_label");

        var actTooLong = () => Customer.Create(_tenantId, "Aarav", null, null, labels: new[] { new string('x', Customer.MaxLabelLength + 1) });
        actTooLong.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_label");

        var tooMany = Enumerable.Range(1, Customer.MaxLabelsCount + 1).Select(i => $"L{i}").ToArray();
        var actTooMany = () => Customer.Create(_tenantId, "Aarav", null, null, labels: tooMany);
        actTooMany.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_customer_labels");
    }

    [Fact]
    public void Customer_Create_DuplicateLabelsOverMaxRaw_AllowedWhenDistinctWithinLimit()
    {
        var raw = Enumerable.Range(1, Customer.MaxLabelsCount).Select(i => $"Label{i}").ToList();
        raw.AddRange(new[] { "label1", "LABEL2", "Label3" });

        var customer = Customer.Create(_tenantId, "Aarav", null, null, labels: raw);
        customer.Labels.Should().HaveCount(Customer.MaxLabelsCount);
    }

    [Fact]
    public void Customer_SetAddressAndLabels_UpdatePreserveAndClear()
    {
        var customer = Customer.Create(
            _tenantId, "Aarav", "9876543210", null,
            address: "Old Bazaar",
            labels: new[] { "VIP" });

        customer.UpdateProfile("Aarav Updated", "9999999999", "29AAAAA0000A1Z5");
        customer.Address.Should().Be("Old Bazaar");
        customer.Labels.Should().Equal("VIP");

        customer.SetAddress("  New Market  ");
        customer.SetLabels(new[] { "Retail", "retail" });
        customer.Address.Should().Be("New Market");
        customer.Labels.Should().Equal("Retail");

        customer.SetAddress("   ");
        customer.SetLabels(Array.Empty<string>());
        customer.Address.Should().BeNull();
        customer.Labels.Should().BeEmpty();
    }

    [Fact]
    public void Customer_Rehydrate_SupportsOptionalAddressAndLabels()
    {
        var now = DateTimeOffset.UtcNow;
        var legacy = Customer.Rehydrate(_customerId, _tenantId, "Legacy", "123", null, 100m, 500m, now);
        legacy.Address.Should().BeNull();
        legacy.Labels.Should().BeEmpty();

        var full = Customer.Rehydrate(
            _customerId, _tenantId, "Full", "123", null, 100m, 500m, now,
            address: " 12 Main St ", labels: new[] { "B2B", "b2b" });
        full.Address.Should().Be("12 Main St");
        full.Labels.Should().Equal("B2B");
    }

    [Fact]
    public void Customer_Anonymize_ClearsAddressAndLabelsAlongsidePii()
    {
        var customer = Customer.Create(
            _tenantId, "Aarav Sharma", "9876543210", "29AAAAA0000A1Z5",
            address: "42 Park Street, Kolkata",
            labels: new[] { "VIP", "Sector-5" });

        customer.Anonymize();

        customer.Name.Should().Be("Anonymized Customer");
        customer.Phone.Should().BeNull();
        customer.Gstin.Should().BeNull();
        customer.Address.Should().BeNull();
        customer.Labels.Should().BeEmpty();
    }
}
