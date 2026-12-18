using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Inventory.Adjustments;
using Muhaasib.Application.Inventory.Transfers.TransferOut;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Tenancy.Branches;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;
using Muhaasib.Provisioning;

namespace Muhaasib.IntegrationTests.Tenancy;

[Collection("postgres")]
public class LocationTypesAndNonShopTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private Guid _shopB01Id;
    private Guid _productId;
    private string _ownerPassword = default!;
    private const string OwnerEmail = "owner@loctest.example";

    public LocationTypesAndNonShopTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Device-Id", "loc-types-device");
    }

    public async Task InitializeAsync()
    {
        var prov = new ProvisioningService(_fixture.OwnerConnectionString);
        var res = await prov.ProvisionAsync(new ProvisionRequest(
            Name: "Location Types Test " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "loc-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Owner User",
            BranchCode: "B01",
            BranchName: "Main Shop"));
        res.Success.Should().BeTrue();

        _tenantId = res.TenantId;
        _shopB01Id = res.BranchId;
        _ownerPassword = res.OwnerPassword;

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());

        var product = Product.Create(_tenantId, "Steel Kadhai", "Cookware", 1500m, 1000m, 12m, "7323");
        _productId = product.Id;
        await db.Products.AddAsync(product);
        await db.BranchInventories.AddAsync(BranchInventory.Create(_tenantId, _shopB01Id, _productId));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_tenantId != Guid.Empty)
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"
                DELETE FROM audit_log WHERE tenant_id = @t;
                DELETE FROM idempotency_keys WHERE tenant_id = @t;
                DELETE FROM invoice_sequences WHERE tenant_id = @t;
                DELETE FROM inventory_transfer_discrepancies WHERE tenant_id = @t;
                DELETE FROM inventory_transfer_receipts WHERE tenant_id = @t;
                DELETE FROM inventory_transfers WHERE tenant_id = @t;
                SELECT public.delete_tenant_data_for_restore(@t);
                DELETE FROM tenants WHERE id = @t;", conn);
            cmd.Parameters.AddWithValue("t", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<string> LoginOwnerAsync()
    {
        var resp = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            email = OwnerEmail,
            password = _ownerPassword,
            tenantId = _tenantId
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task CustomLocationType_CreateUpdateAndUseWithoutMigration_WorksAndProtectsShop()
    {
        var token = await LoginOwnerAsync();

        // 1. Built-in types exist immediately after provisioning
        var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/location-types");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var listResp = await _client.SendAsync(listReq);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var builtIns = await listResp.Content.ReadFromJsonAsync<List<LocationTypeDto>>();
        builtIns.Should().NotBeNull();
        builtIns!.Select(x => x.Code).Should().Contain(new[] { "Shop", "Godown", "HomeStorage" });

        // 2. Built-in Shop cannot be deactivated or lose cash register flag
        var shopDef = builtIns!.First(x => x.Code == "Shop");
        var badShopUpdate = new HttpRequestMessage(HttpMethod.Put, $"/api/location-types/{shopDef.Id}");
        badShopUpdate.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        badShopUpdate.Content = JsonContent.Create(new { name = "Shop", maintainsCashBalance = false, holdsInventory = true, isActive = true });
        var badShopResp = await _client.SendAsync(badShopUpdate);
        badShopResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 3. Create custom location type without migrations
        var createTypeReq = new HttpRequestMessage(HttpMethod.Post, "/api/location-types");
        createTypeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        createTypeReq.Content = JsonContent.Create(new
        {
            code = "SeasonalStall",
            name = "Festival Pop-Up",
            maintainsCashBalance = false,
            holdsInventory = true
        });
        var createTypeResp = await _client.SendAsync(createTypeReq);
        createTypeResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdJson = await createTypeResp.Content.ReadFromJsonAsync<JsonElement>();
        var customTypeId = createdJson.GetProperty("id").GetGuid();

        // 4. Create branch using custom type and toggle capability via PUT /api/location-types/{id}
        var createBranchReq = new HttpRequestMessage(HttpMethod.Post, "/api/branches");
        createBranchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        createBranchReq.Content = JsonContent.Create(new
        {
            code = "FS1",
            name = "Diwali Stall",
            locationTypeId = customTypeId
        });
        var createBranchResp = await _client.SendAsync(createBranchReq);
        createBranchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var branchId = (await createBranchResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Update custom location type -> syncs linked location
        var updateTypeReq = new HttpRequestMessage(HttpMethod.Put, $"/api/location-types/{customTypeId}");
        updateTypeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        updateTypeReq.Content = JsonContent.Create(new
        {
            name = "Festival Pop-Up (Cash Enabled)",
            maintainsCashBalance = true,
            holdsInventory = true,
            isActive = true
        });
        (await _client.SendAsync(updateTypeReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var getBranchReq = new HttpRequestMessage(HttpMethod.Get, $"/api/branches/{branchId}");
        getBranchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var dto = await (await _client.SendAsync(getBranchReq)).Content.ReadFromJsonAsync<BranchDto>();
        dto!.LocationType.Should().Be("SeasonalStall");
        dto.MaintainsCashBalance.Should().BeTrue();
        dto.HoldsInventory.Should().BeTrue();
    }

    [Fact]
    public async Task GodownAndHomeStorage_AllowStockAndTransfers_ButBlockPosCheckout()
    {
        var token = await LoginOwnerAsync();

        // Create Godown GD1 and HomeStorage HS1
        var gd1Id = await CreateLocationAsync(token, "GD1", "Central Godown", LocationTypeCodes.Godown);
        var hs1Id = await CreateLocationAsync(token, "HS1", "Home Annex", LocationTypeCodes.HomeStorage);

        // Adjust stock in at GD1 (non-shop stock location works cleanly!)
        var adjReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/adjustments");
        adjReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        adjReq.Headers.Add(BranchContextMiddleware.HeaderName, gd1Id.ToString());
        adjReq.Content = JsonContent.Create(new AdjustStockCommand(_productId, 12, "Opening godown stock"));
        var adjResp = await _client.SendAsync(adjReq);
        adjResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Transfer stock from GD1 -> HS1 and receive at HS1
        var txOutReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        txOutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        txOutReq.Headers.Add(BranchContextMiddleware.HeaderName, gd1Id.ToString());
        txOutReq.Content = JsonContent.Create(new TransferOutCommand(hs1Id, _productId, 5));
        var txOutResp = await _client.SendAsync(txOutReq);
        txOutResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var transferId = (await txOutResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var rxReq = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive");
        rxReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        rxReq.Headers.Add(BranchContextMiddleware.HeaderName, hs1Id.ToString());
        var rxResp = await _client.SendAsync(rxReq);
        rxResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Attempt POS checkout at Godown -> BLOCKED with 422 non_shop_location_not_allowed
        var checkoutGodownReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout");
        checkoutGodownReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        checkoutGodownReq.Headers.Add(BranchContextMiddleware.HeaderName, gd1Id.ToString());
        checkoutGodownReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        checkoutGodownReq.Content = JsonContent.Create(new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            null,
            "Walk-in",
            0m,
            "TaxInvoice",
            new[] { new CheckoutPayment("Cash", 1500m) },
            null));
        var checkoutGodownResp = await _client.SendAsync(checkoutGodownReq);
        checkoutGodownResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var errJson = await checkoutGodownResp.Content.ReadFromJsonAsync<JsonElement>();
        errJson.GetProperty("code").GetString().Should().Be("non_shop_location_not_allowed");

        // Retail POS checkout at Shop B01 succeeds when stock is present
        var shopAdjReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/adjustments");
        shopAdjReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        shopAdjReq.Headers.Add(BranchContextMiddleware.HeaderName, _shopB01Id.ToString());
        shopAdjReq.Content = JsonContent.Create(new AdjustStockCommand(_productId, 4, "Shop stock"));
        (await _client.SendAsync(shopAdjReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        var checkoutShopReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout");
        checkoutShopReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        checkoutShopReq.Headers.Add(BranchContextMiddleware.HeaderName, _shopB01Id.ToString());
        checkoutShopReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        checkoutShopReq.Content = JsonContent.Create(new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            null,
            "Walk-in",
            0m,
            "TaxInvoice",
            new[] { new CheckoutPayment("Cash", 1500m) },
            null));
        var checkoutShopResp = await _client.SendAsync(checkoutShopReq);
        checkoutShopResp.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);
    }

    [Fact]
    public async Task CashOnlyLocation_BlocksInventoryOps_DisablingHoldsInventoryBlockedInUse_DuplicateCode409_AndInactiveUnchangedTypeEditsSucceed()
    {
        var token = await LoginOwnerAsync();

        // 1. Create CashOnly custom type (maintainsCashBalance: true, holdsInventory: false)
        var createCashTypeReq = new HttpRequestMessage(HttpMethod.Post, "/api/location-types");
        createCashTypeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        createCashTypeReq.Content = JsonContent.Create(new
        {
            code = "CashCounter",
            name = "Cash Collection Counter",
            maintainsCashBalance = true,
            holdsInventory = false
        });
        var createCashTypeResp = await _client.SendAsync(createCashTypeReq);
        createCashTypeResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cashTypeId = (await createCashTypeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 2. Duplicate location type code (case-insensitive) -> 409 location_type_code_taken
        var dupReq = new HttpRequestMessage(HttpMethod.Post, "/api/location-types");
        dupReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        dupReq.Content = JsonContent.Create(new
        {
            code = "cashcounter",
            name = "Duplicate Counter",
            maintainsCashBalance = true,
            holdsInventory = false
        });
        var dupResp = await _client.SendAsync(dupReq);
        dupResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await dupResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("location_type_code_taken");

        // 3. Create branch CC1 using CashCounter and ensure inventory / purchase / transfer ops fail with 422 non_inventory_location_not_allowed
        var cc1Resp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/branches")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { code = "CC1", name = "Cash Counter 1", locationTypeId = cashTypeId })
        });
        cc1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cc1Id = (await cc1Resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Seed stock in Shop B01 so transfer rejection isn't caused by missing source stock
        var shopSeedReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/adjustments");
        shopSeedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        shopSeedReq.Headers.Add(BranchContextMiddleware.HeaderName, _shopB01Id.ToString());
        shopSeedReq.Content = JsonContent.Create(new AdjustStockCommand(_productId, 5, "Seed B01"));
        (await _client.SendAsync(shopSeedReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        var adjCashReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/adjustments");
        adjCashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        adjCashReq.Headers.Add(BranchContextMiddleware.HeaderName, cc1Id.ToString());
        adjCashReq.Content = JsonContent.Create(new AdjustStockCommand(_productId, 1, "Should block"));
        var adjCashResp = await _client.SendAsync(adjCashReq);
        adjCashResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await adjCashResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("non_inventory_location_not_allowed");

        var purchaseCashReq = new HttpRequestMessage(HttpMethod.Post, "/api/purchases");
        purchaseCashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        purchaseCashReq.Headers.Add(BranchContextMiddleware.HeaderName, cc1Id.ToString());
        purchaseCashReq.Content = JsonContent.Create(new StockInCommand(
            _productId, 2, 1000m, null, "Test Supplier", null, null,
            new DateOnly(2026, 12, 15), "SUP-1", null));
        var purchaseCashResp = await _client.SendAsync(purchaseCashReq);
        purchaseCashResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await purchaseCashResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("non_inventory_location_not_allowed");

        var txToCashReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        txToCashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        txToCashReq.Headers.Add(BranchContextMiddleware.HeaderName, _shopB01Id.ToString());
        txToCashReq.Content = JsonContent.Create(new TransferOutCommand(cc1Id, _productId, 1));
        var txToCashResp = await _client.SendAsync(txToCashReq);
        txToCashResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await txToCashResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("non_inventory_location_not_allowed");

        // Retail POS checkout on CashCounter (maintainsCashBalance=true, holdsInventory=false) is also rejected upfront with non_inventory_location_not_allowed
        var checkoutCashOnlyReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout");
        checkoutCashOnlyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        checkoutCashOnlyReq.Headers.Add(BranchContextMiddleware.HeaderName, cc1Id.ToString());
        checkoutCashOnlyReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        checkoutCashOnlyReq.Content = JsonContent.Create(new CheckoutCommand(
            new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
            null, "Walk-in", 0m, "TaxInvoice",
            new[] { new CheckoutPayment("Cash", 1500m) }, null));
        var checkoutCashOnlyResp = await _client.SendAsync(checkoutCashOnlyReq);
        checkoutCashOnlyResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await checkoutCashOnlyResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("non_inventory_location_not_allowed");

        // 4. Disabling HoldsInventory fails with 422 location_holds_inventory_in_use while stock or pending transfers exist
        var annexTypeReq = new HttpRequestMessage(HttpMethod.Post, "/api/location-types");
        annexTypeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        annexTypeReq.Content = JsonContent.Create(new
        {
            code = "AnnexStore",
            name = "Stock Annex",
            maintainsCashBalance = true,
            holdsInventory = true
        });
        var annexTypeResp = await _client.SendAsync(annexTypeReq);
        annexTypeResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var annexTypeId = (await annexTypeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var an1Resp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/branches")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { code = "AN1", name = "Annex 1", locationTypeId = annexTypeId })
        });
        an1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var an1Id = (await an1Resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var an1AdjReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/adjustments");
        an1AdjReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        an1AdjReq.Headers.Add(BranchContextMiddleware.HeaderName, an1Id.ToString());
        an1AdjReq.Content = JsonContent.Create(new AdjustStockCommand(_productId, 2, "Annex stock"));
        (await _client.SendAsync(an1AdjReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Fail disabling via location-type update while stock > 0
        var disableViaTypeReq = new HttpRequestMessage(HttpMethod.Put, $"/api/location-types/{annexTypeId}");
        disableViaTypeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        disableViaTypeReq.Content = JsonContent.Create(new
        {
            name = "Stock Annex",
            maintainsCashBalance = true,
            holdsInventory = false,
            isActive = true
        });
        var disableViaTypeResp = await _client.SendAsync(disableViaTypeReq);
        disableViaTypeResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await disableViaTypeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("location_holds_inventory_in_use");

        // Fail disabling via branch location-type switch while stock > 0
        var switchToCashReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/branches/{an1Id}");
        switchToCashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        switchToCashReq.Content = JsonContent.Create(new
        {
            name = "Annex 1",
            isActive = true,
            locationTypeId = cashTypeId
        });
        var switchToCashResp = await _client.SendAsync(switchToCashReq);
        switchToCashResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await switchToCashResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("location_holds_inventory_in_use");

        // Dispatch all 2 units out of AN1 -> StockQty hits 0, but InTransit transfer still blocks disabling HoldsInventory
        var txOutAllReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers");
        txOutAllReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        txOutAllReq.Headers.Add(BranchContextMiddleware.HeaderName, an1Id.ToString());
        txOutAllReq.Content = JsonContent.Create(new TransferOutCommand(_shopB01Id, _productId, 2));
        (await _client.SendAsync(txOutAllReq)).StatusCode.Should().Be(HttpStatusCode.Created);

        // Destination branch with incoming pending transfers cannot be deactivated either
        var deactivatePendingDestResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"/api/branches/{_shopB01Id}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { name = "Main Shop", isActive = false })
        });
        deactivatePendingDestResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await deactivatePendingDestResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("branch_pending_transfers");

        var disableDuringTransferResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Put, $"/api/location-types/{annexTypeId}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { name = "Stock Annex", maintainsCashBalance = true, holdsInventory = false, isActive = true })
        });
        disableDuringTransferResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await disableDuringTransferResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("location_holds_inventory_in_use");

        // 5. Deactivate custom type, verify it is inactive, then edit branch profile with the same unchanged type and read back updated state
        var deactivateTypeReq = new HttpRequestMessage(HttpMethod.Put, $"/api/location-types/{annexTypeId}");
        deactivateTypeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        deactivateTypeReq.Content = JsonContent.Create(new
        {
            name = "Stock Annex",
            maintainsCashBalance = true,
            holdsInventory = true,
            isActive = false
        });
        (await _client.SendAsync(deactivateTypeReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var typesAfterDeactivateResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/location-types?includeInactive=true")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) }
        });
        typesAfterDeactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var allTypes = await typesAfterDeactivateResp.Content.ReadFromJsonAsync<List<LocationTypeDto>>();
        allTypes!.First(x => x.Id == annexTypeId).IsActive.Should().BeFalse();

        var editBranchSameInactiveTypeReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/branches/{an1Id}");
        editBranchSameInactiveTypeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        editBranchSameInactiveTypeReq.Content = JsonContent.Create(new
        {
            name = "Annex 1 Renamed",
            isActive = true,
            locationTypeId = annexTypeId
        });
        (await _client.SendAsync(editBranchSameInactiveTypeReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var getAn1Resp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/branches/{an1Id}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) }
        });
        getAn1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedAn1 = await getAn1Resp.Content.ReadFromJsonAsync<BranchDto>();
        updatedAn1!.Name.Should().Be("Annex 1 Renamed");
        updatedAn1.LocationTypeId.Should().Be(annexTypeId);

        // 6. Alias equivalence ("home storage" -> "HomeStorage") preserves unchanged inactive type edits
        var hsTypeId = allTypes!.First(x => x.Code == LocationTypeCodes.HomeStorage).Id;
        var hs1Id = await CreateLocationAsync(token, "HS2", "Home Annex Two", LocationTypeCodes.HomeStorage);
        (await _client.SendAsync(new HttpRequestMessage(HttpMethod.Put, $"/api/location-types/{hsTypeId}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { name = "Home Storage", maintainsCashBalance = false, holdsInventory = true, isActive = false })
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var editHsAliasResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"/api/branches/{hs1Id}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { name = "Home Annex Renamed", isActive = true, locationType = "home storage" })
        });
        editHsAliasResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private async Task<Guid> CreateLocationAsync(string token, string code, string name, string locationType)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/branches");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(new
        {
            code,
            name,
            locationType
        });
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task RefundAndVoidAfterInventoryDisabled_RequireActiveInventoryReturnBranch_AndRestoreToIt()
    {
        var token = await LoginOwnerAsync();

        // Create CashOnly custom type (maintainsCashBalance=true, holdsInventory=false)
        var createCashTypeResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/location-types")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new
            {
                code = "CashCounterRet",
                name = "Cash Counter Return Test",
                maintainsCashBalance = true,
                holdsInventory = false
            })
        });
        createCashTypeResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cashTypeId = (await createCashTypeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var godownRefundId = await CreateLocationAsync(token, "GR1", "Return Godown Refund", LocationTypeCodes.Godown);
        var godownVoidId = await CreateLocationAsync(token, "GR2", "Return Godown Void", LocationTypeCodes.Godown);
        var shopRefId = await CreateLocationAsync(token, "SR1", "Shop For Refund", LocationTypeCodes.Shop);
        var shopVoidId = await CreateLocationAsync(token, "SV1", "Shop For Void", LocationTypeCodes.Shop);

        // Stock 2 units in SR1 and 2 units in SV1 so each sale uses 2 lines (paid + gift) of the same ProductId
        foreach (var bid in new[] { shopRefId, shopVoidId })
        {
            var stockInReq = new HttpRequestMessage(HttpMethod.Post, "/api/purchases");
            stockInReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            stockInReq.Headers.Add(BranchContextMiddleware.HeaderName, bid.ToString());
            stockInReq.Content = JsonContent.Create(new StockInCommand(
                _productId, 2, 1000m, null, "Test Supplier", null, null,
                new DateOnly(2026, 12, 15), $"SUP-{bid:N}"[..12], null));
            (await _client.SendAsync(stockInReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Sell all units at SR1 and SV1 (2 lines referencing same ProductId) -> StockQty becomes 0 at both locations
        async Task<(Guid saleId, decimal grandTotal)> SellAllMultiLineAsync(Guid branchId)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add(BranchContextMiddleware.HeaderName, branchId.ToString());
            req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            req.Content = JsonContent.Create(new CheckoutCommand(
                new[]
                {
                    new CheckoutCartLine(_productId, 1, null, false, null),
                    new CheckoutCartLine(_productId, 1, null, true, null)
                },
                null, "Walk-in", 0m, "TaxInvoice",
                new[] { new CheckoutPayment("Cash", 1500m) }, null));
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
            var payload = await resp.Content.ReadFromJsonAsync<JsonElement>();
            return (payload.GetProperty("saleId").GetGuid(), payload.GetProperty("grandTotal").GetDecimal());
        }

        var (refundSaleId, refundTotal) = await SellAllMultiLineAsync(shopRefId);
        var (voidSaleId, _) = await SellAllMultiLineAsync(shopVoidId);

        // Convert both shops to CashOnly (allowed cleanly because StockQty == 0 and no pending transfers)
        foreach (var (bid, bname) in new[] { (shopRefId, "Shop For Refund"), (shopVoidId, "Shop For Void") })
        {
            var switchResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"/api/branches/{bid}")
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
                Content = JsonContent.Create(new { name = bname, isActive = true, locationTypeId = cashTypeId })
            });
            switchResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        // Refund & Void without returnBranchId reject with non_inventory_location_not_allowed (do not strand stock)
        var refundNoTargetResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{refundSaleId}/refund")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { reason = "Customer return", refundAmount = refundTotal })
        });
        refundNoTargetResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await refundNoTargetResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("non_inventory_location_not_allowed");

        var voidNoTargetResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{voidSaleId}/void")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { reason = "Entered in error" })
        });
        voidNoTargetResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await voidNoTargetResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("non_inventory_location_not_allowed");

        // Active inventory-enabled origin sale cannot redirect return stock to another location
        var stockB01Req = new HttpRequestMessage(HttpMethod.Post, "/api/purchases");
        stockB01Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        stockB01Req.Headers.Add(BranchContextMiddleware.HeaderName, _shopB01Id.ToString());
        stockB01Req.Content = JsonContent.Create(new StockInCommand(
            _productId, 2, 1000m, null, "Test Supplier", null, null,
            new DateOnly(2026, 12, 15), "SUP-B01-RED", null));
        (await _client.SendAsync(stockB01Req)).StatusCode.Should().Be(HttpStatusCode.OK);
        var (eligibleSaleId, _) = await SellAllMultiLineAsync(_shopB01Id);

        var redirectBlockedResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{eligibleSaleId}/void")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { reason = "Unauthorized custody shift", returnBranchId = godownVoidId })
        });
        redirectBlockedResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await redirectBlockedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("return_branch_redirect_not_allowed");

        // Refund & Void with multiple lines of the same product restore to fresh Return Godowns without duplicate BranchInventory row errors and preserve purchase cost
        var refundWithTargetResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{refundSaleId}/refund")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { reason = "Customer return", refundAmount = refundTotal, returnBranchId = godownRefundId })
        });
        refundWithTargetResp.StatusCode.Should().Be(HttpStatusCode.OK, await refundWithTargetResp.Content.ReadAsStringAsync());

        var voidWithTargetResp = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{voidSaleId}/void")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new { reason = "Entered in error", returnBranchId = godownVoidId })
        });
        voidWithTargetResp.StatusCode.Should().Be(HttpStatusCode.OK, await voidWithTargetResp.Content.ReadAsStringAsync());

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());

        var shopRefQty = await db.BranchInventories.IgnoreQueryFilters()
            .Where(bi => bi.TenantId == _tenantId && bi.BranchId == shopRefId && bi.ProductId == _productId)
            .Select(bi => bi.StockQty)
            .FirstAsync();
        var shopVoidQty = await db.BranchInventories.IgnoreQueryFilters()
            .Where(bi => bi.TenantId == _tenantId && bi.BranchId == shopVoidId && bi.ProductId == _productId)
            .Select(bi => bi.StockQty)
            .FirstAsync();
        var godownRefundInv = await db.BranchInventories.IgnoreQueryFilters()
            .Where(bi => bi.TenantId == _tenantId && bi.BranchId == godownRefundId && bi.ProductId == _productId)
            .SingleAsync();
        var godownVoidInv = await db.BranchInventories.IgnoreQueryFilters()
            .Where(bi => bi.TenantId == _tenantId && bi.BranchId == godownVoidId && bi.ProductId == _productId)
            .SingleAsync();

        shopRefQty.Should().Be(0);
        shopVoidQty.Should().Be(0);
        godownRefundInv.StockQty.Should().Be(2);
        godownRefundInv.CostPrice.Should().Be(1000m);
        godownVoidInv.StockQty.Should().Be(2);
        godownVoidInv.CostPrice.Should().Be(1000m);
    }
}
