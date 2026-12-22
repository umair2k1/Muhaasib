namespace Muhaasib.Application.Abstractions;

public interface IRequiresPermission
{
    string RequiredPermission { get; }
}

/// <summary>
/// Marks a request that requires at least one of the specified permission codes.
/// </summary>
public interface IRequiresAnyPermission
{
    IReadOnlyList<string> RequiredAnyPermissions { get; }
}
