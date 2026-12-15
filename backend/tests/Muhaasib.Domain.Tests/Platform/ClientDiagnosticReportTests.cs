using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Domain.Tests.Platform;

public class ClientDiagnosticReportTests
{
    [Fact]
    public void Create_NormalizesSeverityAndRedactsSecrets()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        var report = ClientDiagnosticReport.Create(
            tenantId: Guid.NewGuid(),
            branchId: Guid.NewGuid(),
            userId: Guid.NewGuid(),
            deviceId: "  android-pos-01  ",
            correlationId: "corr-123",
            operationId: "op-456",
            severity: "critical",
            category: "SyncFailure",
            module: "Sync",
            action: "OutboxFlush",
            appVersion: "1.4.2",
            errorCode: "sync_timeout",
            message: "Failed with Bearer abcdef123456 and password=SecretPass",
            stackTrace: "at SyncWorker.Run() token=mysecrettoken123",
            syncState: "FAILED",
            retryCount: 3,
            metadataJson: "{\"apiKey\":\"k_live_999\",\"queueDepth\":4}",
            occurredAt: now.AddMinutes(-5),
            uploadedAt: now);

        report.Severity.Should().Be(DiagnosticSeverity.Critical);
        report.DeviceId.Should().Be("android-pos-01");
        report.OperationId.Should().Be("op-456");
        report.Message.Should().NotContain("abcdef123456");
        report.Message.Should().NotContain("SecretPass");
        report.StackTrace.Should().NotContain("mysecrettoken123");
        report.MetadataJson.Should().NotContain("k_live_999");
        report.MetadataJson.Should().Contain("\"queueDepth\":4");
    }

    [Fact]
    public void Create_InvalidSeverity_ThrowsDomainValidationException()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        var act = () => ClientDiagnosticReport.Create(
            Guid.NewGuid(), null, null, "dev-1", null, null,
            "Verbose", "Crash", "POS", null, null, null,
            "boom", null, null, null, null, now, now);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_diagnostic_severity");
    }

    [Fact]
    public void AuditLogEntry_Create_NormalizesAndBoundsDeviceAndOperationId()
    {
        var longId = new string('x', 150);
        var entry = AuditLogEntry.Create(
            Guid.NewGuid(),
            null,
            "corr-1",
            Guid.NewGuid(),
            "sale.checkout",
            "Sale",
            "sale-1",
            null,
            new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
            deviceId: "  dev-123  ",
            operationId: longId);

        entry.DeviceId.Should().Be("dev-123");
        entry.OperationId.Should().HaveLength(128);
    }

    [Fact]
    public void Rehydrate_InvalidRetryCountOrBlankCategory_ThrowsDomainValidationException()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

        var negRetryAct = () => ClientDiagnosticReport.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null, null, "dev-1", null, null,
            "Error", "Crash", "POS", null, null, null, "msg", null, null, -1, null, now, now);
        negRetryAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_retry_count");

        var blankCatAct = () => ClientDiagnosticReport.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null, null, "dev-1", null, null,
            "Error", "\0  ", "POS", null, null, null, "msg", null, null, 0, null, now, now);
        blankCatAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("diagnostic_category_required");
    }

    [Fact]
    public void Rehydrate_IsIdempotentWithRedactText_AtMessageLengthLimit()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        // "token=abc " (10) -> "token=[REDACTED] " (17) + 1982 'x' + 'Z' == 2000 chars exactly
        var message = "token=abc " + new string('x', 1982) + "Z";

        var created = ClientDiagnosticReport.Create(
            Guid.NewGuid(), null, null, "dev-1", null, null,
            "Error", "Sync", "POS", "token=act_secret end", null, null,
            message, "token=stack_secret end", null, 0, null, now, now);

        created.Message.Should().HaveLength(2000);
        created.Message.Should().EndWith("Z");

        var rehydrated = ClientDiagnosticReport.Rehydrate(
            created.Id, created.TenantId, created.BranchId, created.UserId, created.DeviceId,
            created.CorrelationId, created.OperationId, created.Severity, created.Category,
            created.Module, created.Action, created.AppVersion, created.ErrorCode,
            created.Message, created.StackTrace, created.SyncState, created.RetryCount,
            created.MetadataJson, created.OccurredAt, created.UploadedAt);

        rehydrated.Message.Should().Be(created.Message);
        rehydrated.StackTrace.Should().Be(created.StackTrace);
        rehydrated.Action.Should().Be(created.Action);
    }
}
