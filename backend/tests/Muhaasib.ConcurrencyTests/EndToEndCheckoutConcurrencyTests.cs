using System.Collections.Concurrent;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Customers;
using Muhaasib.Infrastructure.Inventory;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Sales;
using Muhaasib.Infrastructure.Security;
using Muhaasib.IntegrationTests;

namespace Muhaasib.ConcurrencyTests;

[Collection("postgres")]
public class EndToEndCheckoutConcurrencyTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();

    public EndToEndCheckoutConcurrencyTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("E2E Conc Tenant", subdomain: "e2e-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "EE1", "E2E Branch");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            DELETE FROM customer_savings_ledger_entries WHERE tenant_id = @t;
            DELETE FROM customer_savings_accounts WHERE tenant_id = @t;
            DELETE FROM customer_payments WHERE tenant_id = @t;
            DELETE FROM customer_ledger_entries WHERE tenant_id = @t;
            DELETE FROM pending_stock_discrepancies WHERE tenant_id = @t;
            DELETE FROM sale_items WHERE tenant_id = @t;
            DELETE FROM sales WHERE tenant_id = @t;
            DELETE FROM approval_requests WHERE tenant_id = @t;
            DELETE FROM customers WHERE tenant_id = @t;
            DELETE FROM idempotency_keys WHERE tenant_id = @t;
            DELETE FROM inventory_cost_history WHERE tenant_id = @t;
            DELETE FROM inventory_movements WHERE tenant_id = @t;
            DELETE FROM inventory_imeis WHERE tenant_id = @t;
            DELETE FROM branch_inventory WHERE tenant_id = @t;
            DELETE FROM products WHERE tenant_id = @t;
            DELETE FROM invoice_sequences WHERE tenant_id = @t;
            DELETE FROM user_role_assignments WHERE role_id IN (SELECT id FROM roles WHERE tenant_id = @t);
            DELETE FROM roles WHERE tenant_id = @t;
            DELETE FROM users WHERE tenant_id = @t;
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
        public IReadOnlySet<string> Permissions { get; init; } = new HashSet<string> { "pos:checkout", "inventory:manage" };
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;

        public bool HasBranchAccess(Guid branchId) => BranchIds.Contains(branchId);
        public bool HasPermission(string permissionCode) => Permissions.Contains(permissionCode);
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    private class NoOpAuditWriter : IAuditWriter
    {
        public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId, object? changes, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private IServiceProvider BuildServiceProvider(Guid userId)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning));

        var scope = new TestAccessScope
        {
            TenantId = _tenantId,
            UserId = userId,
            BranchIds = new HashSet<Guid> { _branchId }
        };
        services.AddSingleton<IAccessScope>(scope);

        var branchContext = new MutableBranchContext { CurrentBranchId = _branchId };
        services.AddSingleton<IBranchContext>(branchContext);

        var interceptor = new RlsSessionInterceptor(scope);
        services.AddDbContext<MuhaasibDbContext>(options =>
        {
            options.UseNpgsql(_fixture.AppConnectionString);
            options.AddInterceptors(interceptor);
        });

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IBusinessClock, Muhaasib.Infrastructure.Time.BusinessClock>();
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<MuhaasibDbContext>());
        services.AddScoped<IInventoryStockService, InventoryStockService>();
        services.AddScoped<ICustomerLedgerService, CustomerLedgerService>();
        services.AddScoped<IInvoiceSequenceAllocator, InvoiceSequenceAllocator>();
        services.AddScoped<IAuditWriter, NoOpAuditWriter>();
        services.AddScoped<PricingResolver>();
        services.AddScoped<CreditLimitChecker>();
        services.AddScoped<IdempotencyReplayFlag>();
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();

        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(typeof(CheckoutHandler).Assembly);
            cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.ValidationBehavior<,>));
            cfg.AddOpenBehavior(typeof(SerializationRetryBehavior<,>));
            cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.AuthorizationBehavior<,>));
            cfg.AddOpenBehavior(typeof(TransactionBehavior<,>));
            cfg.AddOpenBehavior(typeof(Muhaasib.Application.Behaviors.IdempotencyBehavior<,>));
        });

        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Scenario1_LastUnitRace_RunFiveIterations()
    {
        for (var iteration = 1; iteration <= 5; iteration++)
        {
            var product = Product.Create(_tenantId, $"Last Unit Item It{iteration}", "Kitchen Accessories", 500m, 200m, 18m, "73239390");
            var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(_fixture.OwnerConnectionString)
                .Options;
            await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
            {
                db.Products.Add(product);
                var inv = BranchInventory.Create(_tenantId, _branchId, product.Id);
                inv.IncreaseStock(1, 200m);
                db.BranchInventories.Add(inv);
                await db.SaveChangesAsync();
            }

            var successBag = new ConcurrentBag<CheckoutResult>();
            var failureBag = new ConcurrentBag<Exception>();

            var tasks = Enumerable.Range(1, 5).Select(async i =>
            {
                var sp = BuildServiceProvider(Guid.NewGuid());
                using var serviceScope = sp.CreateScope();
                var mediator = serviceScope.ServiceProvider.GetRequiredService<IMediator>();

                var cmd = new CheckoutCommand(
                    Lines: new List<CheckoutCartLine> { new(product.Id, 1, null, false, null) },
                    CustomerId: null,
                    WalkInCustomerName: $"Racer {i}",
                    InvoiceDiscount: 0m,
                    InvoiceType: InvoiceType.TaxInvoice,
                    Payments: new List<CheckoutPayment> { new(PaymentMode.Cash, 500m) },
                    Description: "Race last unit"
                )
                { IdempotencyKey = Guid.NewGuid().ToString() };

                try
                {
                    var result = await mediator.Send(cmd);
                    successBag.Add(result);
                }
                catch (Exception ex)
                {
                    failureBag.Add(ex);
                }
            });

            await Task.WhenAll(tasks);

            // Under ReadCommitted + FOR UPDATE on branch_inventory and invoice_sequences, all 5
            // checkouts must succeed without serialization_conflict or negative stock.
            failureBag.Should().BeEmpty($"Iteration {iteration}: ReadCommitted checkout contention must not fail");
            successBag.Should().HaveCount(5, $"Iteration {iteration}: all 5 checkouts must succeed");

            const int expectedDiscrepancies = 4;
            successBag.Count(r => !r.HasStockDiscrepancies).Should().Be(1, $"Iteration {iteration}: exactly 1 checkout consumes the last unit");
            successBag.Count(r => r.HasStockDiscrepancies).Should().Be(expectedDiscrepancies, $"Iteration {iteration}: every other succeeding checkout creates a pending discrepancy");

            await using (var dbVerify = new MuhaasibDbContext(options, new NullAccessScope()))
            {
                var invVerify = await dbVerify.BranchInventories.IgnoreQueryFilters()
                    .FirstAsync(bi => bi.TenantId == _tenantId && bi.BranchId == _branchId && bi.ProductId == product.Id);
                invVerify.StockQty.Should().Be(0);

                var discrepancies = await dbVerify.PendingStockDiscrepancies.IgnoreQueryFilters()
                    .Where(d => d.TenantId == _tenantId && d.BranchId == _branchId && d.ProductId == product.Id)
                    .ToListAsync();
                discrepancies.Should().HaveCount(expectedDiscrepancies);
                discrepancies.Should().OnlyContain(d =>
                    d.AvailableQtyBeforeSale == 0
                    && d.ShortageQty == 1
                    && d.Status == StockDiscrepancyStatus.Pending);
            }
        }
    }

    [Fact]
    public async Task Scenario2_ImeiDoubleSell_RunFiveIterations()
    {
        for (var iteration = 1; iteration <= 5; iteration++)
        {
            var product = Product.Create(_tenantId, $"Exclusive Cooker It{iteration}", "Pressure Cooker", 80000m, 60000m, 18m, "76151011");
            var imeiNumber = $"35999999{iteration:D7}";

            var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(_fixture.OwnerConnectionString)
                .Options;
            await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
            {
                db.Products.Add(product);
                var inv = BranchInventory.Create(_tenantId, _branchId, product.Id);
                inv.IncreaseStock(1, 60000m);
                db.BranchInventories.Add(inv);

                var imei = InventoryImei.Create(
                    _tenantId, _branchId, product.Id, null,
                    imeiNumber, DateOnly.FromDateTime(DateTime.UtcNow), 60000m);
                db.InventoryImeis.Add(imei);
                await db.SaveChangesAsync();
            }

            var successBag = new ConcurrentBag<CheckoutResult>();
            var failureBag = new ConcurrentBag<Exception>();

            var tasks = Enumerable.Range(1, 3).Select(async i =>
            {
                var sp = BuildServiceProvider(Guid.NewGuid());
                using var serviceScope = sp.CreateScope();
                var mediator = serviceScope.ServiceProvider.GetRequiredService<IMediator>();

                var cmd = new CheckoutCommand(
                    Lines: new List<CheckoutCartLine> { new(product.Id, 1, imeiNumber, false, null) },
                    CustomerId: null,
                    WalkInCustomerName: $"IMEI Buyer {i}",
                    InvoiceDiscount: 0m,
                    InvoiceType: InvoiceType.TaxInvoice,
                    Payments: new List<CheckoutPayment> { new(PaymentMode.Cash, 80000m) },
                    Description: "IMEI double sell test"
                )
                { IdempotencyKey = Guid.NewGuid().ToString() };

                try
                {
                    var result = await mediator.Send(cmd);
                    successBag.Add(result);
                }
                catch (Exception ex)
                {
                    failureBag.Add(ex);
                }
            });

            await Task.WhenAll(tasks);

            successBag.Should().HaveCount(1, $"Iteration {iteration}: exactly 1 checkout must succeed for exclusive IMEI");
            failureBag.Should().HaveCount(2, $"Iteration {iteration}: exactly 2 checkouts must fail");

            var acceptableCodes = new HashSet<string> { "imei_not_available", "insufficient_stock" };
            foreach (var ex in failureBag)
            {
                ex.Should().BeOfType<DomainValidationException>();
                acceptableCodes.Should().Contain(((DomainValidationException)ex).Code);
            }

            var winningSale = successBag.First();
            await using (var dbVerify = new MuhaasibDbContext(options, new NullAccessScope()))
            {
                var imeiRow = await dbVerify.InventoryImeis.IgnoreQueryFilters()
                    .FirstAsync(i => i.TenantId == _tenantId && i.Imei == imeiNumber);
                imeiRow.Status.Should().Be(ImeiStatus.Sold);
                imeiRow.SaleId.Should().Be(winningSale.SaleId);
                imeiRow.SaleItemId.Should().NotBeNull();
                imeiRow.SaleItemId.Should().NotBe(Guid.Empty);

                var saleItem = await dbVerify.SaleItems.IgnoreQueryFilters()
                    .FirstAsync(si => si.Id == imeiRow.SaleItemId!.Value);
                saleItem.SaleId.Should().Be(winningSale.SaleId);
            }
        }
    }

    [Fact]
    public async Task Scenario3_ParallelInvoiceNumbering_RunFiveIterations()
    {
        for (var iteration = 1; iteration <= 5; iteration++)
        {
            var product = Product.Create(_tenantId, $"Bulk Item It{iteration}", "Cookware", 100m, 50m, 18m, "73239390");
            var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(_fixture.OwnerConnectionString)
                .Options;
            await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
            {
                db.Products.Add(product);
                var inv = BranchInventory.Create(_tenantId, _branchId, product.Id);
                inv.IncreaseStock(50, 50m);
                db.BranchInventories.Add(inv);
                await db.SaveChangesAsync();
            }

            var resultsBag = new ConcurrentBag<CheckoutResult>();

            var tasks = Enumerable.Range(1, 20).Select(async i =>
            {
                var sp = BuildServiceProvider(Guid.NewGuid());
                using var serviceScope = sp.CreateScope();
                var mediator = serviceScope.ServiceProvider.GetRequiredService<IMediator>();

                var cmd = new CheckoutCommand(
                    Lines: new List<CheckoutCartLine> { new(product.Id, 1, null, false, null) },
                    CustomerId: null,
                    WalkInCustomerName: $"Sequential Buyer {i}",
                    InvoiceDiscount: 0m,
                    InvoiceType: InvoiceType.TaxInvoice,
                    Payments: new List<CheckoutPayment> { new(PaymentMode.Cash, 100m) },
                    Description: "Invoice numbering contention"
                )
                { IdempotencyKey = Guid.NewGuid().ToString() };

                var res = await mediator.Send(cmd);
                res.Should().NotBeNull();
                resultsBag.Add(res);
            });

            await Task.WhenAll(tasks);

            resultsBag.Should().HaveCount(20, $"Iteration {iteration}: all 20 checkouts must succeed without client retries");
            var invoiceNumbers = resultsBag.Select(r => r.InvoiceNumber).ToList();
            invoiceNumbers.Distinct().Should().HaveCount(20, $"Iteration {iteration}: all 20 invoice numbers must be unique");

            var parsedSeqs = invoiceNumbers
                .Select(n => int.Parse(n[(n.LastIndexOf('/') + 1)..]))
                .OrderBy(x => x)
                .ToList();
            parsedSeqs.Should().Equal(Enumerable.Range(parsedSeqs[0], 20),
                $"Iteration {iteration}: invoice numbers must form an exact consecutive gapless run");

            await using (var dbVerify = new MuhaasibDbContext(options, new NullAccessScope()))
            {
                var distinctDbInvoices = await dbVerify.Sales.IgnoreQueryFilters()
                    .Where(s => s.TenantId == _tenantId && invoiceNumbers.Contains(s.InvoiceNumber))
                    .Select(s => s.InvoiceNumber)
                    .Distinct()
                    .CountAsync();
                distinctDbInvoices.Should().Be(20);
            }
        }
    }

    [Fact]
    public async Task Scenario4_SameCustomerCreditLimitAndTotalPurchases_NoWriteSkewOrLostUpdate()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        var product = Product.Create(_tenantId, "Credit Test Item", "Cookware", 600m, 300m, 18m, "73239390");
        var creditCustomer = Customer.Create(_tenantId, "Credit Limit Buyer", "9999900001", null, creditLimitBreachMode: CreditLimitBreachMode.HardBlock);
        creditCustomer.SetCreditLimit(1000m);
        var paidCustomer = Customer.Create(_tenantId, "Paid Total Buyer", "9999900002", null);

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            db.Products.Add(product);
            var inv = BranchInventory.Create(_tenantId, _branchId, product.Id);
            inv.IncreaseStock(20, 300m);
            db.BranchInventories.Add(inv);
            db.Customers.AddRange(creditCustomer, paidCustomer);
            await db.SaveChangesAsync();
        }

        // Part A: 4 concurrent credit checkouts of 600 against limit 1000 (HARD_BLOCK)
        var creditSuccesses = new ConcurrentBag<CheckoutResult>();
        var creditFailures = new ConcurrentBag<Exception>();
        var creditTasks = Enumerable.Range(1, 4).Select(async _ =>
        {
            var sp = BuildServiceProvider(Guid.NewGuid());
            using var serviceScope = sp.CreateScope();
            var mediator = serviceScope.ServiceProvider.GetRequiredService<IMediator>();
            var cmd = new CheckoutCommand(
                Lines: new List<CheckoutCartLine> { new(product.Id, 1, null, false, null) },
                CustomerId: creditCustomer.Id,
                WalkInCustomerName: null,
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: Array.Empty<CheckoutPayment>(),
                Description: "Concurrent credit limit race")
            { IdempotencyKey = Guid.NewGuid().ToString() };

            try { creditSuccesses.Add(await mediator.Send(cmd)); }
            catch (Exception ex) { creditFailures.Add(ex); }
        });
        await Task.WhenAll(creditTasks);

        creditSuccesses.Should().HaveCount(1, "customer row FOR UPDATE must serialize concurrent credit checks");
        creditFailures.Should().HaveCount(3);
        creditFailures.Should().OnlyContain(ex =>
            ex is DomainValidationException && ((DomainValidationException)ex).Code == "credit_limit_hard_blocked");

        // Part B: 5 concurrent fully-paid checkouts of 600 for the same customer must not lose TotalPurchases updates
        var paidTasks = Enumerable.Range(1, 5).Select(async _ =>
        {
            var sp = BuildServiceProvider(Guid.NewGuid());
            using var serviceScope = sp.CreateScope();
            var mediator = serviceScope.ServiceProvider.GetRequiredService<IMediator>();
            var cmd = new CheckoutCommand(
                Lines: new List<CheckoutCartLine> { new(product.Id, 1, null, false, null) },
                CustomerId: paidCustomer.Id,
                WalkInCustomerName: null,
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new List<CheckoutPayment> { new(PaymentMode.Cash, 600m) },
                Description: "Concurrent TotalPurchases update")
            { IdempotencyKey = Guid.NewGuid().ToString() };

            var res = await mediator.Send(cmd);
            res.GrandTotal.Should().Be(600m);
        });
        await Task.WhenAll(paidTasks);

        await using (var dbVerify = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var creditCustDb = await dbVerify.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == creditCustomer.Id);
            creditCustDb.TotalPurchases.Should().Be(600m);

            var paidCustDb = await dbVerify.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == paidCustomer.Id);
            paidCustDb.TotalPurchases.Should().Be(3000m);
        }
    }

    [Fact]
    public async Task Scenario5_SingleUseExcessDiscountApproval_CannotBeReusedConcurrently()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        var now = DateTimeOffset.UtcNow;
        var worker = User.Create(_tenantId, $"worker-{Guid.NewGuid():N}@test.local", "hash", "Worker");
        var owner = User.Create(_tenantId, $"owner-{Guid.NewGuid():N}@test.local", "hash", "Owner");
        var ownerRole = Role.Create(_tenantId, $"Owner-{Guid.NewGuid():N}", isOwner: true);
        var product = Product.Create(_tenantId, "Discount Approval Item", "Cookware", 1000m, 500m, 18m, "73239390");
        var approval = ApprovalRequest.Create(
            _tenantId,
            _branchId,
            ApprovalOperationTypes.ExcessDiscount,
            "Sale",
            null,
            worker.Id,
            "dev-worker",
            now,
            requestedValue: 200m,
            requestReason: "Single-use concurrency test");
        approval.Approve(owner.Id, "dev-owner", now.AddSeconds(1), "ok");

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            db.Users.AddRange(worker, owner);
            db.Roles.Add(ownerRole);
            db.Products.Add(product);
            var inv = BranchInventory.Create(_tenantId, _branchId, product.Id);
            inv.IncreaseStock(20, 500m);
            db.BranchInventories.Add(inv);
            db.ApprovalRequests.Add(approval);
            await db.SaveChangesAsync();
        }

        await using (var conn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await conn.OpenAsync();
            await using var roleCmd = new NpgsqlCommand(
                "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, NULL);", conn);
            roleCmd.Parameters.AddWithValue("uId", owner.Id);
            roleCmd.Parameters.AddWithValue("rId", ownerRole.Id);
            await roleCmd.ExecuteNonQueryAsync();
        }

        var successes = new ConcurrentBag<CheckoutResult>();
        var failures = new ConcurrentBag<Exception>();
        var tasks = Enumerable.Range(1, 4).Select(async _ =>
        {
            var sp = BuildServiceProvider(worker.Id);
            using var serviceScope = sp.CreateScope();
            var mediator = serviceScope.ServiceProvider.GetRequiredService<IMediator>();
            var cmd = new CheckoutCommand(
                Lines: new List<CheckoutCartLine> { new(product.Id, 1, null, false, null) },
                CustomerId: null,
                WalkInCustomerName: "Discount Racer",
                InvoiceDiscount: 200m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new List<CheckoutPayment> { new(PaymentMode.Cash, 800m) },
                Description: "Approval reuse race",
                ExcessDiscountApprovalRequestId: approval.Id)
            { IdempotencyKey = Guid.NewGuid().ToString() };

            try { successes.Add(await mediator.Send(cmd)); }
            catch (Exception ex) { failures.Add(ex); }
        });
        await Task.WhenAll(tasks);

        successes.Should().HaveCount(1, "approval_requests FOR UPDATE must prevent concurrent single-use approval reuse");
        failures.Should().HaveCount(3);
        failures.Should().OnlyContain(ex =>
            ex is DomainValidationException && ((DomainValidationException)ex).Code == "excess_discount_approval_required");
    }

    [Fact]
    public async Task Scenario6_ConcurrentSavingsRedemption_CannotOverdraft()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        var now = DateTimeOffset.UtcNow;
        var businessDate = DateOnly.FromDateTime(now.UtcDateTime);
        var recorder = User.Create(_tenantId, $"sav-{Guid.NewGuid():N}@test.local", "hash", "Recorder");
        var product = Product.Create(_tenantId, "Savings Redeem Item", "Cookware", 800m, 400m, 18m, "73239390");
        var customer = Customer.Create(_tenantId, "Savings Customer", "9999900003", null);
        var account = CustomerSavingsAccount.Create(_tenantId, customer.Id, recorder.Id, "dev-1", now);
        var deposit = CustomerSavingsLedgerEntry.CreateDeposit(
            _tenantId, account.Id, customer.Id, _branchId, 1000m, businessDate,
            PaymentMode.Cash, null, "DEP-1", "Initial deposit", recorder.Id, "dev-1", Guid.NewGuid().ToString(), now);

        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            db.Users.Add(recorder);
            db.Products.Add(product);
            var inv = BranchInventory.Create(_tenantId, _branchId, product.Id);
            inv.IncreaseStock(20, 400m);
            db.BranchInventories.Add(inv);
            db.Customers.Add(customer);
            db.Set<CustomerSavingsAccount>().Add(account);
            db.Set<CustomerSavingsLedgerEntry>().Add(deposit);
            await db.SaveChangesAsync();
        }

        var successes = new ConcurrentBag<CheckoutResult>();
        var failures = new ConcurrentBag<Exception>();
        var tasks = Enumerable.Range(1, 4).Select(async _ =>
        {
            var sp = BuildServiceProvider(recorder.Id);
            using var serviceScope = sp.CreateScope();
            var mediator = serviceScope.ServiceProvider.GetRequiredService<IMediator>();
            var cmd = new CheckoutCommand(
                Lines: new List<CheckoutCartLine> { new(product.Id, 1, null, false, null) },
                CustomerId: customer.Id,
                WalkInCustomerName: null,
                InvoiceDiscount: 0m,
                InvoiceType: InvoiceType.TaxInvoice,
                Payments: new List<CheckoutPayment> { new(PaymentMode.SavingsRedemption, 800m) },
                Description: "Savings redemption race")
            { IdempotencyKey = Guid.NewGuid().ToString() };

            try { successes.Add(await mediator.Send(cmd)); }
            catch (Exception ex) { failures.Add(ex); }
        });
        await Task.WhenAll(tasks);

        successes.Should().HaveCount(1, "customer_savings_accounts FOR UPDATE must prevent concurrent overdraft");
        failures.Should().HaveCount(3);
        failures.Should().OnlyContain(ex =>
            ex is DomainValidationException && ((DomainValidationException)ex).Code == "insufficient_savings_balance");

        await using (var dbVerify = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var balance = await dbVerify.Set<CustomerSavingsLedgerEntry>().IgnoreQueryFilters()
                .Where(e => e.TenantId == _tenantId && e.SavingsAccountId == account.Id)
                .SumAsync(e => e.Credit - e.Debit);
            balance.Should().Be(200m);
        }
    }
}
