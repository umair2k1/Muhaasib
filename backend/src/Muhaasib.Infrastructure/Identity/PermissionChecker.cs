using Muhaasib.Application.Identity;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Infrastructure.Identity;

public class PermissionChecker : IPermissionChecker
{
    public bool IsValidPermissionCode(string code) => PermissionCatalog.IsValid(code);
    public IReadOnlyList<string> AllCodes => PermissionCatalog.All;
}
