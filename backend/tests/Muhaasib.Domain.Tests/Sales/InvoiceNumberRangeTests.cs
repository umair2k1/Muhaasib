using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Xunit;

namespace Muhaasib.Domain.Tests.Sales;

public class InvoiceNumberRangeTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Allocate_ValidBounds_CreatesActiveRangeWithFullRemainingCount()
    {
        var range = InvoiceNumberRange.Allocate(
            TenantId, BranchId, "dev-01", "FY26-27", "B01", "26-27", 1, 100, UserId, Now);

        Assert.Equal(InvoiceNumberRangeStatus.Active, range.Status);
        Assert.Equal(1, range.RangeStart);
        Assert.Equal(100, range.RangeEnd);
        Assert.Equal(1, range.NextSeq);
        Assert.Equal(100, range.RemainingCount);
    }

    [Fact]
    public void Allocate_UpperBoundExceedsRule46b16Chars_Throws()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            InvoiceNumberRange.Allocate(
                TenantId, BranchId, "dev-01", "FY26-27", "BR01", "26-27", 1, 100, UserId, Now));

        Assert.Equal("invoice_number_exceeds_rule46b", ex.Code);
    }

    [Fact]
    public void RecordConsumedSequence_ReachesEnd_MarksExhausted()
    {
        var range = InvoiceNumberRange.Allocate(
            TenantId, BranchId, "dev-01", "FY26-27", "B01", "26-27", 10, 12, UserId, Now);

        range.RecordConsumedSequence(10, Now.AddMinutes(1));
        Assert.Equal(11, range.NextSeq);
        Assert.Equal(2, range.RemainingCount);
        Assert.Equal(InvoiceNumberRangeStatus.Active, range.Status);

        range.RecordConsumedSequence(12, Now.AddMinutes(2));
        Assert.Equal(13, range.NextSeq);
        Assert.Equal(0, range.RemainingCount);
        Assert.Equal(InvoiceNumberRangeStatus.Exhausted, range.Status);
    }

    [Fact]
    public void RecordConsumedSequence_OutsideBounds_Throws()
    {
        var range = InvoiceNumberRange.Allocate(
            TenantId, BranchId, "dev-01", "FY26-27", "B01", "26-27", 10, 20, UserId, Now);

        var ex = Assert.Throws<DomainValidationException>(() =>
            range.RecordConsumedSequence(21, Now.AddMinutes(1)));
        Assert.Equal("invalid_reserved_invoice_number", ex.Code);
    }

    [Fact]
    public void RecordConsumedSequence_WhenRevoked_Throws()
    {
        var range = InvoiceNumberRange.Allocate(
            TenantId, BranchId, "dev-01", "FY26-27", "B01", "26-27", 1, 10, UserId, Now);
        range.Revoke(Now.AddMinutes(1));

        var ex = Assert.Throws<DomainValidationException>(() =>
            range.RecordConsumedSequence(1, Now.AddMinutes(2)));
        Assert.Equal("invoice_range_revoked", ex.Code);
    }

    [Theory]
    [InlineData("B01/26-27/000001", true, "B01", "26-27", 1)]
    [InlineData("S1/26-27/000942", true, "S1", "26-27", 942)]
    [InlineData("B01/E/26-27/000001", false, "", "", 0)]
    [InlineData("B01/26-27/000000", false, "", "", 0)]
    [InlineData("B01/26-27/42", false, "", "", 0)]
    [InlineData("BR01/26-27/000001", false, "", "", 0)]
    [InlineData("OFF-B01-DEV1-261225-001", false, "", "", 0)]
    public void TryParseFyConsecutive_ValidatesCanonicalRule46bFormat(
        string input,
        bool expectedValid,
        string expectedBranch,
        string expectedFy,
        int expectedSeq)
    {
        var ok = InvoiceNumberRange.TryParseFyConsecutive(input, out var branch, out var fy, out var seq);

        Assert.Equal(expectedValid, ok);
        Assert.Equal(expectedBranch, branch);
        Assert.Equal(expectedFy, fy);
        Assert.Equal(expectedSeq, seq);
    }

    [Fact]
    public void DisjointBlocks_AcrossMultipleDevices_NeverCollide()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        const int devices = 10;
        const int blockSize = 100;

        for (var d = 0; d < devices; d++)
        {
            var start = d * blockSize + 1;
            var end = start + blockSize - 1;
            var range = InvoiceNumberRange.Allocate(
                TenantId, BranchId, $"dev-{d:D2}", "FY26-27", "B01", "26-27", start, end, UserId, Now);

            for (var seq = range.RangeStart; seq <= range.RangeEnd; seq++)
            {
                var number = InvoiceNumberFormatter.FormatFyConsecutive(range.BranchCode, range.FinancialYearLabel, seq);
                Assert.True(number.Length <= 16);
                Assert.True(seen.Add(number), $"Duplicate invoice number detected: {number}");
            }
        }

        Assert.Equal(devices * blockSize, seen.Count);
    }

    [Fact]
    public void TryParseFyConsecutive_AcceptsSevenDigitRule46bNumberWithin16Chars()
    {
        var ok = InvoiceNumberRange.TryParseFyConsecutive("S1/26-27/1000000", out var branch, out var fy, out var seq);

        Assert.True(ok);
        Assert.Equal("S1", branch);
        Assert.Equal("26-27", fy);
        Assert.Equal(1000000, seq);
    }
}
