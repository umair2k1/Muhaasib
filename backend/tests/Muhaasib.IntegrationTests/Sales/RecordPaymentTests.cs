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
using Muhaasib.Application.Sales.ReconcilePayment;
using Muhaasib.Application.Sales.RecordPayment;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class RecordPaymentTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();

    private string _token = string.Empty;

    public RecordPaymentTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Payment Test Tenant", subdomain: "pay-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "PB1", "Payment Branch");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var role = Role.Create(_tenantId, "Cashier");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);
        db.RolePermissions.Add(RolePermission.Create(_roleId, "pos:checkout"));

        var user = User.Create(_tenantId, $"cashier@{_tenantId:N}.test", passwordHash, "Payment User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _userId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_userId, _branchId, isDefault: true));
        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_userId, _roleId, _branchId));

        var customer = Customer.Create(_tenantId, "Credit Customer", "9876543210", null);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, _customerId);
        customer.SetCreditLimit(100000m);
        db.Customers.Add(customer);

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "test-device", "Test Device", DevicePlatform.Web, _userId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();

        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwtService.IssueAccessToken(
            _userId, _tenantId, allBranches: false, new[] { _branchId }, new[] { "pos:checkout" }, tokenVersion: 1, deviceId: "test-device");
        _token = token;
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM customer_payments WHERE tenant_id = @t; " +
            "DELETE FROM customer_ledger_entries WHERE tenant_id = @t; " +
            "DELETE FROM sale_items WHERE tenant_id = @t; " +
            "DELETE FROM sales WHERE tenant_id = @t; " +
            "DELETE FROM customers WHERE tenant_id = @t; " +
            "DELETE FROM idempotency_keys WHERE tenant_id = @t; " +
            "DELETE FROM user_role_assignments WHERE user_id IN (SELECT id FROM users WHERE tenant_id = @t); " +
            "DELETE FROM user_branches WHERE user_id IN (SELECT id FROM users WHERE tenant_id = @t); " +
            "DELETE FROM devices WHERE tenant_id = @t; " +
            "DELETE FROM users WHERE tenant_id = @t; " +
            "DELETE FROM role_permissions WHERE role_id = @r; " +
            "DELETE FROM roles WHERE tenant_id = @t; " +
            "DELETE FROM branches WHERE tenant_id = @t; " +
            "DELETE FROM tenants WHERE id = @t;", conn);
        cmd.Parameters.AddWithValue("t", _tenantId);
        cmd.Parameters.AddWithValue("u", _userId);
        cmd.Parameters.AddWithValue("r", _roleId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private HttpRequestMessage CreatePaymentRequest(Guid saleId, decimal amount, string paymentMode, string? idempotencyKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments")
        {
            Content = JsonContent.Create(new { amount, paymentMode })
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        if (idempotencyKey != null)
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }
        return req;
    }

    [Fact]
    public async Task TwoSeparatePartialPayments_CreateDistinctRows_AndAccumulateTotals()
    {
        // 1. Seed credit sale: GrandTotal 5000, AmountPaid 0
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sale = Sale.CreateTaxInvoice(
                _tenantId, _branchId, "INV-PAY-001", DateTimeOffset.UtcNow,
                _customerId, "Credit Customer", null,
                4237.29m, 381.36m, 381.35m, 5000m, 0m, 0m,
                PaymentMode.Credit, null, "Credit Sale", _userId);
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
        }

        Guid saleId;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            saleId = (await db.Sales.IgnoreQueryFilters().FirstAsync(s => s.InvoiceNumber == "INV-PAY-001")).Id;
        }

        // 2. First payment: 2000m
        var key1 = Guid.NewGuid().ToString();
        using (var req1 = CreatePaymentRequest(saleId, 2000m, PaymentMode.Cash, key1))
        {
            var res1 = await _client.SendAsync(req1);
            res1.StatusCode.Should().Be(HttpStatusCode.OK);
            var result1 = await res1.Content.ReadFromJsonAsync<RecordPaymentResult>();
            result1.Should().NotBeNull();
            result1!.NewAmountPaid.Should().Be(2000m);
            result1.NewBalance.Should().Be(3000m);
        }

        // Verify after payment 1: exactly 1 payment row
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var payments = await db.CustomerPayments.IgnoreQueryFilters().Where(p => p.SaleId == saleId).ToListAsync();
            payments.Should().HaveCount(1);
            payments[0].Amount.Should().Be(2000m);
            payments[0].PaymentMode.Should().Be(PaymentMode.Cash);

            var sale = await db.Sales.IgnoreQueryFilters().FirstAsync(s => s.Id == saleId);
            sale.AmountPaid.Should().Be(2000m);
        }

        // 3. Second payment: 1500m
        var key2 = Guid.NewGuid().ToString();
        using (var req2 = CreatePaymentRequest(saleId, 1500m, PaymentMode.UPI, key2))
        {
            var res2 = await _client.SendAsync(req2);
            res2.StatusCode.Should().Be(HttpStatusCode.OK);
            var result2 = await res2.Content.ReadFromJsonAsync<RecordPaymentResult>();
            result2.Should().NotBeNull();
            result2!.NewAmountPaid.Should().Be(3500m);
            result2.NewBalance.Should().Be(1500m);
        }

        // Verify after payment 2: exactly 2 distinct rows, first was never mutated!
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var payments = await db.CustomerPayments.IgnoreQueryFilters().Where(p => p.SaleId == saleId).OrderBy(p => p.CreatedAt).ToListAsync();
            payments.Should().HaveCount(2);

            payments[0].Amount.Should().Be(2000m);
            payments[0].PaymentMode.Should().Be(PaymentMode.Cash);

            payments[1].Amount.Should().Be(1500m);
            payments[1].PaymentMode.Should().Be(PaymentMode.UPI);

            var sale = await db.Sales.IgnoreQueryFilters().FirstAsync(s => s.Id == saleId);
            sale.AmountPaid.Should().Be(3500m);
            (sale.GrandTotal - sale.AmountPaid).Should().Be(1500m);
        }
    }

    [Fact]
    public async Task PaymentExceedingBalance_Returns422PaymentExceedsBalance()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        Guid saleId;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sale = Sale.CreateTaxInvoice(
                _tenantId, _branchId, "INV-PAY-EXCEED", DateTimeOffset.UtcNow,
                _customerId, "Credit Customer", null,
                1000m, 90m, 90m, 1180m, 0m, 500m,
                PaymentMode.Credit, null, "Partial Sale", _userId);
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
            saleId = sale.Id;
        }

        // Remaining balance is 1180 - 500 = 680. Attempt to pay 700.
        using var req = CreatePaymentRequest(saleId, 700m, PaymentMode.Cash, Guid.NewGuid().ToString());
        var res = await _client.SendAsync(req);

        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be("payment_exceeds_balance");
    }

    [Fact]
    public async Task PaymentAgainstVoidedSale_Returns422SaleNotActive()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        Guid saleId;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sale = Sale.CreateTaxInvoice(
                _tenantId, _branchId, "INV-PAY-VOID", DateTimeOffset.UtcNow,
                _customerId, "Credit Customer", null,
                1000m, 90m, 90m, 1180m, 0m, 0m,
                PaymentMode.Credit, null, "Voided Sale", _userId);
            sale.MarkVoided();
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
            saleId = sale.Id;
        }

        using var req = CreatePaymentRequest(saleId, 500m, PaymentMode.Cash, Guid.NewGuid().ToString());
        var res = await _client.SendAsync(req);

        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be("sale_not_active");
    }

    [Fact]
    public async Task PaymentOnTaxInvoiceWithCustomer_CreatesLedgerCredit()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        Guid saleId;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sale = Sale.CreateTaxInvoice(
                _tenantId, _branchId, "INV-PAY-LEDGER", DateTimeOffset.UtcNow,
                _customerId, "Credit Customer", null,
                2000m, 180m, 180m, 2360m, 0m, 0m,
                PaymentMode.Credit, null, "Credit Sale for Ledger", _userId);
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
            saleId = sale.Id;
        }

        using var req = CreatePaymentRequest(saleId, 1000m, PaymentMode.Cash, Guid.NewGuid().ToString());
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify customer_ledger_entries credit entry created
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var ledgerEntry = await db.CustomerLedgerEntries.IgnoreQueryFilters()
                .FirstOrDefaultAsync(e => e.SaleId == saleId && e.CustomerId == _customerId);

            ledgerEntry.Should().NotBeNull();
            ledgerEntry!.EntryType.Should().Be(CustomerLedgerEntryType.Payment);
            ledgerEntry.Credit.Should().Be(1000m);
            ledgerEntry.Debit.Should().Be(0m);
        }
    }

    [Fact]
    public async Task ReplayingIdempotencyKey_DoesNotDoubleRecordPayment()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        Guid saleId;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sale = Sale.CreateTaxInvoice(
                _tenantId, _branchId, "INV-PAY-IDEM", DateTimeOffset.UtcNow,
                _customerId, "Credit Customer", null,
                2000m, 180m, 180m, 2360m, 0m, 0m,
                PaymentMode.Credit, null, "Idempotency Sale", _userId);
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
            saleId = sale.Id;
        }

        var key = Guid.NewGuid().ToString();

        // Call 1
        using (var req1 = CreatePaymentRequest(saleId, 1000m, PaymentMode.Cash, key))
        {
            var res1 = await _client.SendAsync(req1);
            res1.StatusCode.Should().Be(HttpStatusCode.OK);
            var result1 = await res1.Content.ReadFromJsonAsync<RecordPaymentResult>();
            result1!.NewAmountPaid.Should().Be(1000m);
        }

        // Call 2 (identical request and key)
        using (var req2 = CreatePaymentRequest(saleId, 1000m, PaymentMode.Cash, key))
        {
            var res2 = await _client.SendAsync(req2);
            res2.StatusCode.Should().Be(HttpStatusCode.OK);
            res2.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            var result2 = await res2.Content.ReadFromJsonAsync<RecordPaymentResult>();
            result2!.NewAmountPaid.Should().Be(1000m);
        }

        // Verify exactly 1 payment was recorded in DB with OperationId
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var payments = await db.CustomerPayments.IgnoreQueryFilters().Where(p => p.SaleId == saleId).ToListAsync();
            payments.Should().HaveCount(1);
            payments[0].Amount.Should().Be(1000m);
            payments[0].OperationId.Should().Be(key);

            var sale = await db.Sales.IgnoreQueryFilters().FirstAsync(s => s.Id == saleId);
            sale.AmountPaid.Should().Be(1000m);
        }

        // Sale detail exposes payment operationId for client reconciliation
        using (var detailReq = new HttpRequestMessage(HttpMethod.Get, $"/api/sales/{saleId}"))
        {
            detailReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            detailReq.Headers.Add("X-Branch-Id", _branchId.ToString());
            var detailRes = await _client.SendAsync(detailReq);
            detailRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var detail = await detailRes.Content.ReadFromJsonAsync<JsonElement>();
            detail.GetProperty("payments").EnumerateArray().Should().ContainSingle(p => p.GetProperty("operationId").GetString() == key);
        }

        // Even if idempotency_keys is purged (after 7 days), resubmitting the same OperationId/Idempotency-Key must not double-record
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand("DELETE FROM idempotency_keys WHERE tenant_id = @tId AND key = @key;", conn);
            cmd.Parameters.AddWithValue("tId", _tenantId);
            cmd.Parameters.AddWithValue("key", key);
            await cmd.ExecuteNonQueryAsync();
        }

        using (var postPurgeRetry = CreatePaymentRequest(saleId, 1000m, PaymentMode.Cash, key))
        {
            var res3 = await _client.SendAsync(postPurgeRetry);
            res3.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            var errJson = await res3.Content.ReadFromJsonAsync<JsonElement>();
            errJson.GetProperty("code").GetString().Should().Be("duplicate_payment_operation");
        }

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var payments = await db.CustomerPayments.IgnoreQueryFilters().Where(p => p.SaleId == saleId).ToListAsync();
            payments.Should().HaveCount(1);
        }
    }

    [Fact]
    public async Task ReconcilePayment_FencesLateSubmissions_WaitsForInFlightTx_AndRejectsOversizedOperationIds()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        Guid saleId;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var sale = Sale.CreateTaxInvoice(
                _tenantId, _branchId, "INV-PAY-RECON", DateTimeOffset.UtcNow,
                _customerId, "Credit Customer", null,
                5000m, 0m, 0m, 5000m, 0m, 0m,
                PaymentMode.Credit, null, "Reconcile Sale", _userId);
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
            saleId = sale.Id;
        }

        // 1. Reconcile absent key -> writes __ABORTED__ tombstone and blocks any late POST with that same key
        var abortedKey = Guid.NewGuid().ToString();
        using (var reconReq = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
        {
            reconReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            reconReq.Headers.Add("X-Branch-Id", _branchId.ToString());
            reconReq.Content = JsonContent.Create(new { operationId = abortedKey });
            var reconRes = await _client.SendAsync(reconReq);
            reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var payload = await reconRes.Content.ReadFromJsonAsync<JsonElement>();
            payload.GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.AbortedNotRecorded);
            payload.GetProperty("sale").GetProperty("balance").GetDecimal().Should().Be(5000m);
        }

        using (var latePost = CreatePaymentRequest(saleId, 1000m, PaymentMode.Cash, abortedKey))
        {
            var lateRes = await _client.SendAsync(latePost);
            lateRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var errJson = await lateRes.Content.ReadFromJsonAsync<JsonElement>();
            errJson.GetProperty("code").GetString().Should().Be("idempotency_key_reuse");
        }

        // 2. Concurrent uncommitted payment tx holding idempotency_keys lock -> Reconcile waits until rollback -> AbortedNotRecorded
        var rolledBackKey = Guid.NewGuid().ToString();
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await using (var ins = new NpgsqlCommand(
                "INSERT INTO idempotency_keys (tenant_id, user_id, key, endpoint, request_hash, operation_id) VALUES (@t, @u, @k, @e, 'HASH1', @k);",
                conn, tx))
            {
                ins.Parameters.AddWithValue("t", _tenantId);
                ins.Parameters.AddWithValue("u", _userId);
                ins.Parameters.AddWithValue("k", rolledBackKey);
                ins.Parameters.AddWithValue("e", $"sales.payment:{saleId}");
                await ins.ExecuteNonQueryAsync();
            }

            var reconTask = Task.Run(async () =>
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                req.Headers.Add("X-Branch-Id", _branchId.ToString());
                req.Content = JsonContent.Create(new { operationId = rolledBackKey });
                return await _client.SendAsync(req);
            });

            // Reconcile is blocked waiting for tx lock while tx is open
            await Task.Delay(250);
            reconTask.IsCompleted.Should().BeFalse();

            await tx.RollbackAsync();
            var completedRes = await reconTask;
            completedRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var completedJson = await completedRes.Content.ReadFromJsonAsync<JsonElement>();
            completedJson.GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.AbortedNotRecorded);
        }

        // 3. Committed payment (before and after idempotency_keys purge) -> Reconcile returns Committed + consistent balance
        var paidKey = Guid.NewGuid().ToString();
        using (var payReq = CreatePaymentRequest(saleId, 1000m, PaymentMode.Cash, paidKey))
        {
            var payRes = await _client.SendAsync(payReq);
            payRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var del = new NpgsqlCommand("DELETE FROM idempotency_keys WHERE tenant_id = @t AND key = @k;", conn);
            del.Parameters.AddWithValue("t", _tenantId);
            del.Parameters.AddWithValue("k", paidKey);
            await del.ExecuteNonQueryAsync();
        }
        using (var reconPaidReq = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
        {
            reconPaidReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            reconPaidReq.Headers.Add("X-Branch-Id", _branchId.ToString());
            reconPaidReq.Content = JsonContent.Create(new { operationId = paidKey });
            var reconPaidRes = await _client.SendAsync(reconPaidReq);
            reconPaidRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var paidJson = await reconPaidRes.Content.ReadFromJsonAsync<JsonElement>();
            paidJson.GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.Committed);
            paidJson.GetProperty("newBalance").GetDecimal().Should().Be(4000m);
            paidJson.GetProperty("sale").GetProperty("balance").GetDecimal().Should().Be(4000m);
        }

        // 4. Two distinct oversized X-Operation-Id headers sharing a 128-char prefix must not collide on duplicate_payment_operation
        var longPrefix = new string('a', 128);
        foreach (var suffix in new[] { "1", "2" })
        {
            using var req = CreatePaymentRequest(saleId, 1000m, PaymentMode.Cash, Guid.NewGuid().ToString());
            req.Headers.Add("X-Operation-Id", longPrefix + suffix);
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            var errJson = await res.Content.ReadFromJsonAsync<JsonElement>();
            errJson.GetProperty("code").GetString().Should().Be("invalid_operation_id");
        }

        // 5. Distinct Idempotency-Key + X-Operation-Id: reconcile fences Idempotency-Key AND resolves committed payment
        // by OperationId (even without X-Branch-Id header when user has no default branch!)
        var distinctIdemKey = Guid.NewGuid().ToString();
        var distinctOpId = "mobile-op-" + Guid.NewGuid().ToString("N");
        using (var distinctPayReq = CreatePaymentRequest(saleId, 500m, PaymentMode.Cash, distinctIdemKey))
        {
            distinctPayReq.Headers.Add("X-Operation-Id", distinctOpId);
            var payRes = await _client.SendAsync(distinctPayReq);
            payRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var del = new NpgsqlCommand("DELETE FROM idempotency_keys WHERE tenant_id = @t AND key = @k;", conn);
            del.Parameters.AddWithValue("t", _tenantId);
            del.Parameters.AddWithValue("k", distinctIdemKey);
            await del.ExecuteNonQueryAsync();

            // Delete UserBranch fallback so request without X-Branch-Id exercises branchId=null path in BranchContextMiddleware
            await using var clearUb = new NpgsqlCommand("DELETE FROM user_branches WHERE user_id = @u;", conn);
            clearUb.Parameters.AddWithValue("u", _userId);
            await clearUb.ExecuteNonQueryAsync();
        }
        try
        {
            using (var noBranchRecon = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                noBranchRecon.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                noBranchRecon.Content = JsonContent.Create(new { operationId = distinctOpId, idempotencyKey = distinctIdemKey });
                var reconRes = await _client.SendAsync(noBranchRecon);
                reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
                var reconJson = await reconRes.Content.ReadFromJsonAsync<JsonElement>();
                reconJson.GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.Committed);
                reconJson.GetProperty("newBalance").GetDecimal().Should().Be(3500m);
            }

            // Key-only reconcile ({ idempotencyKey: distinctIdemKey }) after idempotency_keys purge resolves via durable IdempotencyKey binding without inferring OperationId
            using (var keyOnlyRecon = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                keyOnlyRecon.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                keyOnlyRecon.Content = JsonContent.Create(new { idempotencyKey = distinctIdemKey });
                var reconRes = await _client.SendAsync(keyOnlyRecon);
                reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
                var reconJson = await reconRes.Content.ReadFromJsonAsync<JsonElement>();
                reconJson.GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.Committed);
                reconJson.GetProperty("newBalance").GetDecimal().Should().Be(3500m);
            }

            // Operation-only reconcile ({ operationId: distinctOpId }) when payment committed under a distinct IdempotencyKey
            // resolves the payment's durable IdempotencyKey rather than reporting AbortedNotRecorded (before & after purge)
            using (var opOnlyRecon = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                opOnlyRecon.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                opOnlyRecon.Content = JsonContent.Create(new { operationId = distinctOpId });
                var reconRes = await _client.SendAsync(opOnlyRecon);
                reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
                var reconJson = await reconRes.Content.ReadFromJsonAsync<JsonElement>();
                reconJson.GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.Committed);
                reconJson.GetProperty("newBalance").GetDecimal().Should().Be(3500m);
            }
            var prePurgeKey = Guid.NewGuid().ToString();
            var prePurgeOp = Guid.NewGuid().ToString();
            using (var prePurgePayReq = CreatePaymentRequest(saleId, 100m, PaymentMode.Cash, prePurgeKey))
            {
                prePurgePayReq.Headers.Add("X-Operation-Id", prePurgeOp);
                (await _client.SendAsync(prePurgePayReq)).StatusCode.Should().Be(HttpStatusCode.OK);
            }
            using (var prePurgeOpOnly = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                prePurgeOpOnly.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                prePurgeOpOnly.Content = JsonContent.Create(new { operationId = prePurgeOp });
                var reconRes = await _client.SendAsync(prePurgeOpOnly);
                reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
                var reconJson = await reconRes.Content.ReadFromJsonAsync<JsonElement>();
                reconJson.GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.Committed);
                reconJson.GetProperty("newBalance").GetDecimal().Should().Be(3400m);
            }

            // Operation-only fence ({ operationId: abortedOpGuid }) before a late distinct-key POST blocks the late POST
            var abortedOpOnlyGuid = Guid.NewGuid().ToString();
            using (var opOnlyAbortReq = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                opOnlyAbortReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                opOnlyAbortReq.Content = JsonContent.Create(new { operationId = abortedOpOnlyGuid });
                var abortRes = await _client.SendAsync(opOnlyAbortReq);
                abortRes.StatusCode.Should().Be(HttpStatusCode.OK);
                (await abortRes.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.AbortedNotRecorded);
            }
            using (var lateDistinctAfterOpOnlyAbort = CreatePaymentRequest(saleId, 50m, PaymentMode.Cash, Guid.NewGuid().ToString()))
            {
                lateDistinctAfterOpOnlyAbort.Headers.Add("X-Operation-Id", abortedOpOnlyGuid);
                (await _client.SendAsync(lateDistinctAfterOpOnlyAbort)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            // Contradictory (IdempotencyKey=distinctIdemKey, OperationId=wrong) must reject instead of claiming wrong OperationId committed
            using (var mismatchedPairRecon = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                mismatchedPairRecon.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                mismatchedPairRecon.Content = JsonContent.Create(new { operationId = "wrong-op-id", idempotencyKey = distinctIdemKey });
                var mismatchRes = await _client.SendAsync(mismatchedPairRecon);
                mismatchRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
                (await mismatchRes.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("code").GetString().Should().Be("reconcile_identifier_mismatch");
            }

            // Uncommitted IdempotencyKey paired with an existing OperationId from another attempt must NOT claim the other payment as committed
            var uncommittedKey = Guid.NewGuid().ToString();
            using (var unownedAttemptRecon = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                unownedAttemptRecon.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                unownedAttemptRecon.Content = JsonContent.Create(new { operationId = distinctOpId, idempotencyKey = uncommittedKey });
                var reconRes = await _client.SendAsync(unownedAttemptRecon);
                reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
                (await reconRes.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.AbortedNotRecorded);
            }

            // Second operator on the same tenant/sale must NOT claim the first operator's payment during reconciliation
            var otherUserId = Guid.NewGuid();
            await using (var dbOther = new MuhaasibDbContext(
                new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options,
                new NullAccessScope()))
            {
                var otherUser = User.Create(_tenantId, $"cashier2-{otherUserId:N}@pay.test", _hasher.Hash("Password123!"), "Second Cashier");
                typeof(User).GetProperty(nameof(User.Id))!.SetValue(otherUser, otherUserId);
                dbOther.Users.Add(otherUser);
                dbOther.UserBranches.Add(UserBranch.Create(otherUserId, _branchId, isDefault: true));
                dbOther.UserRoleAssignments.Add(UserRoleAssignment.Create(otherUserId, _roleId, _branchId));
                await dbOther.SaveChangesAsync();
            }
            string otherToken;
            using (var tokenScope = _factory.Services.CreateScope())
            {
                var jwt = tokenScope.ServiceProvider.GetRequiredService<IJwtTokenService>();
                otherToken = jwt.IssueAccessToken(
                    otherUserId, _tenantId, allBranches: false, new[] { _branchId }, new[] { "pos:checkout" }, tokenVersion: 1, deviceId: "test-device").token;
            }
            using (var otherOpRecon = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                otherOpRecon.Headers.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
                otherOpRecon.Headers.Add("X-Branch-Id", _branchId.ToString());
                otherOpRecon.Content = JsonContent.Create(new { operationId = distinctOpId, idempotencyKey = distinctIdemKey });
                var otherRes = await _client.SendAsync(otherOpRecon);
                otherRes.StatusCode.Should().Be(HttpStatusCode.OK);
                (await otherRes.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.AbortedNotRecorded);
            }

            // Explicit unauthorized X-Branch-Id on reconcile is still rejected with 403 forbidden
            using (var forbiddenBranchRecon = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                forbiddenBranchRecon.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                forbiddenBranchRecon.Headers.Add("X-Branch-Id", Guid.NewGuid().ToString());
                forbiddenBranchRecon.Content = JsonContent.Create(new { operationId = distinctOpId, idempotencyKey = distinctIdemKey });
                (await _client.SendAsync(forbiddenBranchRecon)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            // Fencing distinct unused Idempotency-Key + distinct OperationId without X-Branch-Id blocks late POST on Idempotency-Key
            var unusedIdemKey = Guid.NewGuid().ToString();
            var unusedOpId = "mobile-op-" + Guid.NewGuid().ToString("N");
            using (var fenceReq = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                fenceReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                fenceReq.Content = JsonContent.Create(new { operationId = unusedOpId, idempotencyKey = unusedIdemKey });
                var fenceRes = await _client.SendAsync(fenceReq);
                fenceRes.StatusCode.Should().Be(HttpStatusCode.OK);
                (await fenceRes.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetString().Should().Be(ReconcilePaymentStatuses.AbortedNotRecorded);
            }
            using (var lateDistinctPost = CreatePaymentRequest(saleId, 100m, PaymentMode.Cash, unusedIdemKey))
            {
                lateDistinctPost.Headers.Add("X-Operation-Id", unusedOpId);
                var lateRes = await _client.SendAsync(lateDistinctPost);
                lateRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            // Operation-only reconciliation with NUL byte returns 422 invalid_operation_id before touching PostgreSQL
            using (var nulReconReq = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/payments/reconcile"))
            {
                nulReconReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                nulReconReq.Content = JsonContent.Create(new { operationId = "abc\0def" });
                var nulReconRes = await _client.SendAsync(nulReconReq);
                nulReconRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
                var nulBody = await nulReconRes.Content.ReadFromJsonAsync<JsonElement>();
                nulBody.GetProperty("code").GetString().Should().Be("invalid_operation_id");
            }
        }
        finally
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var restoreUb = new NpgsqlCommand(
                "INSERT INTO user_branches (user_id, branch_id, is_default) VALUES (@u, @b, true) ON CONFLICT (user_id, branch_id) DO NOTHING;",
                conn);
            restoreUb.Parameters.AddWithValue("u", _userId);
            restoreUb.Parameters.AddWithValue("b", _branchId);
            await restoreUb.ExecuteNonQueryAsync();
        }
    }
}
