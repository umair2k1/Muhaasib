using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Api.Controllers;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Categories;
using Muhaasib.Application.Catalog.Categories.CreateCategory;
using Muhaasib.Application.Catalog.Products;
using Muhaasib.Application.Catalog.Products.CreateProduct;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Catalog;

[Collection("postgres")]
public class CategoriesAndVariantsTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();

    public CategoriesAndVariantsTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("Password123!");
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Catalog Variant Tenant", subdomain: "cvt-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "CV1", "Catalog HQ");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var role = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _ownerRoleId);
        db.Roles.Add(role);

        foreach (var perm in PermissionCatalog.All)
        {
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));
        }

        var user = User.Create(_tenantId, "owner@cvtest.com", passwordHash, "Owner User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _ownerUserId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchId, isDefault: true));
        await db.SaveChangesAsync();

        await db.ExecuteRawSqlAsync(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            new object[] { _ownerUserId, _ownerRoleId },
            CancellationToken.None);

        var device = Device.CreateApprovedBootstrap(
            _tenantId, "dev-cv-1", "Test Device", DevicePlatform.Web, _ownerUserId, TimeProvider.System.GetUtcNow());
        db.Devices.Add(device);
        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_movements WHERE tenant_id = @tId; " +
            "DELETE FROM purchases WHERE tenant_id = @tId; " +
            "DELETE FROM purchase_invoices WHERE tenant_id = @tId; " +
            "DELETE FROM branch_inventory WHERE tenant_id = @tId; " +
            "DELETE FROM product_variants WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
            "DELETE FROM category_attributes WHERE tenant_id = @tId; " +
            "DELETE FROM product_categories WHERE tenant_id = @tId; " +
            "DELETE FROM user_role_assignments WHERE user_id = @uId; " +
            "DELETE FROM user_branches WHERE user_id = @uId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM refresh_tokens WHERE user_id = @uId; " +
            "DELETE FROM users WHERE id = @uId; " +
            "DELETE FROM role_permissions WHERE role_id = @rId; " +
            "DELETE FROM roles WHERE id = @rId; " +
            "DELETE FROM branches WHERE id = @bId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("uId", _ownerUserId);
        cmd.Parameters.AddWithValue("rId", _ownerRoleId);
        cmd.Parameters.AddWithValue("bId", _branchId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private async Task AuthenticateAsync()
    {
        var resp = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "owner@cvtest.com",
            password = "Password123!",
            deviceId = "dev-cv-1"
        });
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        var token = body.GetProperty("accessToken").GetString()!;
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        _client.DefaultRequestHeaders.Remove("X-Branch-Id");
        _client.DefaultRequestHeaders.Add("X-Branch-Id", _branchId.ToString());
    }

    [Fact]
    public async Task Custom_Category_Attributes_And_MultiVariant_Skus_Should_Work_EndToEnd()
    {
        await AuthenticateAsync();

        // 1. Owner creates a custom category with configurable attributes (zero schema migrations)
        var createCatResp = await _client.PostAsJsonAsync("/api/categories", new CreateCategoryCommand(
            "Pressure Cooker",
            "Kitchen pressure cookers",
            new[]
            {
                new CategoryAttributeInput("brand", "Brand", AttributeDataTypes.Text, IsRequired: true),
                new CategoryAttributeInput("capacity", "Capacity", AttributeDataTypes.Number, IsRequired: true, Unit: "L"),
                new CategoryAttributeInput("material", "Material", AttributeDataTypes.Enum, IsRequired: true,
                    AllowedValues: new[] { "Stainless Steel", "Hard Anodized" })
            }));
        createCatResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var catCreated = await createCatResp.Content.ReadFromJsonAsync<CreatedIdResponse>();
        var categoryId = catCreated!.Id;

        var catDto = await _client.GetFromJsonAsync<CategoryDto>($"/api/categories/{categoryId}");
        catDto.Should().NotBeNull();
        catDto!.Attributes.Should().HaveCount(3);

        // 2. Missing required attribute blocks save with 422
        var invalidProdResp = await _client.PostAsJsonAsync("/api/products", new CreateProductCommand(
            "Prestige Alpha",
            "Pressure Cooker",
            2499m,
            1800m,
            12m,
            "7323",
            CategoryId: categoryId,
            AttributeValues: new Dictionary<string, string?> { ["brand"] = "Prestige" }));
        invalidProdResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await invalidProdResp.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be("missing_required_attribute");

        // 3. Create product with multiple sellable variants & shared product-level brand attribute
        var createProdResp = await _client.PostAsJsonAsync("/api/products", new CreateProductCommand(
            "Prestige Alpha",
            "Pressure Cooker",
            2499m,
            1800m,
            12m,
            "7323",
            CategoryId: categoryId,
            AttributeValues: new Dictionary<string, string?> { ["brand"] = "Prestige" },
            Variants: new[]
            {
                new ProductVariantInput(
                    "PREST-ALPHA-3L",
                    "3L Stainless Steel",
                    2499m,
                    1800m,
                    new Dictionary<string, string?> { ["capacity"] = "3", ["material"] = "stainless steel" },
                    IsDefault: true),
                new ProductVariantInput(
                    "PREST-ALPHA-5L",
                    "5L Hard Anodized",
                    3499m,
                    2500m,
                    new Dictionary<string, string?> { ["capacity"] = "5", ["material"] = "Hard Anodized" })
            }));
        createProdResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var prodCreated = await createProdResp.Content.ReadFromJsonAsync<CreatedIdResponse>();
        var productId = prodCreated!.Id;

        var productDto = await _client.GetFromJsonAsync<ProductDto>($"/api/products/{productId}");
        productDto.Should().NotBeNull();
        productDto!.Variants.Should().HaveCount(2);
        var variant3L = productDto.Variants!.Single(v => v.Sku == "PREST-ALPHA-3L");
        var variant5L = productDto.Variants!.Single(v => v.Sku == "PREST-ALPHA-5L");
        variant3L.AttributeValues["material"].Should().Be("Stainless Steel");
        variant5L.SellPrice.Should().Be(3499m);

        // 4. Filter product list by attribute value & by variant SKU
        var filteredByCapacity = await _client.GetFromJsonAsync<PagedResult<ProductDto>>(
            "/api/products?attributeKey=capacity&attributeValue=5");
        filteredByCapacity!.Items.Should().ContainSingle(p => p.Id == productId);

        var filteredMiss = await _client.GetFromJsonAsync<PagedResult<ProductDto>>(
            "/api/products?attributeKey=capacity&attributeValue=10");
        filteredMiss!.Items.Should().BeEmpty();

        var searchBySku = await _client.GetFromJsonAsync<PagedResult<ProductDto>>(
            "/api/products?search=PREST-ALPHA-3L");
        searchBySku!.Items.Should().ContainSingle(p => p.Id == productId);

        // 5. Independent stock per variant via POST /api/purchases
        var stockIn3L = await _client.PostAsJsonAsync("/api/purchases", new StockInCommand(
            productId, 10, 1800m, null, "Prestige Dist", null, null,
            new DateOnly(2026, 12, 17), "INV-3L", null, variant3L.Id));
        stockIn3L.StatusCode.Should().Be(HttpStatusCode.OK);

        var stockIn5L = await _client.PostAsJsonAsync("/api/purchases", new StockInCommand(
            productId, 4, 2500m, null, "Prestige Dist", null, null,
            new DateOnly(2026, 12, 17), "INV-5L", null, variant5L.Id));
        stockIn5L.StatusCode.Should().Be(HttpStatusCode.OK);

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var verifyDb = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var inv3L = await verifyDb.BranchInventories.IgnoreQueryFilters()
                .SingleAsync(b => b.TenantId == _tenantId && b.BranchId == _branchId && b.ProductVariantId == variant3L.Id);
            var inv5L = await verifyDb.BranchInventories.IgnoreQueryFilters()
                .SingleAsync(b => b.TenantId == _tenantId && b.BranchId == _branchId && b.ProductVariantId == variant5L.Id);
            inv3L.StockQty.Should().Be(10);
            inv5L.StockQty.Should().Be(4);
        }
    }
}
