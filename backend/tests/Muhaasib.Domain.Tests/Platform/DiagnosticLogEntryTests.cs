using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Domain.Tests.Platform;

public class DiagnosticLogEntryTests
{
    [Fact]
    public void Create_RedactsSecretsAndCustomerPii_WhilePreservingIdentifiers()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var corrId = "f47ac10b-58cc-4372-a567-0e02b2c3d479";
        var opId = "op-1234567890-checkout";
        var occurredAt = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.FromHours(5.5));

        var entry = DiagnosticLogEntry.Create(
            tenantId: tenantId,
            occurredAt: occurredAt,
            severity: "info",
            message: "Checkout failed for rajesh@example.com phone 9876543210 password=SuperSecret!1 amount 1234567890.50",
            correlationId: corrId,
            operationId: opId,
            userId: userId,
            deviceId: "android-pos-01",
            appVersion: "2.3.0",
            backendVersion: "1.5.0",
            module: "Sales",
            action: "Checkout",
            endpoint: "/api/pos/checkout",
            method: "POST",
            statusCode: 500,
            errorCode: "internal_error",
            syncState: "PENDING_SYNC",
            retryCount: 2,
            exception: "System.Exception: Bearer eyJhbGciOiJIUzI1NiJ9.abcdefgh.ijklmnop Aadhaar 1234 5678 9012 PAN ABCDE1234F GSTIN 27ABCDE1234F1Z5 UPI rajesh@okhdfcbank",
            stackTrace: "at CheckoutHandler.Handle() phone=+91 98765 43210",
            propertiesJson: """{"customerName":"Rajesh Kumar","phone":"9876543210","email":"rajesh@example.com","address":"12 MG Road","api_key":"secret-xyz","companyName":"Apex Store","panelId":"p-42","orderTotal":2500.00}""");

        entry.Severity.Should().Be("Information");
        entry.OccurredAt.Offset.Should().Be(TimeSpan.Zero);
        entry.CorrelationId.Should().Be(corrId);
        entry.OperationId.Should().Be(opId);
        entry.UserId.Should().Be(userId);
        entry.DeviceId.Should().Be("android-pos-01");
        entry.StatusCode.Should().Be(500);
        entry.RetryCount.Should().Be(2);

        entry.Message.Should().NotContain("rajesh@example.com");
        entry.Message.Should().NotContain("9876543210");
        entry.Message.Should().NotContain("SuperSecret!1");
        entry.Message.Should().Contain(LogRedactor.RedactedEmailValue);
        entry.Message.Should().Contain(LogRedactor.RedactedPhoneValue);
        entry.Message.Should().Contain(LogRedactor.RedactedValue);
        // Decimal monetary amounts must not be mistaken for phone numbers
        entry.Message.Should().Contain("1234567890.50");

        entry.Exception.Should().NotContain("eyJhbGciOiJIUzI1NiJ9");
        entry.Exception.Should().NotContain("1234 5678 9012");
        entry.Exception.Should().NotContain("ABCDE1234F");
        entry.Exception.Should().NotContain("27ABCDE1234F1Z5");
        entry.Exception.Should().NotContain("rajesh@okhdfcbank");
        entry.Exception.Should().Contain(LogRedactor.RedactedAadhaarValue);
        entry.Exception.Should().Contain(LogRedactor.RedactedPanValue);
        entry.Exception.Should().Contain(LogRedactor.RedactedGstinValue);
        entry.Exception.Should().Contain(LogRedactor.RedactedUpiValue);

        entry.StackTrace.Should().NotContain("98765 43210");
        entry.StackTrace.Should().Contain(LogRedactor.RedactedPhoneValue);

        entry.PropertiesJson.Should().NotContain("Rajesh Kumar");
        entry.PropertiesJson.Should().NotContain("9876543210");
        entry.PropertiesJson.Should().NotContain("rajesh@example.com");
        entry.PropertiesJson.Should().NotContain("12 MG Road");
        entry.PropertiesJson.Should().NotContain("secret-xyz");
        // Non-PII operational fields must remain intact (no overly broad substring matching)
        entry.PropertiesJson.Should().Contain("Apex Store");
        entry.PropertiesJson.Should().Contain("p-42");
        entry.PropertiesJson.Should().Contain("2500.00");
    }

    [Fact]
    public void Create_RejectsEmptyTenant_InvalidSeverity_AndNegativeRetryCount()
    {
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

        var emptyTenant = () => DiagnosticLogEntry.Create(Guid.Empty, now, "Error", "boom");
        emptyTenant.Should().Throw<ArgumentException>();

        var badSeverity = () => DiagnosticLogEntry.Create(Guid.NewGuid(), now, "Severe", "boom");
        badSeverity.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_diagnostic_severity");

        var negRetry = () => DiagnosticLogEntry.Create(Guid.NewGuid(), now, "Error", "boom", retryCount: -1);
        negRetry.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_retry_count");
    }

    [Theory]
    [InlineData("f47ac10b-58cc-4372-a567-0e02b2c3d479")]
    [InlineData("2026-12-24T10:30:45.1234567Z")]
    [InlineData("1234567890.50")]
    [InlineData("HTTP POST /api/pos/checkout completed with 201 in 42 ms")]
    public void MaskPiiText_DoesNotCorruptUuidsTimestampsMoneyOrEndpoints(string input)
    {
        LogRedactor.MaskPiiText(input).Should().Be(input);
    }

    [Theory]
    [InlineData("phone", true)]
    [InlineData("customer_phone", true)]
    [InlineData("customerName", true)]
    [InlineData("email_address", true)]
    [InlineData("aadhaar", true)]
    [InlineData("gstin", true)]
    [InlineData("pan", true)]
    [InlineData("upi_id", true)]
    [InlineData("bank_account", true)]
    [InlineData("ifsc", true)]
    [InlineData("companyName", false)]
    [InlineData("friendlyName", false)]
    [InlineData("panelId", false)]
    [InlineData("expanded", false)]
    [InlineData("productName", false)]
    public void IsPiiKey_MatchesExactNormalizedPiiKeysWithoutFalsePositives(string key, bool expected)
    {
        LogRedactor.IsPiiKey(key).Should().Be(expected);
    }
}
