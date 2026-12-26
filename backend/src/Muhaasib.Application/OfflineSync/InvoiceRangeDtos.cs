namespace Muhaasib.Application.OfflineSync;

public record InvoiceNumberRangeDto(
    Guid Id,
    Guid BranchId,
    string DeviceId,
    string SeriesKey,
    string BranchCode,
    string FinancialYearLabel,
    int RangeStart,
    int RangeEnd,
    int NextSeq,
    int RemainingCount,
    string Status,
    Guid AllocatedByUserId,
    DateTimeOffset AllocatedAt,
    DateTimeOffset UpdatedAt);

public record AllocateInvoiceNumberRangeBody(
    Guid? BranchId = null,
    int? BlockSize = null,
    string? FinancialYearLabel = null,
    bool ForceNewBlock = false);
