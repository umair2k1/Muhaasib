using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Customers;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.IntegrationTests;

namespace Muhaasib.IntegrationTests.Sales;

[Collection("postgres")]
public class CreditLimitCheckerTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _customerUnlimitedId = Guid.NewGuid();
    private readonly Guid _customerLimitedId = Guid.NewGuid();

    public CreditLimitCheckerTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Credit Tenant", subdomain: "crd-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "CA", "Branch Alpha");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "CB", "Branch Beta");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        // Unlimited customer (CreditLimit = null)
        var custUnlimited = Customer.Create(_tenantId, "Unlimited Customer", "9999900001", null);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(custUnlimited, _customerUnlimitedId);
        db.Customers.Add(custUnlimited);

        // Limited customer (CreditLimit = 10000)
        var custLimited = Customer.Create(_tenantId, "Limited Customer", "9999900002", null);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(custLimited, _customerLimitedId);
        custLimited.SetCreditLimit(10000m);
        db.Customers.Add(custLimited);

        // Seed 8000 balance split across two branches:
        // 5000 debit at Branch A
        var entryA = CustomerLedgerEntry.CreateDebit(
            _tenantId, _customerLimitedId, saleId: null,
            CustomerLedgerEntryType.Invoice, 5000m, _branchAId, DateOnly.FromDateTime(DateTime.UtcNow), "INV-A");
        db.CustomerLedgerEntries.Add(entryA);

        // 3000 debit at Branch B
        var entryB = CustomerLedgerEntry.CreateDebit(
            _tenantId, _customerLimitedId, saleId: null,
            CustomerLedgerEntryType.Invoice, 3000m, _branchBId, DateOnly.FromDateTime(DateTime.UtcNow), "INV-B");
        db.CustomerLedgerEntries.Add(entryB);

        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            DELETE FROM sales WHERE tenant_id = @t;
            DELETE FROM approval_requests WHERE tenant_id = @t;
            DELETE FROM user_role_assignments WHERE user_id IN (SELECT id FROM users WHERE tenant_id = @t);
            DELETE FROM roles WHERE tenant_id = @t;
            DELETE FROM users WHERE tenant_id = @t;
            DELETE FROM customer_ledger_entries WHERE tenant_id = @t;
            DELETE FROM customers WHERE tenant_id = @t;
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
        public IReadOnlySet<string> Permissions { get; init; } = new HashSet<string>();
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;

        public bool HasBranchAccess(Guid branchId) => BranchIds.Contains(branchId);
        public bool HasPermission(string permissionCode) => Permissions.Contains(permissionCode);
        public bool IsOwner { get; init; }
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    private class SpyAuditWriter : IAuditWriter
    {
        public List<(string action, string entityId)> WrittenEntries { get; } = new();

        public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId, object? changes, CancellationToken ct = default)
        {
            WrittenEntries.Add((action, entityId));
            return Task.CompletedTask;
        }
    }

    private async Task<(MuhaasibDbContext db, CreditLimitChecker checker, SpyAuditWriter auditWriter)> CreateCheckerAsync(
        Guid branchId, bool hasOverridePermission = false, bool isOwner = false)
    {
        var permissions = hasOverridePermission
            ? new HashSet<string> { "sales:credit:override" }
            : new HashSet<string>();

        var scope = new TestAccessScope
        {
            TenantId = _tenantId,
            BranchIds = new HashSet<Guid> { branchId },
            Permissions = permissions,
            IsOwner = isOwner
        };

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .AddInterceptors(new RlsSessionInterceptor(scope))
            .Options;

        var db = new MuhaasibDbContext(options, scope);
        await db.Database.BeginTransactionAsync();

        var ledgerService = new CustomerLedgerService(db, scope);
        var auditWriter = new SpyAuditWriter();
        var checker = new CreditLimitChecker(db, ledgerService, scope, auditWriter);

        return (db, checker, auditWriter);
    }

    [Fact]
    public async Task CheckAsync_WhenCreditAmountIsZeroOrNegative_EarlyReturnsWithoutLoadingCustomer()
    {
        var (db, checker, _) = await CreateCheckerAsync(_branchAId);
        await using (db)
        {
            var nonExistentCustomerId = Guid.NewGuid();

            // Zero credit amount -> passes even for nonexistent customer id
            var actZero = () => checker.CheckAsync(nonExistentCustomerId, 0m, CancellationToken.None);
            await actZero.Should().NotThrowAsync();

            // Negative credit amount -> also early returns
            var actNegative = () => checker.CheckAsync(nonExistentCustomerId, -500m, CancellationToken.None);
            await actNegative.Should().NotThrowAsync();
        }
    }

    [Fact]
    public async Task CheckAsync_WhenCustomerHasNoCreditLimit_AlwaysPassesRegardlessOfBalance()
    {
        var (db, checker, _) = await CreateCheckerAsync(_branchAId);
        await using (db)
        {
            // Unlimited customer requesting massive credit amount
            var act = () => checker.CheckAsync(_customerUnlimitedId, 500000m, CancellationToken.None);
            await act.Should().NotThrowAsync();
        }
    }

    [Fact]
    public async Task CheckAsync_WhenProjectedBalanceWithinCreditLimit_Passes()
    {
        // Limit: 10000, Existing: 8000. New credit: 1500 -> Projected: 9500 <= 10000
        var (db, checker, _) = await CreateCheckerAsync(_branchAId);
        await using (db)
        {
            var act = () => checker.CheckAsync(_customerLimitedId, 1500m, CancellationToken.None);
            await act.Should().NotThrowAsync();
        }
    }

    [Fact]
    public async Task CheckAsync_WhenProjectedBalanceExceedsCreditLimit_DefaultModeRequiresOwnerApproval()
    {
        // Limit: 10000, Existing: 8000. New credit: 3000 -> Projected: 11000 > 10000
        var (db, checker, _) = await CreateCheckerAsync(_branchAId, hasOverridePermission: false);
        await using (db)
        {
            var act = () => checker.CheckAsync(_customerLimitedId, 3000m, CancellationToken.None);
            var ex = await act.Should().ThrowAsync<DomainValidationException>();
            ex.Which.Code.Should().Be("credit_limit_approval_required");
            ex.Which.Message.Should().Contain("REQUIRE_OWNER_APPROVAL");
            ex.Which.Message.Should().Contain("exceeding their credit limit of 10000.00");
        }
    }

    [Fact]
    public async Task CheckAsync_WhenProjectedBalanceExceedsCreditLimit_NonOwnerWithOverridePermissionStillRequiresOwnerApproval()
    {
        // Non-owner worker with legacy sales:credit:override cannot bypass REQUIRE_OWNER_APPROVAL
        var (db, checker, _) = await CreateCheckerAsync(_branchAId, hasOverridePermission: true, isOwner: false);
        await using (db)
        {
            var act = () => checker.CheckAsync(_customerLimitedId, 3000m, CancellationToken.None);
            var ex = await act.Should().ThrowAsync<DomainValidationException>();
            ex.Which.Code.Should().Be("credit_limit_approval_required");
        }
    }

    [Fact]
    public async Task CheckAsync_WhenProjectedBalanceExceedsCreditLimit_OwnerDirectOverridePassesAndAudits()
    {
        // Limit: 10000, Existing: 8000. New credit: 3000 -> Projected: 11000 > 10000
        var (db, checker, auditWriter) = await CreateCheckerAsync(_branchAId, hasOverridePermission: true, isOwner: true);
        await using (db)
        {
            var result = await checker.CheckAsync(_customerLimitedId, 3000m, CancellationToken.None);
            result.Breached.Should().BeTrue();
            result.OwnerDirectOverride.Should().BeTrue();
            result.Deviation.Should().Be(1000m);

            await checker.RecordAuditAsync(_branchAId, Guid.NewGuid(), "INV-TEST", result, CancellationToken.None);
            auditWriter.WrittenEntries.Should().ContainSingle();
            var audit = auditWriter.WrittenEntries[0];
            audit.action.Should().Be("sales.credit_limit_overridden");
            audit.entityId.Should().Be(_customerLimitedId.ToString());
        }
    }

    [Fact]
    public async Task CrossBranchApprovalReuse_UnderRestrictedRls_UniqueViolationMapsTo409Conflict()
    {
        var requesterId = Guid.NewGuid();
        var approverId = Guid.NewGuid();
        var ownerRoleId = Guid.NewGuid();
        var approvalId = Guid.NewGuid();

        // Seed a branchless approved CreditLimitBreach request already attached to a Sale in Branch A
        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"
                INSERT INTO roles (id, tenant_id, name, is_owner)
                VALUES (@rid, @tid, @rname, true);
                INSERT INTO users (id, tenant_id, email, password_hash, display_name, is_active, token_version, created_at)
                VALUES
                    (@req, @tid, @reqEmail, 'hash', 'Worker Req', true, 1, now()),
                    (@app, @tid, @appEmail, 'hash', 'Owner App', true, 1, now());
                INSERT INTO user_role_assignments (user_id, role_id, branch_id)
                VALUES (@app, @rid, NULL);
                INSERT INTO approval_requests (
                    id, tenant_id, branch_id, operation_type, entity_type, entity_id,
                    requester_user_id, requester_device_id, requested_at, requested_value, baseline_value,
                    decision, approver_user_id, approver_device_id, decided_at
                ) VALUES (
                    @aid, @tid, NULL, @op, 'Customer', @cid,
                    @req, 'dev-req', now(), 15000, 10000,
                    'Approved', @app, 'dev-app', now()
                );
                INSERT INTO sales (
                    id, tenant_id, branch_id, invoice_number, invoice_type, sale_date,
                    customer_id, total_taxable, total_cgst, total_sgst, grand_total, discount, amount_paid,
                    status, created_by, created_at, credit_limit_approval_request_id
                ) VALUES (
                    @sid, @tid, @ba, 'CA-RLS-1', 'TaxInvoice', now(),
                    @cust, 100, 9, 9, 118, 0, 0,
                    'Active', @req, now(), @aid
                );", conn);
            cmd.Parameters.AddWithValue("reqEmail", $"req-{requesterId:N}@test.local");
            cmd.Parameters.AddWithValue("appEmail", $"app-{approverId:N}@test.local");
            cmd.Parameters.AddWithValue("rid", ownerRoleId);
            cmd.Parameters.AddWithValue("rname", $"Owner-{ownerRoleId:N}");
            cmd.Parameters.AddWithValue("aid", approvalId);
            cmd.Parameters.AddWithValue("tid", _tenantId);
            cmd.Parameters.AddWithValue("op", ApprovalOperationTypes.CreditLimitBreach);
            cmd.Parameters.AddWithValue("cid", _customerLimitedId.ToString());
            cmd.Parameters.AddWithValue("cust", _customerLimitedId);
            cmd.Parameters.AddWithValue("req", requesterId);
            cmd.Parameters.AddWithValue("app", approverId);
            cmd.Parameters.AddWithValue("sid", Guid.NewGuid());
            cmd.Parameters.AddWithValue("ba", _branchAId);
            await cmd.ExecuteNonQueryAsync();
        }

        // Open storeos_app restricted strictly to Branch B (AllBranches = false)
        var restrictedScope = new TestAccessScope
        {
            TenantId = _tenantId,
            UserId = requesterId,
            BranchIds = new HashSet<Guid> { _branchBId }
        };
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .AddInterceptors(new RlsSessionInterceptor(restrictedScope))
            .Options;

        await using var db = new MuhaasibDbContext(options, restrictedScope);
        await db.Database.BeginTransactionAsync();

        var ledgerService = new CustomerLedgerService(db, restrictedScope);
        var checker = new CreditLimitChecker(db, ledgerService, restrictedScope, new SpyAuditWriter());

        // Pre-check misses the Branch A sale because PostgreSQL RLS hides it from Branch B-only storeos_app
        var check = await checker.CheckAsync(_customerLimitedId, 3000m, approvalId, CancellationToken.None);
        check.ApprovalRequestId.Should().Be(approvalId);

        // Saving a Branch B sale reusing the same approval hits the tenant-global unique index
        var saleB = Sale.CreateTaxInvoice(
            _tenantId, _branchBId, "CB-RLS-2", DateTimeOffset.UtcNow,
            _customerLimitedId, "Limited Customer", null,
            100m, 9m, 9m, 118m, 0m, 0m,
            null, null, null, requesterId, DateTimeOffset.UtcNow);
        saleB.AttachCreditLimitApproval(approvalId);
        db.Sales.Add(saleB);

        var act = () => db.SaveChangesAsync(CancellationToken.None);
        var dbEx = (await act.Should().ThrowAsync<DbUpdateException>()).Which;
        dbEx.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be("ix_sales_tenant_credit_limit_approval");

        // ExceptionHandlingMiddleware maps the named unique violation to 409 credit_limit_approval_already_used
        var httpContext = new DefaultHttpContext();
        var bodyStream = new MemoryStream();
        httpContext.Response.Body = bodyStream;
        var correlation = new TestCorrelationAccessor();
        var middleware = new ExceptionHandlingMiddleware(_ => throw dbEx, NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(httpContext, correlation);

        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        bodyStream.Position = 0;
        using var reader = new StreamReader(bodyStream);
        var json = await reader.ReadToEndAsync();
        json.Should().Contain("credit_limit_approval_already_used");
    }

    private sealed class TestCorrelationAccessor : ICorrelationContextAccessor
    {
        public string CorrelationId { get; set; } = "test-corr-id";
    }

    [Fact]
    public async Task CheckAsync_CrossBranchBalance_ConsolidatesExistingDebitsFromAllBranchesRegardlessOfCurrentCheckoutBranch()
    {
        // Even though existing 8000 balance is split (5000 at Branch A, 3000 at Branch B),
        // checkout occurring at Branch B still sums both to 8000 and blocks a 2500 credit (projected 10500 > 10000).
        var (db, checker, _) = await CreateCheckerAsync(_branchBId, hasOverridePermission: false);
        await using (db)
        {
            var act = () => checker.CheckAsync(_customerLimitedId, 2500m, CancellationToken.None);
            var ex = await act.Should().ThrowAsync<DomainValidationException>();
            ex.Which.Code.Should().Be("credit_limit_approval_required");
            ex.Which.Message.Should().Contain("10500.00");
        }
    }
}
