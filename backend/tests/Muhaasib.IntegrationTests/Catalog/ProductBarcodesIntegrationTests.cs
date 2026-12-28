using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Api.Controllers;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Application.Catalog.Products;
using Muhaasib.Application.Catalog.Products.CreateProduct;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Sales.Search;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Catalog;

[Collection("postgres")]
public class ProductBarcodesIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();

    public ProductBarcodesIntegrationTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Barcode Tenant", subdomain: "bc-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "BC1", "Barcode HQ");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var role = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _ownerRoleId);
        db.Roles.Add(role);

        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));

        var user = User.Create(_tenantId, "owner@barcodetest.com", passwordHash, "Barcode Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _ownerUserId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchId, isDefault: true));
        await db.SaveChangesAsync();

        await db.ExecuteRawSqlAsync(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            new object[] { _ownerUserId, _ownerRoleId },
            CancellationToken.None);

        var device = Device.CreateApprovedBootstrap(
            _tenantId, "dev-bc-1", "Test Device", DevicePlatform.Web, _ownerUserId, TimeProvider.System.GetUtcNow());
        db.Devices.Add(device);
        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();

        var loginResp = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "owner@barcodetest.com",
            password = "Password123!",
            deviceId = "dev-bc-1"
        });
        loginResp.EnsureSuccessStatusCode();
        var loginPayload = await loginResp.Content.ReadFromJsonAsync<LoginPayload>();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginPayload!.AccessToken);
        _client.DefaultRequestHeaders.Add("X-Branch-Id", _branchId.ToString());
        _client.DefaultRequestHeaders.Add("X-Device-Id", "dev-bc-1");
    }

    public async Task DisposeAsync()
    {
        await using var conn = new Npgsql.NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM settings WHERE tenant_id = @tId; " +
            "DELETE FROM product_barcodes WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_movements WHERE tenant_id = @tId; " +
            "DELETE FROM purchases WHERE tenant_id = @tId; " +
            "DELETE FROM purchase_invoices WHERE tenant_id = @tId; " +
            "DELETE FROM branch_inventory WHERE tenant_id = @tId; " +
            "DELETE FROM product_variants WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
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

    [Fact]
    public async Task VariantWithManufacturerAndInternalBarcodes_ResolvesFromEither_AndRendersLabelPdf()
    {
        var createResp = await _client.PostAsJsonAsync("/api/products", new CreateProductCommand(
            Name: "Samsung Galaxy A55",
            Category: "Phones",
            SellPrice: 38999m,
            PurchasePrice: 32000m,
            GstRate: 18m,
            HsnCode: "85171300"));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdProduct = await createResp.Content.ReadFromJsonAsync<CreatedIdResponse>();
        var productId = createdProduct!.Id;

        var variants = await _client.GetFromJsonAsync<List<ProductVariantDto>>($"/api/products/{productId}/variants");
        variants.Should().NotBeNullOrEmpty();
        var variantId = variants![0].Id;

        var stockInResp = await _client.PostAsJsonAsync("/api/purchases", new StockInCommand(
            ProductId: productId,
            Qty: 5,
            PurchaseRate: 32000m,
            SupplierId: null,
            SupplierName: "Test Supplier",
            SupplierPhone: null,
            SupplierAddress: null,
            PurchaseDate: DateOnly.FromDateTime(DateTime.UtcNow),
            SupplierInvoiceNo: null,
            Imeis: null,
            ProductVariantId: variantId));
        stockInResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Attach manufacturer barcode
        var mfgEan = InternalBarcodeGenerator.GenerateEan13();
        var addMfgResp = await _client.PostAsJsonAsync(
            $"/api/products/{productId}/variants/{variantId}/barcodes",
            new AddProductBarcodeBody(mfgEan, BarcodeTypes.Manufacturer, BarcodeFormats.Ean13, IsPrimary: true));
        addMfgResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var mfgDto = await addMfgResp.Content.ReadFromJsonAsync<ProductBarcodeDto>();
        mfgDto!.Barcode.Should().Be(mfgEan);

        // Generate internal barcode on same variant
        var genResp = await _client.PostAsJsonAsync(
            $"/api/products/{productId}/variants/{variantId}/barcodes/generate",
            new GenerateInternalBarcodeBody(BarcodeFormats.Code128, IsPrimary: false));
        genResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var internalDto = await genResp.Content.ReadFromJsonAsync<ProductBarcodeDto>();
        internalDto!.BarcodeType.Should().Be(BarcodeTypes.Internal);

        // Resolve via manufacturer barcode
        var mfgLookup = await _client.GetFromJsonAsync<List<PosBarcodeLookupDto>>($"/api/pos/barcode/{Uri.EscapeDataString(mfgEan)}");
        mfgLookup.Should().HaveCount(1);
        mfgLookup![0].ProductVariantId.Should().Be(variantId);
        mfgLookup[0].StockQty.Should().Be(5);

        // Resolve via internal barcode
        var internalLookup = await _client.GetFromJsonAsync<List<PosBarcodeLookupDto>>($"/api/pos/barcode/{Uri.EscapeDataString(internalDto.Barcode)}");
        internalLookup.Should().HaveCount(1);
        internalLookup![0].ProductVariantId.Should().Be(variantId);

        // POS search also finds product by barcode
        var searchResults = await _client.GetFromJsonAsync<List<PosSearchResultDto>>($"/api/pos/search?q={Uri.EscapeDataString(internalDto.Barcode)}");
        searchResults.Should().ContainSingle(r => r.ProductId == productId);

        // Barcode containing '/' resolves cleanly via query-parameter endpoint
        const string slashCode = "MHB/2026/001";
        var addSlashResp = await _client.PostAsJsonAsync(
            $"/api/products/{productId}/variants/{variantId}/barcodes",
            new AddProductBarcodeBody(slashCode, BarcodeTypes.Internal, BarcodeFormats.Code128));
        addSlashResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var slashLookup = await _client.GetFromJsonAsync<List<PosBarcodeLookupDto>>($"/api/pos/barcode?code={Uri.EscapeDataString(slashCode)}");
        slashLookup.Should().ContainSingle(r => r.ProductVariantId == variantId);

        // Label PDF renders cleanly even when shop_profile is a non-object JSON array ([])
        var badProfileResp = await _client.PatchAsJsonAsync("/api/settings/shop_profile", Array.Empty<string>());
        badProfileResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var pdfResp = await _client.GetAsync($"/api/products/{productId}/variants/{variantId}/barcodes/{internalDto.Id}/label?quantity=2");
        pdfResp.StatusCode.Should().Be(HttpStatusCode.OK);
        pdfResp.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        var pdfBytes = await pdfResp.Content.ReadAsByteArrayAsync();
        pdfBytes.Length.Should().BeGreaterThan(500);
        System.Text.Encoding.ASCII.GetString(pdfBytes, 0, 4).Should().Be("%PDF");
    }

    [Fact]
    public async Task DuplicateBarcode_RejectedByDefault_AllowedAcrossVariantsWhenConfigured()
    {
        var p1Resp = await _client.PostAsJsonAsync("/api/products", new CreateProductCommand(
            Name: "Cable Type-C 1m", Category: "Accessories", SellPrice: 299m, PurchasePrice: 120m, GstRate: 18m, HsnCode: null));
        var p1 = (await p1Resp.Content.ReadFromJsonAsync<CreatedIdResponse>())!.Id;
        var v1 = (await _client.GetFromJsonAsync<List<ProductVariantDto>>($"/api/products/{p1}/variants"))![0].Id;

        var p2Resp = await _client.PostAsJsonAsync("/api/products", new CreateProductCommand(
            Name: "Cable Type-C 2m", Category: "Accessories", SellPrice: 399m, PurchasePrice: 160m, GstRate: 18m, HsnCode: null));
        var p2 = (await p2Resp.Content.ReadFromJsonAsync<CreatedIdResponse>())!.Id;
        var v2 = (await _client.GetFromJsonAsync<List<ProductVariantDto>>($"/api/products/{p2}/variants"))![0].Id;

        const string sharedCode = "8901234567890";
        var first = await _client.PostAsJsonAsync(
            $"/api/products/{p1}/variants/{v1}/barcodes",
            new AddProductBarcodeBody(sharedCode, BarcodeTypes.Manufacturer));
        first.StatusCode.Should().Be(HttpStatusCode.Created);

        // Same variant duplicate -> 409
        var sameVariantDup = await _client.PostAsJsonAsync(
            $"/api/products/{p1}/variants/{v1}/barcodes",
            new AddProductBarcodeBody(sharedCode, BarcodeTypes.Manufacturer));
        sameVariantDup.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Different variant duplicate -> 409 by default
        var crossVariantDup = await _client.PostAsJsonAsync(
            $"/api/products/{p2}/variants/{v2}/barcodes",
            new AddProductBarcodeBody(sharedCode, BarcodeTypes.Manufacturer));
        crossVariantDup.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Enable allowDuplicateBarcodeAcrossVariants in barcode_settings
        var patchResp = await _client.PatchAsJsonAsync(
            $"/api/settings/{BarcodeSettingsHelper.SettingKey}",
            new { allowDuplicateBarcodeAcrossVariants = true });
        patchResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Now assigning same barcode to v2 succeeds and lookup returns both
        var allowedCross = await _client.PostAsJsonAsync(
            $"/api/products/{p2}/variants/{v2}/barcodes",
            new AddProductBarcodeBody(sharedCode, BarcodeTypes.Manufacturer));
        allowedCross.StatusCode.Should().Be(HttpStatusCode.Created);

        var lookup = await _client.GetFromJsonAsync<List<PosBarcodeLookupDto>>($"/api/pos/barcode/{sharedCode}");
        lookup.Should().HaveCount(2);
    }

    private sealed record LoginPayload(string AccessToken);
}
