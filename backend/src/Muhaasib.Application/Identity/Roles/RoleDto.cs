namespace Muhaasib.Application.Identity.Roles;

public record RoleDto(Guid Id, string Name, IReadOnlyList<string> Permissions, bool IsOwner = false);
