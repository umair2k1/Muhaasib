namespace Muhaasib.Application.Abstractions;

public interface IRequiresPermission
{
    string RequiredPermission { get; }
}
