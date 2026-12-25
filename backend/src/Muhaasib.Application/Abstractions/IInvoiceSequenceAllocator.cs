namespace Muhaasib.Application.Abstractions;

public record InvoiceSequenceBlock(int RangeStart, int RangeEnd);

public interface IInvoiceSequenceAllocator
{
    Task<int> AllocateNextAsync(Guid tenantId, Guid branchId, string seriesKey, CancellationToken ct);
    Task<InvoiceSequenceBlock> AllocateBlockAsync(Guid tenantId, Guid branchId, string seriesKey, int blockSize, CancellationToken ct);
}
