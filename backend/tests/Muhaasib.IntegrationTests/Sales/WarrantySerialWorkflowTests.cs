using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Sales.Warranties;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class WarrantySerialWorkflowTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _cashierUserId = Guid.NewGuid();
    private readonly Guid _managerUserId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();
    private readonly Guid _serializedProductId = Guid.NewGuid();

    private string _cashierToken = string.Empty;
    private string _managerToken = string.Empty;

    public WarrantySerialWorkflowTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Warranty Tenant", subdomain: "wt-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "WR1", "Warranty Main Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var cashierRoleId = Guid.NewGuid();
        var cashierRole = Role.Create(_tenantId, "Cashier");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(cashierRole, cashierRoleId);
        db.Roles.Add(cashierRole);
        db.RolePermissions.Add(RolePermission.Create(cashierRoleId, PermissionCatalog.PosCheckout));

        var managerRoleId = Guid.NewGuid();
        var managerRole = Role.Create(_tenantId, "Manager");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(managerRole, managerRoleId);
        db.Roles.Add(managerRole);
        db.RolePermissions.Add(RolePermission.Create(managerRoleId, PermissionCatalog.PosCheckout));
        db.RolePermissions.Add(RolePermission.Create(managerRoleId, PermissionCatalog.InventoryManage));
        db.RolePermissions.Add(RolePermission.Create(managerRoleId, PermissionCatalog.SalesVoid));

        var cashierUser = User.Create(_tenantId, "cashier@warranty.test", passwordHash, "Cashier");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(cashierUser, _cashierUserId);
        db.Users.Add(cashierUser);
        db.UserBranches.Add(UserBranch.Create(_cashierUserId, _branchId, isDefault: true));
        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_cashierUserId, cashierRoleId, _branchId));

        var managerUser = User.Create(_tenantId, "manager@warranty.test", passwordHash, "Manager");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(managerUser, _managerUserId);
        db.Users.Add(managerUser);
        db.UserBranches.Add(UserBranch.Create(_managerUserId, _branchId, isDefault: true));
        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_managerUserId, managerRoleId, _branchId));

        var customer = Customer.Create(_tenantId, "Bilal Traders", "9876500011", "Main Road");
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, _customerId);
        db.Customers.Add(customer);

        var product = Product.Create(
            _tenantId, "Inverter AC 1.5T", "Appliances", 42000m, 34000m, 18m, "8415",
            isSerialized: true, warrantyMonths: 24, requiresSerialForWarranty: true);
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(product, _serializedProductId);
        db.Products.Add(product);

        var inv = BranchInventory.Create(_tenantId, _branchId, _serializedProductId);
        inv.IncreaseStock(10, 34000m);
        db.BranchInventories.Add(inv);

        // Pre-scan one IMEI in stock; leave remaining stock without pre-scanned serials
        var inStockImei = InventoryImei.Create(
            _tenantId, _branchId, _serializedProductId, null, "AC-PRESCANNED-001", new DateOnly(2026, 12, 1), 34000m);
        db.InventoryImeis.Add(inStockImei);

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "cashier-dev-1", "Cashier Device", DevicePlatform.Android, _cashierUserId, DateTimeOffset.UtcNow));
        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "manager-dev-1", "Manager Device", DevicePlatform.Android, _managerUserId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();

        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        (_cashierToken, _) = jwtService.IssueAccessToken(
            _cashierUserId, _tenantId, allBranches: false, new[] { _branchId },
            new[] { PermissionCatalog.PosCheckout }, tokenVersion: 1, deviceId: "cashier-dev-1");
        (_managerToken, _) = jwtService.IssueAccessToken(
            _managerUserId, _tenantId, allBranches: false, new[] { _branchId },
            new[] { PermissionCatalog.PosCheckout, PermissionCatalog.InventoryManage, PermissionCatalog.SalesVoid },
            tokenVersion: 1, deviceId: "manager-dev-1");
    }

    private HttpRequestMessage AuthedPost<T>(string url, string token, string deviceId, T body, string? idempotencyKey = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", deviceId);
        if (idempotencyKey is not null) req.Headers.Add("Idempotency-Key", idempotencyKey);
        return req;
    }

    private HttpRequestMessage AuthedGet(string url, string token, string deviceId)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", deviceId);
        return req;
    }

    [Fact]
    public async Task DeferredSerialWorkflow_CoversOptionalCheckout_PendingWarranty_Attach_DoubleSalePrevention_AndMissingReport()
    {
        // 1. Cashier completes sale of serialized product WITHOUT entering serial number
        var checkoutCmd = new CheckoutCommand(
            Lines: new[]
            {
                new CheckoutCartLine(_serializedProductId, 1, Imei: null, IsGift: false, OverridePricePerUnit: null)
            },
            CustomerId: _customerId,
            WalkInCustomerName: null,
            InvoiceDiscount: 0m,
            InvoiceType: InvoiceType.TaxInvoice,
            Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 42000m) },
            Description: "Busy hour sale without serial");

        var checkoutResp = await _client.SendAsync(AuthedPost("/api/pos/checkout", _cashierToken, "cashier-dev-1", checkoutCmd, Guid.NewGuid().ToString()));
        var checkoutBody = await checkoutResp.Content.ReadAsStringAsync();
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Created, checkoutBody);
        var checkoutResult = JsonSerializer.Deserialize<CheckoutResult>(checkoutBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        checkoutResult.Should().NotBeNull();

        // Sale detail shows line flagged AwaitingRegistration
        var saleResp = await _client.SendAsync(AuthedGet($"/api/sales/{checkoutResult!.SaleId}", _cashierToken, "cashier-dev-1"));
        saleResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var saleDetail = await saleResp.Content.ReadFromJsonAsync<SaleDetailDto>();
        saleDetail!.Items.Should().ContainSingle();
        saleDetail.Items[0].SerialStatus.Should().Be(SerialRegistrationStatus.AwaitingRegistration);
        saleDetail.Items[0].Imei.Should().BeNull();

        // 2. Missing-serials report surfaces the pending unit for owners/managers
        var missingResp = await _client.SendAsync(AuthedGet("/api/warranties/missing-serials", _managerToken, "manager-dev-1"));
        missingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var missingPage = await missingResp.Content.ReadFromJsonAsync<PagedResult<WarrantyRegistrationDto>>();
        missingPage!.Items.Should().Contain(x => x.SaleId == checkoutResult.SaleId);
        var reg = missingPage.Items.First(x => x.SaleId == checkoutResult.SaleId);
        reg.SerialStatus.Should().Be(SerialRegistrationStatus.AwaitingRegistration);
        reg.WarrantyStatus.Should().Be(WarrantyStatus.PendingSerial);
        reg.CustomerId.Should().Be(_customerId);

        // 3. Cannot force-complete warranty without serial
        var forceActivateResp = await _client.SendAsync(AuthedPost(
            $"/api/warranties/{reg.Id}/activate",
            _managerToken,
            "manager-dev-1",
            new { },
            Guid.NewGuid().ToString()));
        forceActivateResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var errJson = await forceActivateResp.Content.ReadFromJsonAsync<JsonElement>();
        errJson.GetProperty("code").GetString().Should().Be("serial_required_for_warranty");

        // Unauthorized cashier cannot attach serial (lacks inventory:manage)
        var unauthAttachResp = await _client.SendAsync(AuthedPost(
            $"/api/warranties/{reg.Id}/attach-serial",
            _cashierToken,
            "cashier-dev-1",
            new { SerialNumber = "AC-PRESCANNED-001", ActivateWarranty = true },
            Guid.NewGuid().ToString()));
        unauthAttachResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Manager attaches pre-scanned in-stock serial later
        var attachResp = await _client.SendAsync(AuthedPost(
            $"/api/warranties/{reg.Id}/attach-serial",
            _managerToken,
            "manager-dev-1",
            new { SerialNumber = "AC-PRESCANNED-001", ActivateWarranty = true },
            Guid.NewGuid().ToString()));
        attachResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var attached = await attachResp.Content.ReadFromJsonAsync<WarrantyRegistrationDto>();
        attached!.SerialNumber.Should().Be("AC-PRESCANNED-001");
        attached.SerialStatus.Should().Be(SerialRegistrationStatus.Registered);
        attached.WarrantyStatus.Should().Be(WarrantyStatus.Active);
        attached.SerialRegisteredByUserId.Should().Be(_managerUserId);
        attached.SerialRegisteredAt.Should().NotBeNull();
        attached.WarrantyActivatedByUserId.Should().Be(_managerUserId);
        attached.WarrantyStartDate.Should().NotBeNull();
        attached.WarrantyEndDate.Should().Be(attached.WarrantyStartDate!.Value.AddMonths(24));

        // Sale line now reflects Registered + linked IMEI
        var saleAfterResp = await _client.SendAsync(AuthedGet($"/api/sales/{checkoutResult.SaleId}", _managerToken, "manager-dev-1"));
        var saleAfter = await saleAfterResp.Content.ReadFromJsonAsync<SaleDetailDto>();
        saleAfter!.Items[0].SerialStatus.Should().Be(SerialRegistrationStatus.Registered);
        saleAfter.Items[0].Imei.Should().Be("AC-PRESCANNED-001");

        // Missing-serials report no longer includes this registration
        var missingAfterResp = await _client.SendAsync(AuthedGet("/api/warranties/missing-serials", _managerToken, "manager-dev-1"));
        var missingAfter = await missingAfterResp.Content.ReadFromJsonAsync<PagedResult<WarrantyRegistrationDto>>();
        missingAfter!.Items.Should().NotContain(x => x.Id == reg.Id);

        // 5. Double-sale prevention: selling or attaching AC-PRESCANNED-001 again fails
        var duplicateCheckout = new CheckoutCommand(
            Lines: new[]
            {
                new CheckoutCartLine(_serializedProductId, 1, Imei: "AC-PRESCANNED-001", IsGift: false, OverridePricePerUnit: null)
            },
            CustomerId: _customerId,
            WalkInCustomerName: null,
            InvoiceDiscount: 0m,
            InvoiceType: InvoiceType.TaxInvoice,
            Payments: new[] { new CheckoutPayment(PaymentMode.Cash, 42000m) },
            Description: "Duplicate serial sale attempt");

        var dupResp = await _client.SendAsync(AuthedPost("/api/pos/checkout", _cashierToken, "cashier-dev-1", duplicateCheckout, Guid.NewGuid().ToString()));
        dupResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Also test attaching a non-prescanned serial on a second deferred sale, then blocking reuse
        var sale2Resp = await _client.SendAsync(AuthedPost("/api/pos/checkout", _cashierToken, "cashier-dev-1", checkoutCmd, Guid.NewGuid().ToString()));
        sale2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var sale2 = await sale2Resp.Content.ReadFromJsonAsync<CheckoutResult>();

        var missing2Resp = await _client.SendAsync(AuthedGet("/api/warranties/missing-serials", _managerToken, "manager-dev-1"));
        var missing2 = await missing2Resp.Content.ReadFromJsonAsync<PagedResult<WarrantyRegistrationDto>>();
        var reg2 = missing2!.Items.Single(x => x.SaleId == sale2!.SaleId);

        // Attempting to attach already-sold AC-PRESCANNED-001 to sale2 fails
        var dupAttachResp = await _client.SendAsync(AuthedPost(
            $"/api/warranties/{reg2.Id}/attach-serial",
            _managerToken,
            "manager-dev-1",
            new { SerialNumber = "AC-PRESCANNED-001", ActivateWarranty = true },
            Guid.NewGuid().ToString()));
        dupAttachResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Attaching a serial with NUL byte is rejected cleanly with 400 BadRequest
        var nulAttachResp = await _client.SendAsync(AuthedPost(
            $"/api/warranties/{reg2.Id}/attach-serial",
            _managerToken,
            "manager-dev-1",
            new { SerialNumber = "AC\0BAD", ActivateWarranty = true },
            Guid.NewGuid().ToString()));
        nulAttachResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Attaching a fresh serial not previously in inventory_imeis succeeds & records Sold IMEI
        var freshAttachResp = await _client.SendAsync(AuthedPost(
            $"/api/warranties/{reg2.Id}/attach-serial",
            _managerToken,
            "manager-dev-1",
            new { SerialNumber = "AC-FRESH-999", ActivateWarranty = true },
            Guid.NewGuid().ToString()));
        freshAttachResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT public.delete_tenant_data_for_restore(@t);
            DELETE FROM public.audit_log WHERE tenant_id = @t;
            DELETE FROM public.idempotency_keys WHERE tenant_id = @t;
            DELETE FROM public.tenants WHERE id = @t;";
        cmd.Parameters.AddWithValue("t", _tenantId);
        await cmd.ExecuteNonQueryAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
    }
}
