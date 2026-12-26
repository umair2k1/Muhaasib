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
using Muhaasib.Application.Cash;
using Muhaasib.Application.OfflineSync;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.PaymentVerifications;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class OfflineBillingIssue18IntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _workerId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();
    private readonly Guid _bankAccountId = Guid.NewGuid();

    private string _ownerToken = string.Empty;
    private string _dev1Token = string.Empty;
    private string _dev2Token = string.Empty;

    public OfflineBillingIssue18IntegrationTests(PostgresTestFixture fixture)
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
        var hash = _hasher.Hash("Password123!");
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Offline18 Tenant", subdomain: "off18-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "S1", "Shop One");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        db.Roles.Add(ownerRole);

        var workerRole = Role.Create(_tenantId, "Worker");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.Add(workerRole);
        db.RolePermissions.Add(RolePermission.Create(_workerRoleId, "pos:checkout"));

        var owner = User.Create(_tenantId, $"owner@{_tenantId:N}.test", hash, "Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerId);
        db.Users.Add(owner);

        var worker = User.Create(_tenantId, $"worker@{_tenantId:N}.test", hash, "Worker");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(worker, _workerId);
        db.Users.Add(worker);
        db.UserBranches.Add(UserBranch.Create(_workerId, _branchId, isDefault: true));
        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_workerId, _workerRoleId, _branchId));

        var product = Product.Create(_tenantId, "Pressure Cooker 5L", "Cookware", 1500m, 1000m, 18m, hsnCode: "7615");
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(product, _productId);
        db.Products.Add(product);

        var inv = BranchInventory.Rehydrate(Guid.NewGuid(), _tenantId, _branchId, _productId, stockQty: 50, costPrice: 1000m, sellPriceOverride: null, lowStockThreshold: 5);
        db.BranchInventories.Add(inv);

        var bank = FinancialAccount.Create(
            _tenantId, "BNK-HDFC", "HDFC Current", FinancialAccountType.Bank,
            _ownerId, DateTimeOffset.UtcNow, branchId: null, isSystem: false, deviceId: "owner-dev");
        typeof(FinancialAccount).GetProperty(nameof(FinancialAccount.Id))!.SetValue(bank, _bankAccountId);
        db.FinancialAccounts.Add(bank);

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "owner-dev", "Owner Phone", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow));
        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "dev-1", "Counter 1", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow));
        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "dev-2", "Counter 2", DevicePlatform.Android, _ownerId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();
        // Owner role assignment has NULL branch_id (tenant-wide), inserted via SQL because EF's logical key includes BranchId.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO public.user_role_assignments (user_id, role_id, branch_id) VALUES ({_ownerId}, {_ownerRoleId}, NULL)");
        await _fixture.ApplyPostMigrateAsync();

        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        _ownerToken = jwt.IssueAccessToken(_ownerId, _tenantId, true, new[] { _branchId }, PermissionCatalog.All, 1, isOwner: true, deviceId: "owner-dev").token;
        _dev1Token = jwt.IssueAccessToken(_workerId, _tenantId, false, new[] { _branchId }, new[] { "pos:checkout" }, 1, isOwner: false, deviceId: "dev-1").token;
        _dev2Token = jwt.IssueAccessToken(_workerId, _tenantId, false, new[] { _branchId }, new[] { "pos:checkout" }, 1, isOwner: false, deviceId: "dev-2").token;
    }

    public async Task DisposeAsync()
    {
        try
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT public.delete_tenant_data_for_restore(@t);
                DELETE FROM audit_log WHERE tenant_id = @t;
                DELETE FROM tenants WHERE id = @t;";
            cmd.Parameters.AddWithValue("t", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
        finally
        {
            _client.Dispose();
            await _factory.DisposeAsync();
        }
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string url, string token, string deviceId, object? body = null, bool offlineSync = false)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        req.Headers.Add("X-Device-Id", deviceId);
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        if (offlineSync)
        {
            req.Headers.Add("X-Offline-Sync", "true");
            req.Headers.Add("X-Sync-Mode", "offline");
            req.Headers.Add("X-Operation-Id", Guid.NewGuid().ToString("N"));
        }
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    [Fact]
    public async Task PreAllocatedRange_PreservesOfflineInvoiceNumber_AndRejectsForeignDevice()
    {
        // Allocate disjoint blocks for dev-1 and dev-2
        var r1Resp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/sync/invoice-ranges/allocate", _dev1Token, "dev-1",
            new AllocateInvoiceNumberRangeBody(_branchId, 10, "26-27")));
        r1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var r1 = (await r1Resp.Content.ReadFromJsonAsync<InvoiceNumberRangeDto>())!;

        var r2Resp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/sync/invoice-ranges/allocate", _dev2Token, "dev-2",
            new AllocateInvoiceNumberRangeBody(_branchId, 10, "26-27")));
        r2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var r2 = (await r2Resp.Content.ReadFromJsonAsync<InvoiceNumberRangeDto>())!;

        r1.RangeEnd.Should().BeLessThan(r2.RangeStart);

        var reservedByDev1 = InvoiceNumberFormatter.FormatFyConsecutive("S1", "26-27", r1.RangeStart);

        // dev-2 must NOT be able to redeem dev-1's reserved invoice number
        var stealResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/pos/checkout", _dev2Token, "dev-2",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null, "Walk-in", 0m, InvoiceType.TaxInvoice,
                new[] { new CheckoutPayment("Cash", 1500m) },
                null,
                ReservedInvoiceNumber: reservedByDev1),
            offlineSync: true));
        stealResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // dev-1 redeems its own reserved invoice number and server preserves it verbatim
        var okResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/pos/checkout", _dev1Token, "dev-1",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null, "Walk-in", 0m, InvoiceType.TaxInvoice,
                new[] { new CheckoutPayment("Cash", 1500m) },
                null,
                ReservedInvoiceNumber: reservedByDev1),
            offlineSync: true));
        okResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var checkout = (await okResp.Content.ReadFromJsonAsync<CheckoutResult>())!;
        checkout.InvoiceNumber.Should().Be(reservedByDev1);
    }

    [Fact]
    public async Task OfflineUpiAndCard_RouteToClearing_VerifySettlesAndMismatchRaisesException()
    {
        // Unmasked PAN must be rejected
        var panResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/pos/checkout", _dev1Token, "dev-1",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null, "PAN Test", 0m, InvoiceType.TaxInvoice,
                new[] { new CheckoutPayment("DebitCard", 1500m, MaskedPayerDetails: "4111 1111 1111 1111") },
                null),
            offlineSync: true));
        panResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Offline UPI checkout -> CLR-PENDING + PendingVerification
        var upiResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/pos/checkout", _dev1Token, "dev-1",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null, "UPI Customer", 0m, InvoiceType.TaxInvoice,
                new[] { new CheckoutPayment("UPI", 1500m, PaymentReference: "UTR412345678901", MaskedPayerDetails: "cust***@okaxis") },
                null),
            offlineSync: true));
        upiResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var upiResult = (await upiResp.Content.ReadFromJsonAsync<CheckoutResult>())!;
        upiResult.PendingVerificationPaymentCount.Should().Be(1);

        // Offline Card checkout -> CLR-PENDING + PendingVerification (to flag mismatch)
        var cardResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/pos/checkout", _dev1Token, "dev-1",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null, "Card Customer", 0m, InvoiceType.TaxInvoice,
                new[] { new CheckoutPayment("Card", 1500m, PaymentReference: "RRN-998877", MaskedPayerDetails: "**** 4242") },
                null),
            offlineSync: true));
        cardResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cardResult = (await cardResp.Content.ReadFromJsonAsync<CheckoutResult>())!;

        var listResp = await _client.SendAsync(NewRequest(HttpMethod.Get, "/api/payment-verifications", _ownerToken, "owner-dev"));
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var summary = (await listResp.Content.ReadFromJsonAsync<PaymentVerificationSummaryDto>())!;
        summary.PendingCount.Should().Be(2);
        summary.PendingTotal.Should().Be(3000m);

        var upiPv = summary.Items.Single(x => x.SaleId == upiResult.SaleId);
        var cardPv = summary.Items.Single(x => x.SaleId == cardResult.SaleId);
        upiPv.ClearingAccountCode.Should().Be("CLR-PENDING");

        // Owner verifies UPI -> creates linked InternalTransfer CLR-PENDING -> HDFC Bank
        var verifyResp = await _client.SendAsync(NewRequest(HttpMethod.Post, $"/api/payment-verifications/{upiPv.Id}/verify", _ownerToken, "owner-dev",
            new VerifyPaymentVerificationBody(_bankAccountId, "HDFC statement #445", "UTR412345678901")));
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var verified = (await verifyResp.Content.ReadFromJsonAsync<PaymentVerificationDto>())!;
        verified.Status.Should().Be(PaymentVerificationStatus.Verified);
        verified.SettlementTransferId.Should().NotBeNull();

        // Worker flags Card mismatch with a 700-char reason -> full reason on verification, bounded 500-char reason on ApprovalRequest
        var longMismatchReason = "Short settled by Rs. 100 - " + new string('D', 673);
        var flagResp = await _client.SendAsync(NewRequest(HttpMethod.Post, $"/api/payment-verifications/{cardPv.Id}/flag-mismatch", _dev1Token, "dev-1",
            new FlagPaymentVerificationExceptionBody(PaymentVerificationStatus.Mismatch, longMismatchReason, "Terminal batch #7", 1400m)));
        flagResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var flagged = (await flagResp.Content.ReadFromJsonAsync<PaymentVerificationDto>())!;
        flagged.Status.Should().Be(PaymentVerificationStatus.Mismatch);
        flagged.MismatchReason.Should().Be(longMismatchReason);
        flagged.ExceptionApprovalRequestId.Should().NotBeNull();

        // Confirm clearing ledger & approval exception in PostgreSQL
        var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options;
        await using var checkDb = new MuhaasibDbContext(ownerOpts, new NullAccessScope());
        var approval = await checkDb.ApprovalRequests.IgnoreQueryFilters()
            .FirstAsync(a => a.Id == flagged.ExceptionApprovalRequestId);
        approval.OperationType.Should().Be(ApprovalOperationTypes.PaymentVerificationException);
        approval.Decision.Should().Be(ApprovalDecision.Pending);
        approval.RequestReason!.Length.Should().Be(500);

        var accountsResp = await _client.SendAsync(NewRequest(HttpMethod.Get, "/api/cash/accounts", _ownerToken, "owner-dev"));
        accountsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var accounts = (await accountsResp.Content.ReadFromJsonAsync<List<FinancialAccountDto>>())!;
        accounts.Single(a => a.Id == _bankAccountId).Balance.Should().Be(1500m);
        var clearingId = accounts.Single(a => a.AccountType == FinancialAccountType.PendingVerificationClearing).Id;
        accounts.Single(a => a.Id == clearingId).Balance.Should().Be(1500m);

        // Prefixed unmasked PAN must also be rejected
        var prefixedPanResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/pos/checkout", _dev1Token, "dev-1",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null, "PAN Prefix", 0m, InvoiceType.TaxInvoice,
                new[] { new CheckoutPayment("Card", 1500m, MaskedPayerDetails: "CARD 4111 1111 1111 1111") },
                null),
            offlineSync: true));
        prefixedPanResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Non-tax document with ReservedInvoiceNumber must be rejected
        var nonTaxResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/pos/checkout", _dev1Token, "dev-1",
            new CheckoutCommand(
                new[] { new CheckoutCartLine(_productId, 1, null, false, null) },
                null, "Est Test", 0m, InvoiceType.Estimate,
                new[] { new CheckoutPayment("Cash", 1500m) },
                null,
                ReservedInvoiceNumber: "S1/26-27/000001"),
            offlineSync: true));
        nonTaxResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Generic internal transfer FROM CLR-PENDING must be rejected
        var directOutResp = await _client.SendAsync(NewRequest(HttpMethod.Post, "/api/cash/transfers", _ownerToken, "owner-dev",
            new CreateInternalTransferCommand(clearingId, _bankAccountId, 100m)));
        directOutResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Generic reversal of a verification-linked settlement transfer must be rejected
        var reverseLinkedResp = await _client.SendAsync(NewRequest(HttpMethod.Post, $"/api/cash/transfers/{verified.SettlementTransferId}/reverse", _ownerToken, "owner-dev",
            new { Reason = "Should fail" }));
        reverseLinkedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Owner can still verify a flagged Mismatch payment with a 125-char reference (transfer ref bounded to 120)
        var longRef = new string('R', 125);
        var settleMismatchResp = await _client.SendAsync(NewRequest(HttpMethod.Post, $"/api/payment-verifications/{cardPv.Id}/verify", _ownerToken, "owner-dev",
            new VerifyPaymentVerificationBody(_bankAccountId, "Final bank settlement confirmed", longRef)));
        settleMismatchResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var settledMismatch = (await settleMismatchResp.Content.ReadFromJsonAsync<PaymentVerificationDto>())!;
        settledMismatch.Status.Should().Be(PaymentVerificationStatus.Verified);
        settledMismatch.PaymentReference.Should().Be(longRef);

        // Post-verification reversal exception preserves settlement history and raises owner ApprovalRequest
        var revAfterResp = await _client.SendAsync(NewRequest(HttpMethod.Post, $"/api/payment-verifications/{settledMismatch.Id}/flag-mismatch", _ownerToken, "owner-dev",
            new FlagPaymentVerificationExceptionBody(PaymentVerificationStatus.Reversed, "Chargeback received", "Bank dispute #CB-12", 0m)));
        revAfterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var revAfter = (await revAfterResp.Content.ReadFromJsonAsync<PaymentVerificationDto>())!;
        revAfter.Status.Should().Be(PaymentVerificationStatus.Reversed);
        revAfter.SettlementTransferId.Should().Be(settledMismatch.SettlementTransferId);
        revAfter.ExceptionApprovalRequestId.Should().NotBeNull();
    }
}
