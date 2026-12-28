using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Inventory;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.IntegrationTests;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class PricingResolverTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();

    private Guid _newPhoneId;
    private Guid _usedPhoneId;
    private Guid _accessoryId;
    private Guid _inactivePhoneId;
    private const string PhoneImei = "860111111111111";

    public PricingResolverTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Pricing Test Tenant", subdomain: "prc-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "PB1", "Pricing Branch");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        // 1. Pressure Cooker: product sell price 50000, branch override 52000
        var newPhone = Product.Create(_tenantId, "Prestige Alpha 5L", "Pressure Cooker", 50000m, 40000m, 18m, "76151011");
        db.Products.Add(newPhone);
        _newPhoneId = newPhone.Id;

        var invNewPhone = BranchInventory.Create(_tenantId, _branchId, _newPhoneId);
        invNewPhone.SetSellPriceOverride(52000m);
        invNewPhone.IncreaseStock(10, 40000m);
        db.BranchInventories.Add(invNewPhone);

        // 2. Mixer Grinder: sell price 30000, product purchase price 20000, branch inventory cost 22000
        var usedPhone = Product.Create(_tenantId, "Preethi Grinder 750W", "Mixer Grinder", 30000m, 20000m, 18m, "85094010");
        db.Products.Add(usedPhone);
        _usedPhoneId = usedPhone.Id;

        var invUsedPhone = BranchInventory.Create(_tenantId, _branchId, _usedPhoneId);
        invUsedPhone.IncreaseStock(5, 22000m); // cost price 22000
        db.BranchInventories.Add(invUsedPhone);

        // Serial for Mixer Grinder with purchase price 25000
        var usedImei = InventoryImei.Create(
            _tenantId, _branchId, _usedPhoneId, purchaseId: null,
            imei: PhoneImei, purchaseDate: DateOnly.FromDateTime(DateTime.UtcNow), purchasePrice: 25000m);
        db.InventoryImeis.Add(usedImei);

        // 3. Kitchen Accessories: sell price 999
        var accessory = Product.Create(_tenantId, "Steel Serving Set", "Kitchen Accessories", 999m, 400m, 18m, "73239390");
        db.Products.Add(accessory);
        _accessoryId = accessory.Id;

        var invAcc = BranchInventory.Create(_tenantId, _branchId, _accessoryId);
        invAcc.IncreaseStock(20, 400m);
        db.BranchInventories.Add(invAcc);

        // 4. Inactive Product
        var inactivePhone = Product.Create(_tenantId, "Old Inactive Mixer", "Mixer Grinder", 15000m, 10000m, 18m, "85094010");
        inactivePhone.Deactivate();
        db.Products.Add(inactivePhone);
        _inactivePhoneId = inactivePhone.Id;

        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            DELETE FROM inventory_imeis WHERE tenant_id = @t;
            DELETE FROM inventory_cost_history WHERE tenant_id = @t;
            DELETE FROM branch_inventory WHERE tenant_id = @t;
            DELETE FROM products WHERE tenant_id = @t;
            DELETE FROM branches WHERE tenant_id = @t;
            DELETE FROM tenants WHERE id = @t;";
        cmd.Parameters.AddWithValue("t", _tenantId);
        await cmd.ExecuteNonQueryAsync();
    }

    private class TestAccessScope : IAccessScope
    {
        public Guid TenantId { get; init; }
        public bool HasTenantContext => TenantId != Guid.Empty;
        public Guid UserId { get; init; } = Guid.NewGuid();
        public IReadOnlySet<Guid> BranchIds { get; init; } = new HashSet<Guid>();
        public bool AllBranches => false;
        public IReadOnlySet<string> Permissions => new HashSet<string> { "inventory:manage" };
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;

        public bool HasBranchAccess(Guid branchId) => BranchIds.Contains(branchId);
        public bool HasPermission(string permissionCode) => true;
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    private async Task<(MuhaasibDbContext db, PricingResolver resolver, TestAccessScope scope)> CreateContextAsync()
    {
        var scope = new TestAccessScope
        {
            TenantId = _tenantId,
            UserId = _userId,
            BranchIds = new HashSet<Guid> { _branchId }
        };
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .AddInterceptors(new RlsSessionInterceptor(scope))
            .Options;
        var db = new MuhaasibDbContext(options, scope);
        await db.Database.BeginTransactionAsync();

        var stockService = new InventoryStockService(db, scope);
        var resolver = new PricingResolver(db, scope, stockService);
        return (db, resolver, scope);
    }

    [Fact]
    public async Task Resolve_StandardProduct_UsesBranchOverridePriceAndStandardGst()
    {
        var (db, resolver, _) = await CreateContextAsync();
        await using (db)
        {
            var line = new CheckoutCartLine(_newPhoneId, 1, null, false, null);
            var resolved = await resolver.ResolveAsync(_branchId, line, CancellationToken.None);

            resolved.PricePerUnit.Should().Be(52000m); // Branch override
            resolved.LineTaxable.Should().Be(44067.80m);
            resolved.LineCgst.Should().Be(3966.10m);
            resolved.LineSgst.Should().Be(3966.10m);
            (resolved.LineTaxable + resolved.LineCgst + resolved.LineSgst).Should().Be(52000m);
        }
    }

    [Fact]
    public async Task Resolve_SerializedProductWithImei_SetsImeiCostBasisAndStandardGst()
    {
        var (db, resolver, _) = await CreateContextAsync();
        await using (db)
        {
            var line = new CheckoutCartLine(_usedPhoneId, 1, PhoneImei, false, null);
            var resolved = await resolver.ResolveAsync(_branchId, line, CancellationToken.None);

            resolved.PricePerUnit.Should().Be(30000m);
            resolved.PurchasePriceSnapshot.Should().Be(25000m); // Serial cost 25000 wins over branch cost 22000
            resolved.LineTaxable.Should().Be(25423.73m);
            resolved.LineCgst.Should().Be(2288.14m);
            resolved.LineSgst.Should().Be(2288.13m);
            (resolved.LineTaxable + resolved.LineCgst + resolved.LineSgst).Should().Be(30000m);
        }
    }

    [Fact]
    public async Task Resolve_GiftLine_LineTaxIsZero()
    {
        var (db, resolver, _) = await CreateContextAsync();
        await using (db)
        {
            var line = new CheckoutCartLine(_accessoryId, 1, null, true, null);
            var resolved = await resolver.ResolveAsync(_branchId, line, CancellationToken.None);

            resolved.IsGift.Should().BeTrue();
            resolved.PricePerUnit.Should().Be(999m);
            resolved.LineTaxable.Should().Be(0m);
            resolved.LineCgst.Should().Be(0m);
            resolved.LineSgst.Should().Be(0m);
        }
    }

    [Fact]
    public async Task Resolve_ImeiBelongingToDifferentProduct_ThrowsImeiProductMismatch()
    {
        var (db, resolver, _) = await CreateContextAsync();
        await using (db)
        {
            var line = new CheckoutCartLine(_newPhoneId, 1, PhoneImei, false, null);
            var act = () => resolver.ResolveAsync(_branchId, line, CancellationToken.None);

            await act.Should().ThrowAsync<DomainValidationException>()
                .Where(e => e.Code == "imei_product_mismatch");
        }
    }

    [Fact]
    public async Task Resolve_InactiveProduct_ThrowsProductInactive()
    {
        var (db, resolver, _) = await CreateContextAsync();
        await using (db)
        {
            var line = new CheckoutCartLine(_inactivePhoneId, 1, null, false, null);
            var act = () => resolver.ResolveAsync(_branchId, line, CancellationToken.None);

            await act.Should().ThrowAsync<DomainValidationException>()
                .Where(e => e.Code == "product_inactive");
        }
    }
}
