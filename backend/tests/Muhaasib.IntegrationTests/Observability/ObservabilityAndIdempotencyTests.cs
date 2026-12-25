using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.FinanceOps.Expenses.CreateExpense;
using Muhaasib.Application.FinanceOps.Liabilities.CreateLiability;
using Muhaasib.Application.Inventory.Adjustments;
using Muhaasib.Application.Inventory.Transfers.TransferOut;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Platform.Diagnostics;
using Muhaasib.Application.Purchasing.ImportSupplierInvoice;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.RecordPayment;
using Muhaasib.Application.Suppliers.CreateReturn;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Observability;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Observability;

[Collection("postgres")]
public class ObservabilityAndIdempotencyTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantAId = Guid.NewGuid();
    private readonly Guid _tenantBId = Guid.NewGuid();
    private readonly Guid _branchA1Id = Guid.NewGuid();
    private readonly Guid _branchA2Id = Guid.NewGuid();
    private readonly Guid _userAId = Guid.NewGuid();
    private readonly Guid _roleAId = Guid.NewGuid();
    private readonly Guid _supplierAId = Guid.NewGuid();
    private Guid _productAId;

    private const string DeviceA = "android-pos-41a";
    private const string UserEmail = "obs-owner@muhaasib.test";
    private const string UserPassword = "Password123!";

    private static readonly string[] AllPermissions =
    [
        "pos:checkout",
        "sales:void",
        "sales:refund",
        "purchases:manage",
        "expenses:manage",
        "inventory:manage",
        "inventory:adjustments",
        "liabilities:manage",
        "settings:manage"
    ];

    public ObservabilityAndIdempotencyTests(PostgresTestFixture fixture)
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
        var passwordHash = _hasher.Hash(UserPassword);
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenantA = Tenant.Create("Obs Tenant A", subdomain: "obs-a-" + _tenantAId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenantA, _tenantAId);
        db.Tenants.Add(tenantA);

        var tenantB = Tenant.Create("Obs Tenant B", subdomain: "obs-b-" + _tenantBId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenantB, _tenantBId);
        tenantB.Deactivate();
        db.Tenants.Add(tenantB);

        var branch1 = Branch.Create(_tenantAId, "OB1", "Obs Shop 1");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch1, _branchA1Id);
        db.Branches.Add(branch1);

        var branch2 = Branch.Create(_tenantAId, "OB2", "Obs Shop 2");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch2, _branchA2Id);
        db.Branches.Add(branch2);

        var product = Product.Create(_tenantAId, "Hawkins Contura 5L", "Pressure Cookers", 2200m, 1400m, 18m, "73239390");
        db.Products.Add(product);
        _productAId = product.Id;

        var inv1 = BranchInventory.Create(_tenantAId, _branchA1Id, _productAId);
        inv1.IncreaseStock(50, 1400m);
        db.BranchInventories.Add(inv1);

        var supplier = Supplier.Create(_tenantAId, "Hawkins Distributors", "9876543210", "Mumbai", "Cookware", null);
        typeof(Supplier).GetProperty(nameof(Supplier.Id))!.SetValue(supplier, _supplierAId);
        db.Suppliers.Add(supplier);

        foreach (var catName in new[] { "Rent", "Utilities", "Salaries", "Miscellaneous", "Logistics", "Misc" })
        {
            db.ExpenseCategories.Add(Muhaasib.Domain.FinanceOps.ExpenseCategory.Create(_tenantAId, catName));
        }

        var role = Role.Create(_tenantAId, "ObsOwner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleAId);
        db.Roles.Add(role);

        foreach (var perm in AllPermissions)
        {
            db.RolePermissions.Add(RolePermission.Create(_roleAId, perm));
        }

        var user = User.Create(_tenantAId, UserEmail, passwordHash, "Obs Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _userAId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_userAId, _branchA1Id, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_userAId, _branchA2Id, isDefault: false));

        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantAId, DeviceA, "Obs Terminal A", DevicePlatform.Android, _userAId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, NULL);", conn))
        {
            cmd.Parameters.AddWithValue("uId", _userAId);
            cmd.Parameters.AddWithValue("rId", _roleAId);
            await cmd.ExecuteNonQueryAsync();
        }

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT public.delete_tenant_data_for_restore(@tA); " +
            "SELECT public.delete_tenant_data_for_restore(@tB); " +
            "DELETE FROM audit_log WHERE tenant_id IN (@tA, @tB); " +
            "DELETE FROM idempotency_keys WHERE tenant_id IN (@tA, @tB); " +
            "DELETE FROM tenants WHERE id IN (@tA, @tB);", conn);
        cmd.Parameters.AddWithValue("tA", _tenantAId);
        cmd.Parameters.AddWithValue("tB", _tenantBId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken(Guid? tenantId = null, Guid? userId = null, string? deviceId = DeviceA)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwt.IssueAccessToken(
            userId ?? _userAId,
            tenantId ?? _tenantAId,
            allBranches: true,
            branchIds: new[] { _branchA1Id, _branchA2Id },
            permissions: AllPermissions,
            tokenVersion: 1,
            isOwner: true,
            deviceId: deviceId);
        return token;
    }

    private HttpRequestMessage NewAuthedRequest(
        HttpMethod method,
        string url,
        object? body = null,
        string? idempotencyKey = null,
        string? operationId = null,
        Guid? branchId = null,
        string? token = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? IssueToken());
        req.Headers.Add("X-Branch-Id", (branchId ?? _branchA1Id).ToString());
        req.Headers.Add("X-Device-Id", DeviceA);
        if (idempotencyKey is not null)
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }
        if (operationId is not null)
        {
            req.Headers.Add("X-Operation-Id", operationId);
        }
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    [Fact]
    public async Task AuthLifecycle_LoginRefreshLogout_PersistsAuditLogsWithDeviceAndCorrelation()
    {
        var loginOpId = Guid.NewGuid().ToString();
        var loginCorrId = Guid.NewGuid().ToString("D");

        using var loginReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email = UserEmail,
                password = UserPassword,
                tenantId = _tenantAId,
                deviceId = DeviceA
            })
        };
        loginReq.Headers.Add("X-Correlation-ID", loginCorrId);
        loginReq.Headers.Add("X-Operation-Id", loginOpId);

        var loginResp = await _client.SendAsync(loginReq);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        loginResp.Headers.TryGetValues("Set-Cookie", out var setCookies).Should().BeTrue();
        var refreshCookie = setCookies!.First(c => c.StartsWith("muhaasib_refresh_token=", StringComparison.Ordinal));
        var cookieValue = refreshCookie.Split(';')[0];

        var refreshCorrId = Guid.NewGuid().ToString("D");
        using var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshReq.Headers.Add("Cookie", cookieValue);
        refreshReq.Headers.Add("X-Device-Id", DeviceA);
        refreshReq.Headers.Add("X-Correlation-ID", refreshCorrId);

        var refreshResp = await _client.SendAsync(refreshReq);
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshPayload = await refreshResp.Content.ReadFromJsonAsync<JsonElement>();
        var rotatedAccessToken = refreshPayload.GetProperty("accessToken").GetString()!;
        refreshResp.Headers.TryGetValues("Set-Cookie", out var rotatedCookies).Should().BeTrue();
        var rotatedCookieValue = rotatedCookies!.First(c => c.StartsWith("muhaasib_refresh_token=", StringComparison.Ordinal)).Split(';')[0];

        var logoutCorrId = Guid.NewGuid().ToString("D");
        using var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rotatedAccessToken);
        logoutReq.Headers.Add("Cookie", rotatedCookieValue);
        logoutReq.Headers.Add("X-Device-Id", DeviceA);
        logoutReq.Headers.Add("X-Correlation-ID", logoutCorrId);

        var logoutResp = await _client.SendAsync(logoutReq);
        logoutResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var enrollOpId = Guid.NewGuid().ToString();
        using var enrollReq = new HttpRequestMessage(HttpMethod.Post, "/api/devices/enroll")
        {
            Content = JsonContent.Create(new
            {
                email = UserEmail,
                password = UserPassword,
                tenantId = _tenantAId,
                deviceId = "dev-enroll-obs-41",
                friendlyName = "Audit Check Tablet",
                platform = "Android"
            })
        };
        enrollReq.Headers.Add("X-Operation-Id", enrollOpId);

        var enrollResp = await _client.SendAsync(enrollReq);
        enrollResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var logs = await db.AuditLogEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantAId && a.Action.StartsWith("auth."))
            .OrderBy(a => a.OccurredAt)
            .ToListAsync();

        logs.Should().Contain(a =>
            a.Action == "auth.login"
            && a.UserId == _userAId
            && a.DeviceId == DeviceA
            && a.CorrelationId == loginCorrId
            && a.OperationId == loginOpId);

        var enrollmentAudit = await db.AuditLogEntries.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _tenantAId
                && a.Action == "device.enrollment.requested"
                && a.DeviceId == "dev-enroll-obs-41");
        enrollmentAudit.Should().NotBeNull();
        enrollmentAudit!.DeviceId.Should().Be("dev-enroll-obs-41");
        enrollmentAudit.OperationId.Should().Be(enrollOpId);

        logs.Should().Contain(a =>
            a.Action == "auth.refresh"
            && a.UserId == _userAId
            && a.DeviceId == DeviceA
            && a.CorrelationId == refreshCorrId);

        logs.Should().Contain(a =>
            a.Action == "auth.logout"
            && a.UserId == _userAId
            && a.DeviceId == DeviceA
            && a.CorrelationId == logoutCorrId);
    }

    [Fact]
    public async Task CoreFinancialAndInventoryWrites_PersistDeviceIdAndOperationId_AndReplayIdempotently()
    {
        // 1. StockIn (Purchase + InventoryMovement + AuditLogEntry)
        var stockKey = Guid.NewGuid().ToString();
        var stockCmd = new StockInCommand(
            _productAId, 10, 1450m, _supplierAId, null, null, null,
            new DateOnly(2026, 12, 15), "SUP-41-01", null);

        Guid purchaseId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/purchases", stockCmd, stockKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            var res1 = await resp1.Content.ReadFromJsonAsync<StockInResult>();
            purchaseId = res1!.PurchaseId;
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/purchases", stockCmd, stockKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.TryGetValues("Idempotent-Replayed", out var vals).Should().BeTrue();
            vals!.Single().Should().Be("true");
            var res2 = await resp2.Content.ReadFromJsonAsync<StockInResult>();
            res2!.PurchaseId.Should().Be(purchaseId);
        }

        // 2. CreateExpense
        var expenseKey = Guid.NewGuid().ToString();
        var expenseCmd = new CreateExpenseCommand("Shop Electricity", 1200m, "Utilities", new DateOnly(2026, 12, 15), PaymentMode: "Cash");
        Guid expenseId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/expenses", expenseCmd, expenseKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            expenseId = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/expenses", expenseCmd, expenseKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            var replayedId = (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            replayedId.Should().Be(expenseId);
        }

        // 3. TransferOut & ReceiveTransfer
        var transferOutKey = Guid.NewGuid().ToString();
        var transferCmd = new TransferOutCommand(_branchA2Id, _productAId, 4);
        Guid transferId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/inventory/transfers", transferCmd, transferOutKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.Created);
            transferId = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/inventory/transfers", transferCmd, transferOutKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            var replayedId = (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            replayedId.Should().Be(transferId);
        }

        var receiveKey = Guid.NewGuid().ToString();
        using (var req1 = NewAuthedRequest(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive", null, receiveKey, branchId: _branchA2Id))
        {
            (await _client.SendAsync(req1)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, $"/api/inventory/transfers/{transferId}/receive", null, receiveKey, branchId: _branchA2Id))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
        }

        // 4. AdjustStock
        var adjustKey = Guid.NewGuid().ToString();
        var adjustCmd = new AdjustStockCommand(_productAId, -2, "Damaged box");
        decimal adjustedQty;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/inventory/adjustments", adjustCmd, adjustKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            adjustedQty = (await resp1.Content.ReadFromJsonAsync<AdjustStockResult>())!.NewStockQty;
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/inventory/adjustments", adjustCmd, adjustKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp2.Content.ReadFromJsonAsync<AdjustStockResult>())!.NewStockQty.Should().Be(adjustedQty);
        }

        // 5. RecordSupplierTransaction
        var supTxnKey = Guid.NewGuid().ToString();
        var supTxnBody = new { type = "Bill", amount = 5000m, referenceNo = "BILL-41", txnDate = "2026-12-15" };
        Guid supTxnId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, $"/api/suppliers/{_supplierAId}/transactions", supTxnBody, supTxnKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            supTxnId = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, $"/api/suppliers/{_supplierAId}/transactions", supTxnBody, supTxnKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid().Should().Be(supTxnId);
        }

        // 6. CreateSupplierReturn
        var returnKey = Guid.NewGuid().ToString();
        var returnCmd = new CreateSupplierReturnCommand(
            _supplierAId,
            new DateOnly(2026, 12, 15),
            new[] { new ReturnLineInput(_productAId, "Hawkins Contura 5L", 1, 1400m, 1400m) },
            SettlementType.PayableDeduction,
            "Scratch on lid");
        Guid returnId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/supplier-returns", returnCmd, returnKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            returnId = (await resp1.Content.ReadFromJsonAsync<CreateSupplierReturnResult>())!.ReturnId;
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/supplier-returns", returnCmd, returnKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp2.Content.ReadFromJsonAsync<CreateSupplierReturnResult>())!.ReturnId.Should().Be(returnId);
        }

        // 7. Checkout + RecordPayment + RefundSale + VoidSale
        var sale1Key = Guid.NewGuid().ToString();
        var checkout1 = new CheckoutCommand(
            new[] { new CheckoutCartLine(_productAId, 2, null, false, null) },
            null, "Walk-In", 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 1000m) },
            null);

        Guid sale1Id;
        using (var req = NewAuthedRequest(HttpMethod.Post, "/api/pos/checkout", checkout1, sale1Key))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            sale1Id = (await resp.Content.ReadFromJsonAsync<CheckoutResult>())!.SaleId;
        }

        var payKey = Guid.NewGuid().ToString();
        using (var req = NewAuthedRequest(HttpMethod.Post, $"/api/sales/{sale1Id}/payments", new { amount = 500m, paymentMode = PaymentMode.UPI }, payKey))
        {
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var refundKey = Guid.NewGuid().ToString();
        var refundBody = new { saleItemIds = (IReadOnlyList<Guid>?)null, reason = "Returned item", refundAmount = 500m };
        using (var req1 = NewAuthedRequest(HttpMethod.Post, $"/api/sales/{sale1Id}/refund", refundBody, refundKey))
        {
            (await _client.SendAsync(req1)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, $"/api/sales/{sale1Id}/refund", refundBody, refundKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
        }

        var sale2Key = Guid.NewGuid().ToString();
        Guid sale2Id;
        using (var req = NewAuthedRequest(HttpMethod.Post, "/api/pos/checkout", checkout1, sale2Key))
        {
            sale2Id = (await (await _client.SendAsync(req)).Content.ReadFromJsonAsync<CheckoutResult>())!.SaleId;
        }
        var voidKey = Guid.NewGuid().ToString();
        var voidBody = new { reason = "Duplicate order" };
        using (var req1 = NewAuthedRequest(HttpMethod.Post, $"/api/sales/{sale2Id}/void", voidBody, voidKey))
        {
            (await _client.SendAsync(req1)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, $"/api/sales/{sale2Id}/void", voidBody, voidKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
        }

        // 8. Liability + Repayment
        var liabKey = Guid.NewGuid().ToString();
        var liabCmd = new CreateLiabilityCommand("Working Capital Loan", "Loan", "SBI", 50000m, null, null);
        Guid liabId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/liabilities", liabCmd, liabKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.Created);
            liabId = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/liabilities", liabCmd, liabKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid().Should().Be(liabId);
        }

        var repayKey = Guid.NewGuid().ToString();
        var repayBody = new { amount = 10000m, paymentMode = "BankTransfer", paymentDate = "2026-12-15" };
        Guid repayId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, $"/api/liabilities/{liabId}/repayments", repayBody, repayKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            repayId = (await resp1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, $"/api/liabilities/{liabId}/repayments", repayBody, repayKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid().Should().Be(repayId);
        }

        // 9. ImportSupplierInvoice idempotency
        var importKey = Guid.NewGuid().ToString();
        var importCmd = new ImportSupplierInvoiceCommand(
            _supplierAId, "IMP-41", new DateOnly(2026, 12, 15), $"src-{importKey}",
            new[] { new SupplierInvoiceImportLine("Hawkins Contura 5L", "73239390", 3, 1400m, null) });
        Guid batchId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/imports/supplier-invoice", importCmd, importKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            batchId = (await resp1.Content.ReadFromJsonAsync<ImportResult>())!.ImportBatchId;
        }
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/imports/supplier-invoice", importCmd, importKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp2.Content.ReadFromJsonAsync<ImportResult>())!.ImportBatchId.Should().Be(batchId);
        }

        // 10. Payload mismatch with same key returns 409 idempotency_key_reuse
        using (var mismatchReq = NewAuthedRequest(
            HttpMethod.Post, "/api/expenses",
            new CreateExpenseCommand("Different Expense", 999m, "Rent", new DateOnly(2026, 12, 15), PaymentMode: "Cash"),
            expenseKey))
        {
            var mismatchResp = await _client.SendAsync(mismatchReq);
            mismatchResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // 11. Same key + same implicit-branch body on a DIFFERENT X-Branch-Id returns 409 idempotency_key_reuse
        using (var crossBranchReq = NewAuthedRequest(
            HttpMethod.Post, "/api/expenses", expenseCmd, expenseKey, branchId: _branchA2Id))
        {
            var crossBranchResp = await _client.SendAsync(crossBranchReq);
            crossBranchResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // Verify persisted DeviceId and OperationId in PostgreSQL across all entities + no duplicates
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var purchase = await db.Purchases.IgnoreQueryFilters().SingleAsync(p => p.Id == purchaseId);
        purchase.DeviceId.Should().Be(DeviceA);
        purchase.OperationId.Should().Be(stockKey);

        var expense = await db.Expenses.IgnoreQueryFilters().SingleAsync(e => e.Id == expenseId);
        expense.DeviceId.Should().Be(DeviceA);
        expense.OperationId.Should().Be(expenseKey);

        var transfer = await db.InventoryTransfers.IgnoreQueryFilters().SingleAsync(t => t.Id == transferId);
        transfer.DeviceId.Should().Be(DeviceA);
        transfer.OperationId.Should().Be(transferOutKey);
        transfer.ReceivedDeviceId.Should().Be(DeviceA);
        transfer.ReceivedOperationId.Should().Be(receiveKey);

        var supTxn = await db.SupplierTransactions.IgnoreQueryFilters().SingleAsync(t => t.Id == supTxnId);
        supTxn.DeviceId.Should().Be(DeviceA);
        supTxn.OperationId.Should().Be(supTxnKey);

        var supReturn = await db.SupplierReturns.IgnoreQueryFilters().SingleAsync(r => r.Id == returnId);
        supReturn.DeviceId.Should().Be(DeviceA);
        supReturn.OperationId.Should().Be(returnKey);

        var sale1 = await db.Sales.IgnoreQueryFilters().SingleAsync(s => s.Id == sale1Id);
        sale1.DeviceId.Should().Be(DeviceA);
        sale1.OperationId.Should().Be(sale1Key);

        var payments = await db.CustomerPayments.IgnoreQueryFilters().Where(p => p.SaleId == sale1Id).ToListAsync();
        payments.Should().Contain(p => p.DeviceId == DeviceA && p.OperationId == sale1Key);
        payments.Should().Contain(p => p.DeviceId == DeviceA && p.OperationId == payKey);

        var liabPayment = await db.LiabilityPayments.IgnoreQueryFilters().SingleAsync(lp => lp.Id == repayId);
        liabPayment.DeviceId.Should().Be(DeviceA);
        liabPayment.OperationId.Should().Be(repayKey);

        var movements = await db.InventoryMovements.IgnoreQueryFilters()
            .Where(m => m.TenantId == _tenantAId && m.OperationId == adjustKey)
            .ToListAsync();
        movements.Should().HaveCount(1, "replayed adjustment must create exactly 1 movement");
        movements[0].DeviceId.Should().Be(DeviceA);

        var auditEntries = await db.AuditLogEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantAId && a.OperationId == voidKey)
            .ToListAsync();
        auditEntries.Should().HaveCount(1, "replayed void must create exactly 1 audit row");
        auditEntries[0].DeviceId.Should().Be(DeviceA);
    }

    [Fact]
    public async Task StructuredJsonLogs_EmitSection20_2Fields_RedactSecrets_AndIsolateLoggingFaults()
    {
        var capturedLines = new ConcurrentQueue<string>();
        var formatter = new StructuredJsonLogFormatter("1.2.3.4");
        var capturingSink = new CapturingJsonSink(formatter, capturedLines);

        using var logFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<ILogEventSink>(capturingSink);
            });
        });

        using var client = logFactory.CreateClient();
        var corrId = Guid.NewGuid().ToString("D");
        var opId = Guid.NewGuid().ToString();

        // Trigger a request carrying full observability headers + a secret string in an invalid login attempt
        using (var loginReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email = UserEmail,
                password = "WrongSecretPassword!99",
                tenantId = _tenantAId,
                deviceId = DeviceA
            })
        })
        {
            loginReq.Headers.Add("X-Correlation-ID", corrId);
            loginReq.Headers.Add("X-Operation-Id", opId);
            loginReq.Headers.Add("X-App-Version", "2.1.0-android");
            loginReq.Headers.Add("X-Sync-State", "PENDING_SYNC");
            loginReq.Headers.Add("X-Retry-Count", "2");

            var resp = await client.SendAsync(loginReq);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // Trigger an authenticated request
        var authCorrId = Guid.NewGuid().ToString("D");
        var authOpId = Guid.NewGuid().ToString();
        using (var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/expenses"))
        {
            getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken());
            getReq.Headers.Add("X-Device-Id", DeviceA);
            getReq.Headers.Add("X-Correlation-ID", authCorrId);
            getReq.Headers.Add("X-Operation-Id", authOpId);
            getReq.Headers.Add("X-App-Version", "2.1.0-android");
            getReq.Headers.Add("X-Sync-State", "online");
            getReq.Headers.Add("X-Retry-Count", "0");

            var resp = await client.SendAsync(getReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Trigger an authenticated request that throws a DomainException to verify enrichment survives exceptions
        var errCorrId = Guid.NewGuid().ToString("D");
        using (var errReq = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/transfers/{Guid.NewGuid()}/receive"))
        {
            errReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken());
            errReq.Headers.Add("X-Device-Id", DeviceA);
            errReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
            errReq.Headers.Add("X-Correlation-ID", errCorrId);

            var resp = await client.SendAsync(errReq);
            resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // Trigger an unauthenticated request rejected by UseAuthorization()
        var unauthCorrId = Guid.NewGuid().ToString("D");
        using (var unauthReq = new HttpRequestMessage(HttpMethod.Get, "/api/products"))
        {
            unauthReq.Headers.Add("X-Correlation-ID", unauthCorrId);
            var resp = await client.SendAsync(unauthReq);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        var allLines = capturedLines.ToArray();
        allLines.Should().NotBeEmpty();

        // No secrets, passwords, or JWTs anywhere in serialized JSON logs
        foreach (var line in allLines)
        {
            line.Should().NotContain("WrongSecretPassword!99");
            line.Should().NotContain("eyJhbGci");
            using var doc = JsonDocument.Parse(line);
            doc.RootElement.ValueKind.Should().Be(JsonValueKind.Object);
        }

        var parsedEntries = allLines.Select(l => JsonDocument.Parse(l).RootElement).ToList();

        // Verify authenticated request emitted all §20.2 fields
        var authEntry = parsedEntries.FirstOrDefault(e =>
            e.TryGetProperty("correlationId", out var c) && c.GetString() == authCorrId
            && e.TryGetProperty("statusCode", out var sc) && sc.ValueKind == JsonValueKind.Number);
        authEntry.ValueKind.Should().Be(JsonValueKind.Object);
        authEntry.GetProperty("timestamp").GetString().Should().NotBeNullOrWhiteSpace();
        authEntry.GetProperty("severity").GetString().Should().Be("Information");
        authEntry.GetProperty("operationId").GetString().Should().Be(authOpId);
        authEntry.GetProperty("userId").GetString().Should().Be(_userAId.ToString());
        authEntry.GetProperty("deviceId").GetString().Should().Be(DeviceA);
        authEntry.GetProperty("appVersion").GetString().Should().Be("2.1.0-android");
        authEntry.GetProperty("backendVersion").GetString().Should().Be(typeof(Program).Assembly.GetName().Version?.ToString() ?? "1.0.0.0");
        authEntry.GetProperty("module").GetString().Should().Be("Expenses");
        authEntry.GetProperty("action").GetString().Should().Be("List");
        authEntry.GetProperty("endpoint").GetString().Should().Be("/api/expenses");
        authEntry.GetProperty("method").GetString().Should().Be("GET");
        authEntry.GetProperty("statusCode").GetInt32().Should().Be(200);
        authEntry.GetProperty("syncState").GetString().Should().Be("online");
        authEntry.GetProperty("retryCount").GetInt32().Should().Be(0);

        // Verify domain error entry contains errorCode & stackTrace fields
        var failedAuthEntry = parsedEntries.FirstOrDefault(e =>
            e.TryGetProperty("correlationId", out var c) && c.GetString() == corrId
            && e.TryGetProperty("errorCode", out var ec) && ec.GetString() == "invalid_credentials");
        failedAuthEntry.ValueKind.Should().Be(JsonValueKind.Object);
        failedAuthEntry.GetProperty("syncState").GetString().Should().Be("PENDING_SYNC");
        failedAuthEntry.GetProperty("retryCount").GetInt32().Should().Be(2);

        // Verify handled authenticated DomainException keeps Module, Action, UserId, and ErrorCode
        var domainErrLog = parsedEntries.FirstOrDefault(e =>
            e.TryGetProperty("correlationId", out var c) && c.GetString() == errCorrId
            && e.TryGetProperty("errorCode", out var ec) && ec.GetString() == "transfer_not_found");
        domainErrLog.ValueKind.Should().Be(JsonValueKind.Object);
        domainErrLog.GetProperty("module").GetString().Should().Be("Transfers");
        domainErrLog.GetProperty("userId").GetString().Should().Be(_userAId.ToString());

        // Verify unauthenticated 401 authorization rejection is logged with statusCode 401
        var unauthLog = parsedEntries.FirstOrDefault(e =>
            e.TryGetProperty("correlationId", out var c) && c.GetString() == unauthCorrId
            && e.TryGetProperty("statusCode", out var sc) && sc.ValueKind == JsonValueKind.Number);
        unauthLog.ValueKind.Should().Be(JsonValueKind.Object);
        unauthLog.GetProperty("statusCode").GetInt32().Should().Be(401);
        unauthLog.GetProperty("module").GetString().Should().Be("Products");

        // Verify formatter fault isolation (throwing TextWriter never propagates)
        var brokenWriter = new ThrowingTextWriter();
        var act = () => formatter.Format(
            new LogEvent(
                DateTimeOffset.UtcNow,
                LogEventLevel.Error,
                new InvalidOperationException("password=SuperSecret!"),
                MessageTemplate.Empty,
                Array.Empty<LogEventProperty>()),
            brokenWriter);
        act.Should().NotThrow();
    }

    [Fact]
    public async Task ThrowingLoggerDuringCheckout_DoesNotAbortOrRollbackFinancialTransaction()
    {
        var throwingMiddlewareLogger = new ThrowingMiddlewareLogger();
        using var faultyLogFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILogger<Muhaasib.Api.Middleware.ObservabilityEnrichmentMiddleware>>(throwingMiddlewareLogger);
                services.AddSingleton<ILogEventSink>(new CapturingJsonSink(
                    new StructuredJsonLogFormatter(), new ConcurrentQueue<string>(), throwOnEmit: true));
            });
        });

        using var client = faultyLogFactory.CreateClient();
        var checkoutKey = Guid.NewGuid().ToString();
        var checkoutCmd = new CheckoutCommand(
            new[] { new CheckoutCartLine(_productAId, 1, null, false, null) },
            null, "FaultIsolation", 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 2200m) },
            null);

        using var req = NewAuthedRequest(HttpMethod.Post, "/api/pos/checkout", checkoutCmd, checkoutKey);
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        throwingMiddlewareLogger.CallCount.Should().BeGreaterThan(0, "the throwing fake logger must actually be invoked");

        var result = await resp.Content.ReadFromJsonAsync<CheckoutResult>();
        result.Should().NotBeNull();

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());
        var persisted = await db.Sales.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == result!.SaleId);
        persisted.Should().NotBeNull("logging failures must never block or roll back a valid sale");
    }

    [Fact]
    public async Task ClientDiagnosticsUpload_PersistsRedactedReports_EnforcesRlsAndImmutability_AndReplaysIdempotently()
    {
        var uploadKey = Guid.NewGuid().ToString();
        var offlineOpId = Guid.NewGuid().ToString();
        var occurredAt = new DateTimeOffset(2026, 12, 15, 15, 0, 0, TimeSpan.FromHours(5.5));

        var cmd = new UploadClientDiagnosticsCommand(new[]
        {
            new ClientDiagnosticReportItem(
                Severity: "Critical",
                Category: "SyncFailure",
                Module: "Sync",
                Message: "Outbox push failed with Bearer jwt_secret_token_999 and {\"password\":\"Client\\\"Secret\"}",
                OccurredAt: occurredAt,
                Action: "PushCheckout",
                AppVersion: "1.9.0",
                ErrorCode: "network_timeout",
                StackTrace: "at OutboxWorker.sync() refreshToken='rt_leak\\'123'",
                OperationId: offlineOpId,
                SyncState: "FAILED",
                RetryCount: 4,
                MetadataJson: "{\"apiKey\":\"secret_key_val\",\"attempt\":4}",
                BranchId: Guid.NewGuid())
        });

        UploadClientDiagnosticsResult firstResult;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/diagnostics/client-errors", cmd, uploadKey))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            firstResult = (await resp1.Content.ReadFromJsonAsync<UploadClientDiagnosticsResult>())!;
            firstResult.AcceptedCount.Should().Be(1);
            firstResult.ReportIds.Should().HaveCount(1);
        }

        // Replay same Idempotency-Key returns same report IDs without inserting duplicates
        using (var req2 = NewAuthedRequest(HttpMethod.Post, "/api/diagnostics/client-errors", cmd, uploadKey))
        {
            var resp2 = await _client.SendAsync(req2);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
            resp2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            var replayed = await resp2.Content.ReadFromJsonAsync<UploadClientDiagnosticsResult>();
            replayed!.ReportIds.Should().BeEquivalentTo(firstResult.ReportIds);
        }

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var reports = await db.ClientDiagnosticReports.IgnoreQueryFilters()
                .Where(r => r.TenantId == _tenantAId && r.OperationId == offlineOpId)
                .ToListAsync();

            reports.Should().HaveCount(1);
            var report = reports[0];
            report.UserId.Should().Be(_userAId);
            report.DeviceId.Should().Be(DeviceA);
            report.BranchId.Should().Be(_branchA1Id);
            report.Severity.Should().Be(DiagnosticSeverity.Critical);
            report.Message.Should().NotContain("jwt_secret_token_999");
            report.Message.Should().NotContain("Client");
            report.Message.Should().NotContain("Secret");
            report.StackTrace.Should().NotContain("rt_leak");
            report.StackTrace.Should().NotContain("123");
            report.MetadataJson.Should().NotContain("secret_key_val");
            using var metaDoc = JsonDocument.Parse(report.MetadataJson!);
            metaDoc.RootElement.GetProperty("apiKey").GetString().Should().Be("[REDACTED]");
            metaDoc.RootElement.GetProperty("attempt").GetInt32().Should().Be(4);
        }

        // Validation & branch-context checks: null report element, NUL byte in Message, branchless mutation
        using (var nullReportReq = NewAuthedRequest(HttpMethod.Post, "/api/diagnostics/client-errors"))
        {
            nullReportReq.Content = new StringContent("{\"reports\":[null]}", System.Text.Encoding.UTF8, "application/json");
            var nullResp = await _client.SendAsync(nullReportReq);
            nullResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using (var nulCharReq = NewAuthedRequest(HttpMethod.Post, "/api/diagnostics/client-errors",
            new UploadClientDiagnosticsCommand(new[]
            {
                new ClientDiagnosticReportItem("Error", "Crash", "POS", "failure\0detail", DateTimeOffset.UtcNow)
            })))
        {
            var nulResp = await _client.SendAsync(nulCharReq);
            nulResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using (var branchlessReq = new HttpRequestMessage(HttpMethod.Post, "/api/diagnostics/client-errors"))
        {
            branchlessReq.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", IssueToken(userId: Guid.NewGuid(), deviceId: DeviceA));
            branchlessReq.Headers.Add("X-Device-Id", DeviceA);
            branchlessReq.Content = JsonContent.Create(cmd);
            var branchlessResp = await _client.SendAsync(branchlessReq);
            branchlessResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // Verify an all-branches user supplying an unknown X-Branch-Id persists null BranchId rather than poisoning future backups
        var unknownHeaderBranchOpId = Guid.NewGuid().ToString();
        using (var unknownBranchReq = NewAuthedRequest(
            HttpMethod.Post, "/api/diagnostics/client-errors",
            new UploadClientDiagnosticsCommand(new[]
            {
                new ClientDiagnosticReportItem("Error", "Crash", "POS", "unknown header branch check", DateTimeOffset.UtcNow, OperationId: unknownHeaderBranchOpId)
            }),
            branchId: Guid.NewGuid()))
        {
            var resp = await _client.SendAsync(unknownBranchReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        await using (var dbCheck = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var persisted = await dbCheck.ClientDiagnosticReports.IgnoreQueryFilters()
                .SingleAsync(r => r.TenantId == _tenantAId && r.OperationId == unknownHeaderBranchOpId);
            persisted.BranchId.Should().BeNull();
        }

        // Verify Tenant B RLS isolation and storeos_app append-only revocation
        await using var appConn = new NpgsqlConnection(_fixture.AppConnectionString);
        await appConn.OpenAsync();
        await using (var tx = await appConn.BeginTransactionAsync())
        {
            await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tB, true);", appConn, tx))
            {
                setCmd.Parameters.AddWithValue("tB", _tenantBId.ToString());
                await setCmd.ExecuteScalarAsync();
            }

            await using var countCmd = new NpgsqlCommand("SELECT COUNT(*) FROM client_diagnostic_reports;", appConn, tx);
            var tenantBCount = (long)(await countCmd.ExecuteScalarAsync())!;
            tenantBCount.Should().Be(0, "Tenant B must see zero diagnostic reports from Tenant A under RLS");
            await tx.CommitAsync();
        }

        await using (var tx2 = await appConn.BeginTransactionAsync())
        {
            await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tA, true);", appConn, tx2))
            {
                setCmd.Parameters.AddWithValue("tA", _tenantAId.ToString());
                await setCmd.ExecuteScalarAsync();
            }

            await using var delCmd = new NpgsqlCommand("DELETE FROM client_diagnostic_reports;", appConn, tx2);
            var act = async () => await delCmd.ExecuteNonQueryAsync();
            var pgEx = await act.Should().ThrowAsync<PostgresException>();
            pgEx.Which.SqlState.Should().Be("42501", "storeos_app must not be allowed to DELETE diagnostic reports");
        }
    }

    [Fact]
    public async Task BackupRestore_PreservesDiagnosticsAndValidReplayKeys_RejectsInvalidDiagnosticsPreDelete()
    {
        // 1. Pre-backup expense + diagnostic report
        var expKey1 = Guid.NewGuid().ToString();
        var expCmd1 = new CreateExpenseCommand("Pre-Backup Electricity", 1200m, "Utilities", new DateOnly(2026, 12, 15), PaymentMode: "Cash");
        Guid exp1Id;
        using (var req = NewAuthedRequest(HttpMethod.Post, "/api/expenses", expCmd1, expKey1))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            exp1Id = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }

        var diagKey1 = Guid.NewGuid().ToString();
        var diagCmd1 = new UploadClientDiagnosticsCommand(new[]
        {
            new ClientDiagnosticReportItem("Error", "SyncFailure", "Sync", "Pre-backup offline timeout", DateTimeOffset.UtcNow, RetryCount: 1)
        });
        Guid diag1Id;
        using (var req = NewAuthedRequest(HttpMethod.Post, "/api/diagnostics/client-errors", diagCmd1, diagKey1))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            diag1Id = (await resp.Content.ReadFromJsonAsync<UploadClientDiagnosticsResult>())!.ReportIds.Single();
        }

        // 2. Export backup snapshot
        TenantBackupDto backup;
        using (var exportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/export"))
        {
            var exportResp = await _client.SendAsync(exportReq);
            exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
            backup = (await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>())!;
        }

        // 3. Post-backup expense + diagnostic report (must NOT survive valid restore, nor replay afterward)
        var expKey2 = Guid.NewGuid().ToString();
        var expCmd2 = new CreateExpenseCommand("Post-Backup Courier", 450m, "Logistics", new DateOnly(2026, 12, 15), PaymentMode: "Cash");
        Guid exp2Id;
        using (var req = NewAuthedRequest(HttpMethod.Post, "/api/expenses", expCmd2, expKey2))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            exp2Id = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }

        var diagKey2 = Guid.NewGuid().ToString();
        var diagCmd2 = new UploadClientDiagnosticsCommand(new[]
        {
            new ClientDiagnosticReportItem("Warning", "SyncFailure", "Sync", "Post-backup transient warn", DateTimeOffset.UtcNow, RetryCount: 2)
        });
        using (var req = NewAuthedRequest(HttpMethod.Post, "/api/diagnostics/client-errors", diagCmd2, diagKey2))
        {
            var resp = await _client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 4. Reject invalid diagnostic report (negative RetryCount) BEFORE delete_tenant_data_for_restore runs
        var invalidBackup = backup with
        {
            ClientDiagnosticReports = new object[]
            {
                new BackupClientDiagnosticReportDto(
                    Guid.NewGuid(), _tenantAId, _branchA1Id, _userAId, DeviceA, null, null,
                    "Error", "Crash", "POS", null, null, null, "bad retry", null, null, -1, null,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)
            }
        };
        using (var badImportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", invalidBackup, Guid.NewGuid().ToString()))
        {
            var badResp = await _client.SendAsync(badImportReq);
            badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var importResult = await badResp.Content.ReadFromJsonAsync<ImportResultDto>();
            importResult!.Success.Should().BeFalse();
            importResult.ErrorMessage.Should().Contain("invalid_retry_count");
        }

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            (await db.Expenses.IgnoreQueryFilters().AnyAsync(e => e.Id == exp2Id))
                .Should().BeTrue("failed pre-delete validation must leave post-backup tenant data intact");
        }

        // 5. Perform valid restore (also include an orphan idempotency key whose expense is absent from the snapshot)
        var orphanKey = Guid.NewGuid().ToString();
        var missingExpenseId = Guid.NewGuid();
        var restoreBackup = backup with
        {
            IdempotencyKeys = (backup.IdempotencyKeys ?? Array.Empty<object>())
                .Append(new BackupIdempotencyKeyDto(
                    _tenantAId,
                    _userAId,
                    orphanKey,
                    "expenses.create",
                    "DEADBEEF",
                    200,
                    JsonSerializer.Serialize(missingExpenseId),
                    DateTimeOffset.UtcNow))
                .ToArray()
        };

        using (var goodImportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", restoreBackup, Guid.NewGuid().ToString()))
        {
            var goodResp = await _client.SendAsync(goodImportReq);
            goodResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var importResult = await goodResp.Content.ReadFromJsonAsync<ImportResultDto>();
            importResult!.Success.Should().BeTrue();
        }

        // 6. Verify restored snapshot state: pre-backup entities & replay keys kept; post-backup & orphan deleted
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            (await db.Expenses.IgnoreQueryFilters().AnyAsync(e => e.Id == exp1Id)).Should().BeTrue();
            (await db.Expenses.IgnoreQueryFilters().AnyAsync(e => e.Id == exp2Id)).Should().BeFalse();
            (await db.ClientDiagnosticReports.IgnoreQueryFilters().AnyAsync(r => r.Id == diag1Id)).Should().BeTrue();
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == expKey1)).Should().BeTrue();
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == expKey2)).Should().BeFalse();
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == diagKey2)).Should().BeFalse();
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == orphanKey)).Should().BeFalse(
                "stored responses referencing records absent from the snapshot must not be restored");
        }

        // Retrying pre-backup expense key after restore replays original result without duplicating
        using (var replayExp = NewAuthedRequest(HttpMethod.Post, "/api/expenses", expCmd1, expKey1))
        {
            var resp = await _client.SendAsync(replayExp);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            resp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid().Should().Be(exp1Id);
        }

        // Retrying pre-backup diagnostic key after restore replays original report ID
        using (var replayDiag = NewAuthedRequest(HttpMethod.Post, "/api/diagnostics/client-errors", diagCmd1, diagKey1))
        {
            var resp = await _client.SendAsync(replayDiag);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            resp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await resp.Content.ReadFromJsonAsync<UploadClientDiagnosticsResult>())!.ReportIds.Should().ContainSingle(id => id == diag1Id);
        }
    }

    [Fact]
    public async Task PreUpgradeBodyOnlyIdempotencyKey_ReplaysOnMatchingBranch_AndConflictsOnDifferentBranch()
    {
        var legacyKey = Guid.NewGuid().ToString();
        var checkoutCmd = new CheckoutCommand(
            new[] { new CheckoutCartLine(_productAId, 1, null, false, null) },
            null, "LegacyUpgrade", 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 2200m) },
            "Legacy upgrade test");

        Guid saleId;
        using (var req1 = NewAuthedRequest(HttpMethod.Post, "/api/pos/checkout", checkoutCmd, legacyKey, branchId: _branchA1Id))
        {
            var resp1 = await _client.SendAsync(req1);
            resp1.StatusCode.Should().Be(HttpStatusCode.Created);
            saleId = (await resp1.Content.ReadFromJsonAsync<CheckoutResult>())!.SaleId;
        }

        // Simulate pre-upgrade row whose request_hash equals SHA256(request only) without BranchId
        var legacyCmdWithKey = checkoutCmd with { IdempotencyKey = legacyKey };
        var legacyHash = Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(legacyCmdWithKey, new JsonSerializerOptions(JsonSerializerDefaults.Web))));

        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "UPDATE idempotency_keys SET request_hash = @h WHERE tenant_id = @t AND user_id = @u AND endpoint = 'pos.checkout' AND key = @k;",
                conn);
            cmd.Parameters.AddWithValue("h", legacyHash);
            cmd.Parameters.AddWithValue("t", _tenantAId);
            cmd.Parameters.AddWithValue("u", _userAId);
            cmd.Parameters.AddWithValue("k", legacyKey);
            (await cmd.ExecuteNonQueryAsync()).Should().Be(1);
        }

        // Retrying on original branch replays saved CheckoutResult (not 409)
        using (var replayReq = NewAuthedRequest(HttpMethod.Post, "/api/pos/checkout", checkoutCmd, legacyKey, branchId: _branchA1Id))
        {
            var replayResp = await _client.SendAsync(replayReq);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
            replayResp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await replayResp.Content.ReadFromJsonAsync<CheckoutResult>())!.SaleId.Should().Be(saleId);
        }

        // Retrying same pre-upgrade key on a DIFFERENT branch still returns 409 idempotency_key_reuse
        using (var crossBranchReq = NewAuthedRequest(HttpMethod.Post, "/api/pos/checkout", checkoutCmd, legacyKey, branchId: _branchA2Id))
        {
            var crossResp = await _client.SendAsync(crossBranchReq);
            crossResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
    }

    [Fact]
    public async Task BackupRestore_RejectsMalformedIdempotencyKeysPreDelete_AndHandlesLegacyOmittedAndOperationEvidence()
    {
        // 1. Create an active sale + estimate conversion + un-reconciled product/sale controls
        var estReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/estimate")
        {
            Content = JsonContent.Create(new
            {
                lines = new[] { new CheckoutCartLine(_productAId, 1, null, false, null) },
                customerId = (Guid?)null,
                walkInCustomerName = "Est Cust",
                invoiceDiscount = 0m,
                payments = Array.Empty<CheckoutPayment>(),
                description = (string?)null
            })
        };
        estReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken());
        estReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        estReq.Headers.Add("X-Device-Id", DeviceA);
        var estResp = await _client.SendAsync(estReq);
        estResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var estId = (await estResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();

        var convKey = Guid.NewGuid().ToString();
        var convBody = new { payments = new[] { new CheckoutPayment(PaymentMode.Cash, 2200m) } };
        Guid convertedSaleId;
        using (var cReq = NewAuthedRequest(HttpMethod.Post, $"/api/pos/estimate/{estId}/convert", convBody, convKey))
        {
            var cResp = await _client.SendAsync(cReq);
            cResp.StatusCode.Should().Be(HttpStatusCode.Created);
            convertedSaleId = (await cResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
        }

        // Submit stock adjustment and partial walk-in refund with DISTINCT Idempotency-Key != X-Operation-Id
        var distinctAdjKey = Guid.NewGuid().ToString();
        var distinctAdjOpId = "op-adj-" + Guid.NewGuid().ToString("N")[..12];
        var adjBody = new AdjustStockCommand(_productAId, 2, "Cycle count correction");
        decimal postAdjStock;
        using (var adjReq = NewAuthedRequest(HttpMethod.Post, "/api/inventory/adjustments", adjBody, distinctAdjKey, distinctAdjOpId))
        {
            var adjResp = await _client.SendAsync(adjReq);
            adjResp.StatusCode.Should().Be(HttpStatusCode.OK);
            postAdjStock = (await adjResp.Content.ReadFromJsonAsync<AdjustStockResult>())!.NewStockQty;
        }

        // Walk-in 2-line sale -> partial refund on 1 line (Sale remains Active with no customer ledger credit)
        var twoLineCheckoutKey = Guid.NewGuid().ToString();
        var twoLineCmd = new CheckoutCommand(
            new[]
            {
                new CheckoutCartLine(_productAId, 1, null, false, null),
                new CheckoutCartLine(_productAId, 1, null, false, null)
            },
            null, "WalkInPartial", 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 4400m) },
            null);
        Guid partialSaleId;
        using (var sReq = NewAuthedRequest(HttpMethod.Post, "/api/pos/checkout", twoLineCmd, twoLineCheckoutKey))
        {
            var sResp = await _client.SendAsync(sReq);
            sResp.StatusCode.Should().Be(HttpStatusCode.Created);
            partialSaleId = (await sResp.Content.ReadFromJsonAsync<CheckoutResult>())!.SaleId;
        }

        Guid firstLineItemId;
        Guid secondLineItemId;
        var preOptions = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var dbPre = new MuhaasibDbContext(preOptions, new NullAccessScope()))
        {
            var lineIds = await dbPre.SaleItems.IgnoreQueryFilters()
                .Where(si => si.SaleId == partialSaleId)
                .OrderBy(si => si.Id)
                .Select(si => si.Id)
                .ToListAsync();
            firstLineItemId = lineIds[0];
            secondLineItemId = lineIds[1];
        }

        var distinctRefKey = Guid.NewGuid().ToString();
        var distinctRefOpId = "op-ref-" + Guid.NewGuid().ToString("N")[..12];
        var partialRefundBody = new { reason = "1 unit returned", refundAmount = 2200m, saleItemIds = new[] { firstLineItemId } };
        using (var refReq = NewAuthedRequest(HttpMethod.Post, $"/api/sales/{partialSaleId}/refund", partialRefundBody, distinctRefKey, distinctRefOpId))
        {
            var refResp = await _client.SendAsync(refReq);
            refResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Export v2 backup containing the converted sale & replay key
        TenantBackupDto backupWithKeys;
        using (var expReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/export"))
        {
            var expResp = await _client.SendAsync(expReq);
            expResp.StatusCode.Should().Be(HttpStatusCode.OK);
            backupWithKeys = (await expResp.Content.ReadFromJsonAsync<TenantBackupDto>())!;
        }

        // 2. Malformed idempotencyKeys ([null]) returns 400 BEFORE deleting existing data
        var malformedBackup = backupWithKeys with { IdempotencyKeys = new object[] { null! } };
        using (var badReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", malformedBackup, Guid.NewGuid().ToString()))
        {
            var badResp = await _client.SendAsync(badReq);
            badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var badRes = await badResp.Content.ReadFromJsonAsync<ImportResultDto>();
            badRes!.Success.Should().BeFalse();
        }

        // 3. Inject unverified inventory.adjust (wrong operationId) and sales.refund (active sale with no refund evidence)
        var ghostAdjKey = Guid.NewGuid().ToString();
        var ghostRefundKey = Guid.NewGuid().ToString();
        var backupWithGhostKeys = backupWithKeys with
        {
            IdempotencyKeys = (backupWithKeys.IdempotencyKeys ?? Array.Empty<object>())
                .Append(new BackupIdempotencyKeyDto(_tenantAId, _userAId, ghostAdjKey, $"inventory.adjust:{_productAId}", "H1", 200, "{\"newStockQty\":99}", DateTimeOffset.UtcNow))
                .Append(new BackupIdempotencyKeyDto(_tenantAId, _userAId, ghostRefundKey, $"sales.refund:{convertedSaleId}", "H2", 200, "{}", DateTimeOffset.UtcNow))
                .ToArray()
        };

        using (var goodReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", backupWithGhostKeys, Guid.NewGuid().ToString()))
        {
            var goodResp = await _client.SendAsync(goodReq);
            goodResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == convKey))
                .Should().BeTrue("pos.estimate.convert uses newSaleId and convertedSaleId exists in snapshot");
            var restoredAdjKey = await db.IdempotencyRecords.IgnoreQueryFilters()
                .FirstOrDefaultAsync(ik => ik.TenantId == _tenantAId && ik.Key == distinctAdjKey);
            restoredAdjKey.Should().NotBeNull("inventory.adjust with distinct X-Operation-Id must retain its replay key");
            restoredAdjKey!.OperationId.Should().Be(distinctAdjOpId);
            var restoredRefKey = await db.IdempotencyRecords.IgnoreQueryFilters()
                .FirstOrDefaultAsync(ik => ik.TenantId == _tenantAId && ik.Key == distinctRefKey);
            restoredRefKey.Should().NotBeNull("partial walk-in sales.refund with distinct X-Operation-Id must retain its replay key");
            restoredRefKey!.OperationId.Should().Be(distinctRefOpId);
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == ghostAdjKey))
                .Should().BeFalse("inventory.adjust without matching adjustment movement operation must not be restored");
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == ghostRefundKey))
                .Should().BeFalse("sales.refund without refund evidence must not be restored");
        }

        // Retrying the adjustment after restore with Idempotency-Key + distinct X-Operation-Id replays without adding +2 again
        using (var replayAdjReq = NewAuthedRequest(HttpMethod.Post, "/api/inventory/adjustments", adjBody, distinctAdjKey, distinctAdjOpId))
        {
            var replayAdjResp = await _client.SendAsync(replayAdjReq);
            replayAdjResp.StatusCode.Should().Be(HttpStatusCode.OK);
            replayAdjResp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            (await replayAdjResp.Content.ReadFromJsonAsync<AdjustStockResult>())!.NewStockQty.Should().Be(postAdjStock);
        }

        // 4. Pre-upgrade v2 backup omitting idempotencyKeys (null) preserves eligible live replay keys (convKey) while dropping post-backup ones
        // Including post-backup adjustment/refund keys that SHARE the same X-Operation-Id as pre-backup operations
        var postExpKey = Guid.NewGuid().ToString();
        using (var postReq = NewAuthedRequest(HttpMethod.Post, "/api/expenses",
            new CreateExpenseCommand("Post-Backup", 50m, "Misc", new DateOnly(2026, 12, 15), PaymentMode: "Cash"), postExpKey))
        {
            (await _client.SendAsync(postReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var postAdjKey2 = Guid.NewGuid().ToString();
        var postAdjBody2 = new AdjustStockCommand(_productAId, 5, "Post-backup adjustment sharing op id");
        using (var postAdjReq2 = NewAuthedRequest(HttpMethod.Post, "/api/inventory/adjustments", postAdjBody2, postAdjKey2, distinctAdjOpId))
        {
            (await _client.SendAsync(postAdjReq2)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var postRefKey2 = Guid.NewGuid().ToString();
        var postRefBody2 = new { reason = "2nd unit returned post-backup", refundAmount = 2200m, saleItemIds = new[] { secondLineItemId } };
        using (var postRefReq2 = NewAuthedRequest(HttpMethod.Post, $"/api/sales/{partialSaleId}/refund", postRefBody2, postRefKey2, distinctRefOpId))
        {
            (await _client.SendAsync(postRefReq2)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var omittedKeysBackup = backupWithKeys with { ClientDiagnosticReports = null, IdempotencyKeys = null };
        var legacyImportKey = Guid.NewGuid().ToString();
        using (var legacyImpReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", omittedKeysBackup, legacyImportKey))
        {
            var resp = await _client.SendAsync(legacyImpReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == convKey))
                .Should().BeTrue("omitted IdempotencyKeys (pre-upgrade backup) must preserve eligible live keys");
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == distinctAdjKey))
                .Should().BeTrue("pre-backup adjustment key whose movement survived must stay");
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == distinctRefKey))
                .Should().BeTrue("pre-backup partial refund key whose movement survived must stay");
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == postExpKey))
                .Should().BeFalse("post-backup keys must not survive pre-upgrade restore");
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == postAdjKey2))
                .Should().BeFalse("post-backup adjustment sharing X-Operation-Id must be discarded when its movement was removed");
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == postRefKey2))
                .Should().BeFalse("post-backup partial refund sharing X-Operation-Id must be discarded when its movement was removed");
        }

        // Retrying the discarded postAdjKey2 after restore must execute +5 cleanly instead of skipping via shared X-Operation-Id
        using (var retryPostAdj = NewAuthedRequest(HttpMethod.Post, "/api/inventory/adjustments", postAdjBody2, postAdjKey2, distinctAdjOpId))
        {
            var retryAdjResp = await _client.SendAsync(retryPostAdj);
            retryAdjResp.StatusCode.Should().Be(HttpStatusCode.OK);
            retryAdjResp.Headers.Contains("Idempotent-Replayed").Should().BeFalse();
            (await retryAdjResp.Content.ReadFromJsonAsync<AdjustStockResult>())!.NewStockQty.Should().Be(postAdjStock + 4);
        }

        // Verify legacy tenant.import key replay works even when ClientDiagnosticReports/IdempotencyKeys are null (omitted in pre-upgrade payload)
        var legacyImportCmd = new ImportTenantDataCommand(omittedKeysBackup) { IdempotencyKey = legacyImportKey };
        var preUpgradeImportHash = Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(legacyImportCmd, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "UPDATE idempotency_keys SET request_hash = @h WHERE tenant_id = @t AND user_id = @u AND endpoint = 'tenant.import' AND key = @k;",
                conn);
            cmd.Parameters.AddWithValue("h", preUpgradeImportHash);
            cmd.Parameters.AddWithValue("t", _tenantAId);
            cmd.Parameters.AddWithValue("u", _userAId);
            cmd.Parameters.AddWithValue("k", legacyImportKey);
            (await cmd.ExecuteNonQueryAsync()).Should().Be(1);
        }

        using (var retryImportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", omittedKeysBackup, legacyImportKey, branchId: _branchA2Id))
        {
            var retryResp = await _client.SendAsync(retryImportReq);
            retryResp.StatusCode.Should().Be(HttpStatusCode.OK);
            retryResp.Headers.Contains("Idempotency-Replayed").Should().BeTrue();
        }

        // 5. Explicit empty IdempotencyKeys ([]) must clear replay keys rather than preserving live ones
        var emptyKeysBackup = backupWithKeys with { IdempotencyKeys = Array.Empty<object>() };
        using (var emptyImpReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", emptyKeysBackup, Guid.NewGuid().ToString()))
        {
            (await _client.SendAsync(emptyImpReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            (await db.IdempotencyRecords.IgnoreQueryFilters().AnyAsync(ik => ik.TenantId == _tenantAId && ik.Key == convKey))
                .Should().BeFalse("explicit empty IdempotencyKeys must clear replay keys");
        }
    }

    [Fact]
    public async Task TransactionRollbackBeforeRetry_ExcludesFailedAttemptMovementIdsFromEffectRef()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        // Authenticate the scoped HttpContext BEFORE resolving HttpAccessScope/DbContext/stock service
        var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[]
        {
            new System.Security.Claims.Claim("sub", _userAId.ToString()),
            new System.Security.Claims.Claim("tenant_id", _tenantAId.ToString()),
            new System.Security.Claims.Claim("device_id", DeviceA),
            new System.Security.Claims.Claim("all_branches", "true")
        }, "Test"));
        var httpAccessor = sp.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        httpAccessor.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = principal };

        var accessScope = sp.GetRequiredService<IAccessScope>();
        var branchCtx = sp.GetRequiredService<Muhaasib.Infrastructure.Security.MutableBranchContext>();
        var db = sp.GetRequiredService<MuhaasibDbContext>();
        var stockService = sp.GetRequiredService<Muhaasib.Application.Inventory.IInventoryStockService>();
        var store = sp.GetRequiredService<IIdempotencyStore>();
        var opContext = sp.GetRequiredService<IOperationContext>();
        var txLogger = sp.GetRequiredService<ILogger<TransactionBehavior<AdjustStockCommand, AdjustStockResult>>>();

        branchCtx.CurrentBranchId = _branchA1Id;
        accessScope.IsAuthenticated.Should().BeTrue();

        var key = Guid.NewGuid().ToString();
        var cmd = new AdjustStockCommand(_productAId, 1, "Rollback retry test") { IdempotencyKey = key };
        opContext.OperationId = "op-rollback-" + Guid.NewGuid().ToString("N")[..8];

        var txBehavior = new TransactionBehavior<AdjustStockCommand, AdjustStockResult>(
            sp, accessScope, txLogger, operationContext: opContext);

        // Attempt 1 (mirrors TransactionBehavior -> IdempotencyBehavior -> Handler):
        // creates & saves movement (getting non-zero DB Id), then fails before Commit -> must clear RecordedMovements
        var attempt1 = async () => await txBehavior.Handle(cmd, async () =>
        {
            await store.BeginAsync(key, cmd.IdempotencyScope, "ROLLBACKHASH", CancellationToken.None, operationId: opContext.OperationId);
            await stockService.IncreaseStockAsync(_branchA1Id, _productAId, 1, null, MovementType.Adjustment, "Adjustment", key, CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
            throw new InvalidOperationException("Simulated commit/serialization failure before commit");
        }, CancellationToken.None);

        await attempt1.Should().ThrowAsync<InvalidOperationException>();

        // Attempt 2 in the SAME DI scope: commits movement #2 and records effect_ref inside transaction
        await txBehavior.Handle(cmd, async () =>
        {
            await store.BeginAsync(key, cmd.IdempotencyScope, "ROLLBACKHASH", CancellationToken.None, operationId: opContext.OperationId);
            await stockService.IncreaseStockAsync(_branchA1Id, _productAId, 1, null, MovementType.Adjustment, "Adjustment", key, CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
            var result = new AdjustStockResult(1);
            await store.CompleteAsync(key, cmd.IdempotencyScope, JsonSerializer.Serialize(result), CancellationToken.None);
            return result;
        }, CancellationToken.None);

        var checkOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var checkDb = new MuhaasibDbContext(checkOpts, new NullAccessScope());
        var persistedMovements = await checkDb.InventoryMovements.IgnoreQueryFilters()
            .Where(m => m.TenantId == _tenantAId && m.OperationId == opContext.OperationId)
            .ToListAsync();
        persistedMovements.Should().HaveCount(1, "only attempt 2's movement committed");

        var savedRecord = await checkDb.IdempotencyRecords.IgnoreQueryFilters()
            .SingleAsync(ik => ik.TenantId == _tenantAId && ik.Key == key);
        savedRecord.EffectRef.Should().Be($"mv:{persistedMovements[0].Id}",
            "rolled-back attempt 1 movement ID must be cleared before retry and excluded from effect_ref");
    }

    private sealed class CapturingJsonSink : ILogEventSink
    {
        private readonly StructuredJsonLogFormatter _formatter;
        private readonly ConcurrentQueue<string> _lines;
        private readonly bool _throwOnEmit;

        public CapturingJsonSink(StructuredJsonLogFormatter formatter, ConcurrentQueue<string> lines, bool throwOnEmit = false)
        {
            _formatter = formatter;
            _lines = lines;
            _throwOnEmit = throwOnEmit;
        }

        public void Emit(LogEvent logEvent)
        {
            if (_throwOnEmit)
            {
                _formatter.Format(logEvent, new ThrowingTextWriter());
                return;
            }
            using var sw = new StringWriter();
            _formatter.Format(logEvent, sw);
            var text = sw.ToString().Trim();
            if (!string.IsNullOrEmpty(text))
            {
                _lines.Enqueue(text);
            }
        }
    }

    private sealed class ThrowingTextWriter : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        public override void WriteLine(string? value) => throw new IOException("Simulated disk full");
    }

    private sealed class ThrowingMiddlewareLogger : ILogger<Muhaasib.Api.Middleware.ObservabilityEnrichmentMiddleware>
    {
        public int CallCount { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            CallCount++;
            throw new InvalidOperationException("Simulated middleware logger failure");
        }
    }
}
