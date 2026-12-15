using FluentAssertions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Domain.Tests.Identity;

public class StandardRolesTests
{
    [Fact]
    public void StandardRoles_ContainOwnerAndWorkerWithValidPermissions()
    {
        StandardRoles.All.Should().BeEquivalentTo(new[] { "Owner", "Worker" });
        StandardRoles.RolePermissions[StandardRoles.Owner].Should().BeEquivalentTo(PermissionCatalog.All);
        StandardRoles.RolePermissions[StandardRoles.Worker]
            .Should().OnlyContain(code => PermissionCatalog.IsValid(code));
    }

    [Fact]
    public void Role_Create_InfersOwnerFlagUnlessSpecified()
    {
        var tenantId = Guid.NewGuid();
        var owner = Role.Create(tenantId, "Owner");
        var worker = Role.Create(tenantId, "Worker");
        var customOwner = Role.Create(tenantId, "CoPartner", isOwner: true);

        owner.IsOwner.Should().BeTrue();
        worker.IsOwner.Should().BeFalse();
        customOwner.IsOwner.Should().BeTrue();
    }
}
