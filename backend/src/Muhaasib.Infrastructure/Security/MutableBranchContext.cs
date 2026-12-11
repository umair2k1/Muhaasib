using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Security;

public class MutableBranchContext : IBranchContext
{
    public Guid? CurrentBranchId { get; set; }
    public bool HasBranchContext => CurrentBranchId.HasValue;
}
