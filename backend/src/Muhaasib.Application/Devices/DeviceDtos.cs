namespace Muhaasib.Application.Devices;

public record DeviceDto(
    Guid Id,
    string DeviceId,
    string FriendlyName,
    string Platform,
    string Status,
    Guid RequestedByUserId,
    string? RequestedByDisplayName,
    DateTimeOffset EnrolledAt,
    Guid? ApprovedByUserId,
    string? ApprovedByDisplayName,
    DateTimeOffset? ApprovedAt,
    Guid? RevokedByUserId,
    string? RevokedByDisplayName,
    DateTimeOffset? RevokedAt,
    string? RevocationReason,
    uint RowVersion);

public record DeviceEnrollmentResult(
    Guid Id,
    string DeviceId,
    string FriendlyName,
    string Platform,
    string Status,
    DateTimeOffset EnrolledAt);
