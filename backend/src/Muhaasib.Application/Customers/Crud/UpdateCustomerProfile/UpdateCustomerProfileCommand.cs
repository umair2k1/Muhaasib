using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.Crud.UpdateCustomerProfile;

/// <summary>
/// Updates a customer profile.
/// For <paramref name="Address"/>: <c>null</c>/omitted preserves the existing address; an empty or whitespace string clears it.
/// For <paramref name="Labels"/>: <c>null</c>/omitted preserves existing labels; an empty array (<c>[]</c>) clears all labels.
/// </summary>
public record UpdateCustomerProfileCommand(
    Guid Id,
    string Name,
    string? Phone = null,
    string? Gstin = null,
    string? Address = null,
    IReadOnlyList<string>? Labels = null) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "pos:checkout";
}
