using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Platform.BackupExport;

public record ExportTenantDataCommand() : IRequest<TenantBackupDto>, IRequiresPermission, IHighImpactOperation, IRequiresOwner
{
    public string RequiredPermission => "settings:manage";
}
