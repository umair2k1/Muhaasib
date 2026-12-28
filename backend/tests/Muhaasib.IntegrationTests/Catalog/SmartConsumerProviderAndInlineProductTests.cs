using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Application.Purchasing;
using Muhaasib.Application.Purchasing.CreatePurchaseInvoice;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Catalog.BarcodeLookup;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Catalog;

public class SmartConsumerProviderUnitTests
{
    private const string SampleEan13 = "8906191452821";

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastUri = request.RequestUri;
            return Task.FromResult(responder(request));
        }
    }

    private static SmartConsumerProductProvider CreateProvider(StubHandler handler, bool allowFlag = true)
    {
        var http = new HttpClient(handler);
        var opts = Options.Create(new BarcodeLookupOptions { AllowSmartConsumerFeatureFlag = allowFlag });
        return new SmartConsumerProductProvider(http, opts, NullLogger<SmartConsumerProductProvider>.Instance);
    }

    [Fact]
    public async Task LookupAsync_ValidEan13_UsesGtin14_AndNeverAddsIgstCgstSgst()
    {
        const string json = """
        {
          "status": true,
          "data": [
            {
              "brand": "APEX",
              "name": "COZYSIP MUG (APPROX 250ML)",
              "gtin": "8906191452821",
              "category": "Household",
              "sub_category": "Kitchen Appliances",
              "product_country": "India",
              "hs_code": "39241090",
              "igst": "18",
              "cgst": "9",
              "sgst": "9",
              "verified": "0",
              "company_detail": { "name": "FACHARA PLASTECH PRIVATE LIMITED" },
              "weights_and_measures": { "net_weight": "100", "measurement_unit": "g" },
              "mrp": [ { "mrp": "499", "currency": "INR" } ]
            }
          ]
        }
        """;

        var stub = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        var provider = CreateProvider(stub);

        provider.RequiresTenantOptIn.Should().BeTrue();
        var result = await provider.LookupAsync(SampleEan13, CancellationToken.None);

        stub.CallCount.Should().Be(1);
        stub.LastUri!.ToString().Should().Contain("01%2F08906191452821");
        result.Status.Should().Be(ExternalBarcodeLookupStatus.Found);
        var hit = result.Hit;
        hit.Should().NotBeNull();
        hit!.SourceProvider.Should().Be(SmartConsumerProductProvider.ProviderId);
        hit.ProductName.Should().Be("COZYSIP MUG (APPROX 250ML)");
        hit.Brand.Should().Be("APEX");
        hit.CategoryHint.Should().Be("Household");
        hit.SubCategory.Should().Be("Kitchen Appliances");
        hit.Manufacturer.Should().Be("FACHARA PLASTECH PRIVATE LIMITED");
        hit.CountryOfOrigin.Should().Be("India");
        hit.HsnCode.Should().Be("39241090");
        hit.GstRate.Should().Be(18m);
        hit.Mrp.Should().Be(499m);
        hit.IsVerified.Should().BeFalse();
        hit.QuantityLabel.Should().Be("100 g");
    }

    [Fact]
    public async Task LookupAsync_FallsBackToCgstPlusSgst_WhenIgstMissing()
    {
        const string json = """
        {
          "status": true,
          "data": [
            { "name": "Test Flask", "gtin": "08906191452821", "cgst": "9", "sgst": "9" }
          ]
        }
        """;
        var provider = CreateProvider(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));

        var result = await provider.LookupAsync(SampleEan13, CancellationToken.None);
        result.Status.Should().Be(ExternalBarcodeLookupStatus.Found);
        result.Hit!.GstRate.Should().Be(18m);
    }

    [Fact]
    public async Task LookupAsync_RejectsMismatchedGtin_InvalidChecksum_AndHttpErrors()
    {
        var mismatch = CreateProvider(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"status":true,"data":[{"name":"Wrong","gtin":"8901234567890"}]}""", Encoding.UTF8, "application/json")
        }));
        (await mismatch.LookupAsync(SampleEan13, CancellationToken.None)).Status.Should().Be(ExternalBarcodeLookupStatus.NotFound);

        var stub = new StubHandler(_ => throw new HttpRequestException("down"));
        var badChecksum = CreateProvider(stub);
        (await badChecksum.LookupAsync("8906191452820", CancellationToken.None)).Status.Should().Be(ExternalBarcodeLookupStatus.NotFound);
        stub.CallCount.Should().Be(0);

        var serverDown = CreateProvider(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        (await serverDown.LookupAsync(SampleEan13, CancellationToken.None)).Status.Should().Be(ExternalBarcodeLookupStatus.TransientFailure);

        var badJson = CreateProvider(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{not-json", Encoding.UTF8, "application/json")
        }));
        (await badJson.LookupAsync(SampleEan13, CancellationToken.None)).Status.Should().Be(ExternalBarcodeLookupStatus.TransientFailure);
    }
}

[Collection("postgres")]
public class BarcodeLookupAndInlineProductIntegrationTests : IAsyncLifetime
{
    private sealed class FakeProvider(string name, int priority, bool optIn, Func<string, ExternalBarcodeHit?> lookup)
        : IBarcodeLookupProvider
    {
        public int Calls { get; private set; }
        public string ProviderName => name;
        public int Priority => priority;
        public bool IsEnabled => true;
        public bool RequiresTenantOptIn => optIn;

        public Task<ExternalBarcodeLookupResult> LookupAsync(string normalizedBarcode, CancellationToken ct)
        {
            Calls++;
            var hit = lookup(normalizedBarcode);
            return Task.FromResult(hit is not null
                ? ExternalBarcodeLookupResult.Found(hit)
                : ExternalBarcodeLookupResult.NotFound());
        }
    }

    private readonly PostgresTestFixture _fixture;
    private readonly Argon2PasswordHasher _hasher = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _otherTenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();

    private FakeProvider _smartConsumerFake = default!;
    private FakeProvider _openFactsFake = default!;
    private WebApplicationFactory<Program> _factory = default!;
    private HttpClient _client = default!;

    public BarcodeLookupAndInlineProductIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _smartConsumerFake = new FakeProvider(
            SmartConsumerProductProvider.ProviderId,
            priority: 5,
            optIn: true,
            lookup: code => code == "8906191452821"
                ? new ExternalBarcodeHit(
                    SourceProvider: SmartConsumerProductProvider.ProviderId,
                    ProductName: "COZYSIP MUG",
                    Brand: "APEX",
                    CategoryHint: "Household",
                    HsnCode: "39241090",
                    GstRate: 18m,
                    Mrp: 499m,
                    IsVerified: false)
                : null);

        _openFactsFake = new FakeProvider(
            "OPEN_PRODUCTS_FACTS",
            priority: 10,
            optIn: false,
            lookup: code => code == "5449000000996"
                ? new ExternalBarcodeHit("OPEN_PRODUCTS_FACTS", "Core Open Item", Brand: "TestBrand")
                : null);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.ConfigureServices(services =>
            {
                var existing = services.Where(s => s.ServiceType == typeof(IBarcodeLookupProvider)).ToList();
                foreach (var d in existing) services.Remove(d);
                services.AddSingleton<IBarcodeLookupProvider>(_smartConsumerFake);
                services.AddSingleton<IBarcodeLookupProvider>(_openFactsFake);
            });
        });
        _client = _factory.CreateClient();

        var passwordHash = _hasher.Hash("Password123!");
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Inline Tenant", subdomain: "inl-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "IL1", "Inline HQ");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var role = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _ownerRoleId);
        db.Roles.Add(role);

        foreach (var perm in PermissionCatalog.All)
            db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, perm));

        var user = User.Create(_tenantId, "owner@inlinetest.com", passwordHash, "Inline Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _ownerUserId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchId, isDefault: true));
        await db.SaveChangesAsync();

        await db.ExecuteRawSqlAsync(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            new object[] { _ownerUserId, _ownerRoleId },
            CancellationToken.None);

        var device = Device.CreateApprovedBootstrap(
            _tenantId, "dev-inl-1", "Test Device", DevicePlatform.Web, _ownerUserId, TimeProvider.System.GetUtcNow());
        db.Devices.Add(device);
        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();

        var loginResp = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "owner@inlinetest.com",
            password = "Password123!",
            deviceId = "dev-inl-1"
        });
        loginResp.EnsureSuccessStatusCode();
        var loginBody = await loginResp.Content.ReadFromJsonAsync<LoginPayload>();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginBody!.AccessToken);
        _client.DefaultRequestHeaders.Add("X-Device-Id", "dev-inl-1");
        _client.DefaultRequestHeaders.Add("X-Branch-Id", _branchId.ToString());
    }

    public async Task DisposeAsync()
    {
        await using var conn = new Npgsql.NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "DELETE FROM external_barcode_cache WHERE tenant_id = @tId; " +
            "SELECT public.delete_tenant_data_for_restore(@tId); " +
            "DELETE FROM idempotency_keys WHERE tenant_id = @tId; " +
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private sealed record LoginPayload(string AccessToken);

    [Fact]
    public async Task SmartConsumer_DisabledByDefault_OpenProviderIndependent_AndFeatureFlagTogglesOn()
    {
        // Core open provider works independently while Smart Consumer is off (default).
        var openResp = await _client.GetFromJsonAsync<BarcodeLookupResponseDto>("/api/catalog/barcode-lookup/5449000000996");
        openResp!.Found.Should().BeTrue();
        openResp.Source.Should().Be("OPEN_PRODUCTS_FACTS");
        _smartConsumerFake.Calls.Should().Be(0);

        // Smart Consumer barcode misses without invoking Smart Consumer while flag is off.
        var missResp = await _client.GetFromJsonAsync<BarcodeLookupResponseDto>("/api/catalog/barcode-lookup/8906191452821");
        missResp!.Found.Should().BeFalse();
        missResp.Source.Should().Be("OPEN_API_MISS");
        _smartConsumerFake.Calls.Should().Be(0);

        // Enable feature flag via existing settings endpoint (same contract Android toggles).
        var patchResp = await _client.PatchAsJsonAsync("/api/settings/barcode_settings", new
        {
            allowDuplicateBarcodeAcrossVariants = false,
            internalBarcodePrefix = "MHB",
            internalBarcodeFormat = "CODE128",
            enableSmartConsumerLookup = true
        });
        patchResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Stale OPEN_API_MISS cache row must be bypassed when flag is turned on.
        var hitResp = await _client.GetFromJsonAsync<BarcodeLookupResponseDto>("/api/catalog/barcode-lookup/8906191452821");
        hitResp!.Found.Should().BeTrue();
        hitResp.Source.Should().Be(SmartConsumerProductProvider.ProviderId);
        hitResp.HsnCode.Should().Be("39241090");
        hitResp.GstRate.Should().Be(18m);
        hitResp.HsnSuggested.Should().BeFalse();
        hitResp.Mrp.Should().Be(499m);
        hitResp.IsVerified.Should().BeFalse();
        _smartConsumerFake.Calls.Should().Be(1);

        // Verify PostgreSQL RLS tenant isolation on external_barcode_cache directly (bypassing EF query filters).
        await using var conn = new Npgsql.NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var setOther = new Npgsql.NpgsqlCommand($"SELECT set_config('app.tenant_id', '{_otherTenantId}', true)", conn, tx))
            await setOther.ExecuteNonQueryAsync();
        await using (var countOther = new Npgsql.NpgsqlCommand("SELECT COUNT(*) FROM public.external_barcode_cache", conn, tx))
            Convert.ToInt64(await countOther.ExecuteScalarAsync()).Should().Be(0L);
        await using (var setOwner = new Npgsql.NpgsqlCommand($"SELECT set_config('app.tenant_id', '{_tenantId}', true)", conn, tx))
            await setOwner.ExecuteNonQueryAsync();
        await using (var countOwner = new Npgsql.NpgsqlCommand("SELECT COUNT(*) FROM public.external_barcode_cache", conn, tx))
            Convert.ToInt64(await countOwner.ExecuteScalarAsync()).Should().Be(2L);
    }

    [Fact]
    public async Task PurchaseInvoice_InlineProductAutoCreate_RollbackOnDuplicateBarcode_AndCheckoutExchangeDiscount()
    {
        var invCmd = new CreatePurchaseInvoiceCommand(
            PurchaseDate: new DateOnly(2026, 12, 27),
            Lines:
            [
                new PurchaseInvoiceLineInput(
                    ProductId: null,
                    Qty: 2,
                    PurchaseRate: 250m,
                    HsnCode: "39241090",
                    GstRate: 18m,
                    NewProduct: new InlineNewProductInput(
                        Name: "Apex Cozysip Mug",
                        Category: null,
                        SellPrice: 600m,
                        Mrp: 499m,
                        ExchangePrice: 400m,
                        MinimumSellingPrice: 500m,
                        GstRate: 18m,
                        HsnCode: "39241090",
                        Barcode: "8906191452821"))
            ]);

        _client.DefaultRequestHeaders.Remove("Idempotency-Key");
        _client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var createResp = await _client.PostAsJsonAsync("/api/purchases/invoices", invCmd);
        createResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdInv = await createResp.Content.ReadFromJsonAsync<PurchaseInvoiceDto>();
        var productId = createdInv!.Lines[0].ProductId;

        // Second invoice with a new product + duplicate barcode must roll back atomically (no orphaned product).
        var badInvCmd = new CreatePurchaseInvoiceCommand(
            PurchaseDate: new DateOnly(2026, 12, 27),
            Lines:
            [
                new PurchaseInvoiceLineInput(
                    ProductId: null,
                    Qty: 1,
                    PurchaseRate: 100m,
                    NewProduct: new InlineNewProductInput(Name: "Should Rollback Product")),
                new PurchaseInvoiceLineInput(
                    ProductId: null,
                    Qty: 1,
                    PurchaseRate: 100m,
                    NewProduct: new InlineNewProductInput(Name: "Dup Barcode Item", Barcode: "8906191452821"))
            ]);
        _client.DefaultRequestHeaders.Remove("Idempotency-Key");
        _client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var badResp = await _client.PostAsJsonAsync("/api/purchases/invoices", badInvCmd);
        badResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var ownerDb = new MuhaasibDbContext(ownerOpts, new NullAccessScope()))
        {
            (await ownerDb.Products.IgnoreQueryFilters().AnyAsync(p => p.TenantId == _tenantId && p.Name == "Should Rollback Product"))
                .Should().BeFalse();
        }

        // Checkout with Exchange price tier (400 < MSP 500!) + 10% invoice discount -> net 360.
        _client.DefaultRequestHeaders.Remove("Idempotency-Key");
        _client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var checkoutResp = await _client.PostAsJsonAsync("/api/pos/checkout", new CheckoutCommand(
            Lines: [new CheckoutCartLine(productId, 1, null, false, null, PriceTier: PriceTier.Exchange)],
            CustomerId: null,
            WalkInCustomerName: "Walk-in",
            InvoiceDiscount: 0m,
            InvoiceType: "TaxInvoice",
            Payments: [new CheckoutPayment("Cash", 360m)],
            Description: null,
            InvoiceDiscountPercent: 10m));
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var sale = await checkoutResp.Content.ReadFromJsonAsync<CheckoutResult>();
        sale!.GrandTotal.Should().Be(360m);
        sale.Balance.Should().Be(0m);
    }

    private sealed class TestScope(Guid tenantId) : IAccessScope
    {
        public Guid TenantId => tenantId;
        public Guid UserId => Guid.Empty;
        public IReadOnlySet<Guid> BranchIds { get; } = new HashSet<Guid>();
        public bool AllBranches => true;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public int TokenVersion => 0;
        public bool IsOwner => true;
        public bool IsAuthenticated => true;
        public bool HasTenantContext => true;
        public void UseAnonymousTenant(Guid id) { }
        public void UseSystemContext(Guid id) { }
        public bool HasBranchAccess(Guid branchId) => true;
        public bool HasPermission(string permissionCode) => true;
    }
}
