namespace Muhaasib.Application.Approvals;

public record ApprovalThresholdDto(
    Guid Id,
    string OperationType,
    Guid? WorkerUserId,
    string? WorkerDisplayName,
    decimal ThresholdAmount,
    Guid UpdatedByUserId,
    string? UpdatedByDisplayName,
    DateTimeOffset UpdatedAt,
    uint RowVersion);
