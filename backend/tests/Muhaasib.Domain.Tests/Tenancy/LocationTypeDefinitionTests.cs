using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Domain.Tests.Tenancy;

public class LocationTypeDefinitionTests
{
    [Fact]
    public void Normalize_ResolvesBuiltInAliasesAndCustomCodes()
    {
        LocationTypeCodes.Normalize("shop").Should().Be(LocationTypeCodes.Shop);
        LocationTypeCodes.Normalize("warehouse").Should().Be(LocationTypeCodes.Godown);
        LocationTypeCodes.Normalize("home storage").Should().Be(LocationTypeCodes.HomeStorage);
        LocationTypeCodes.Normalize("home-storage").Should().Be(LocationTypeCodes.HomeStorage);
        LocationTypeCodes.Normalize("PopUp_Stall1").Should().Be("PopUp_Stall1");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0Invalid")]
    [InlineData("bad space code")]
    public void Normalize_InvalidCode_ThrowsArgumentException(string invalid)
    {
        var act = () => LocationTypeCodes.Normalize(invalid);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_CustomType_WithoutMigrations_SetsCapabilities()
    {
        var tenantId = Guid.NewGuid();
        var def = LocationTypeDefinition.Create(
            tenantId,
            "ExhibitionStall",
            "Trade Fair Stall",
            maintainsCashBalance: true,
            holdsInventory: true,
            isBuiltIn: false);

        def.Code.Should().Be("ExhibitionStall");
        def.Name.Should().Be("Trade Fair Stall");
        def.MaintainsCashBalance.Should().BeTrue();
        def.HoldsInventory.Should().BeTrue();
        def.IsBuiltIn.Should().BeFalse();
        def.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Update_BuiltInShop_RejectsDeactivationOrDisablingCash()
    {
        var shop = LocationTypeDefinition.Create(
            Guid.NewGuid(), LocationTypeCodes.Shop, "Retail Shop",
            maintainsCashBalance: true, holdsInventory: true, isBuiltIn: true);

        var disableCash = () => shop.Update("Retail Shop", maintainsCashBalance: false, holdsInventory: true, isActive: true);
        disableCash.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "builtin_location_type_immutable");

        var deactivate = () => shop.Update("Retail Shop", maintainsCashBalance: true, holdsInventory: true, isActive: false);
        deactivate.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "builtin_location_type_immutable");
    }

    [Fact]
    public void Create_NeitherCashNorInventory_ThrowsDomainValidationException()
    {
        var act = () => LocationTypeDefinition.Create(
            Guid.NewGuid(), "DeadZone", "Dead Zone",
            maintainsCashBalance: false, holdsInventory: false);

        act.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_location_type");
    }

    [Fact]
    public void Branch_LocationTypeDefaultsAndUpdate_SetCashAndInventoryFlags()
    {
        var godown = Branch.Create(Guid.NewGuid(), "GD1", "Central Godown", locationType: LocationTypeCodes.Godown);
        godown.LocationType.Should().Be(LocationTypeCodes.Godown);
        godown.MaintainsCashBalance.Should().BeFalse();
        godown.HoldsInventory.Should().BeTrue();

        godown.UpdateLocationType("PopUpStall", maintainsCashBalance: true, holdsInventory: true, locationTypeId: Guid.NewGuid());
        godown.LocationType.Should().Be("PopUpStall");
        godown.MaintainsCashBalance.Should().BeTrue();
        godown.LocationTypeId.Should().NotBeNull();
    }

    [Theory]
    [InlineData(LocationTypeCodes.Godown, "Godown")]
    [InlineData(LocationTypeCodes.HomeStorage, "Home Storage")]
    public void Update_BuiltInNonShop_RejectsEnablingMaintainsCashBalance(string code, string name)
    {
        var nonShop = LocationTypeDefinition.Create(
            Guid.NewGuid(), code, name,
            maintainsCashBalance: false, holdsInventory: true, isBuiltIn: true);

        var enableCash = () => nonShop.Update(name, maintainsCashBalance: true, holdsInventory: true, isActive: true);
        enableCash.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "builtin_location_type_immutable");
    }
}
