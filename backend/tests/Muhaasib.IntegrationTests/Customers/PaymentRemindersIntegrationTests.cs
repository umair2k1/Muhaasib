using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.PaymentReminders.GetOverdueBills;
using Muhaasib.Application.Customers.PaymentReminders.GetPaymentReminderDraft;
using Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Sales.SetSaleDueDate;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Customers;

[Collection("postgres")]
public class PaymentRemindersIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _branchAOnlyUserId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();
    private readonly Guid _otherCustomerId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();

    private string _ownerToken = default!;
    private string _branchAOnlyToken = default!;
    private DateOnly _today;
    private DateTimeOffset _now;

    public PaymentRemindersIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("ObjectStorage:Endpoint", "http://127.0.0.1:9000");
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        using (var clockScope = _factory.Services.CreateScope())
        {
            var clock = clockScope.ServiceProvider.GetRequiredService<IBusinessClock>();
            _today = clock.BusinessDate;
            _now = clock.UtcNow;
        }

        var passwordHash = _hasher.Hash("Password123!");
        await using var db = CreateOwnerDb();

        var tenant = Tenant.Create("Reminders Tenant", subdomain: "rem-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "SA", "Shop Alpha");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var branchB = Branch.Create(_tenantId, "SB", "Shop Beta");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.Add(branchB);

        db.Settings.Add(Setting.Create(
            _tenantId,
            _branchAId,
            "shop_profile",
            JsonSerializer.Serialize(new { shopName = "Sharma Electronics" })));

        var ownerRole = Role.Create(_tenantId, "Owner");
        db.Roles.Add(ownerRole);
        db.RolePermissions.Add(RolePermission.Create(ownerRole.Id, PermissionCatalog.PosCheckout));
        db.RolePermissions.Add(RolePermission.Create(ownerRole.Id, PermissionCatalog.SettingsManage));

        var role = Role.Create(_tenantId, "Staff");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);
        db.RolePermissions.Add(RolePermission.Create(_roleId, PermissionCatalog.PosCheckout));

        var ownerUser = User.Create(_tenantId, $"owner@{_tenantId:N}.test", passwordHash, "Owner User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(ownerUser, _ownerUserId);
        db.Users.Add(ownerUser);
        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchBId, isDefault: false));

        var branchAUser = User.Create(_tenantId, $"ba@{_tenantId:N}.test", passwordHash, "Shop A Worker");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(branchAUser, _branchAOnlyUserId);
        db.Users.Add(branchAUser);
        db.UserBranches.Add(UserBranch.Create(_branchAOnlyUserId, _branchAId, isDefault: true));
        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_branchAOnlyUserId, _roleId, _branchAId));

        var customer = Customer.Create(_tenantId, "Meera Joshi", "9811122233", null);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, _customerId);
        customer.SetCreditLimit(50000m);
        db.Customers.Add(customer);

        var otherCustomer = Customer.Create(_tenantId, "Ravi Kapoor", "9844455566", null);
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(otherCustomer, _otherCustomerId);
        otherCustomer.SetCreditLimit(50000m);
        db.Customers.Add(otherCustomer);

        var product = Product.Create(_tenantId, "Power Bank", "Accessories", 1000m, 500m, 0m, null, _now);
        typeof(Product).GetProperty(nameof(Product.Id))!.SetValue(product, _productId);
        db.Products.Add(product);
        var invA = BranchInventory.Create(_tenantId, _branchAId, _productId);
        invA.IncreaseStock(20, 500m);
        var invB = BranchInventory.Create(_tenantId, _branchBId, _productId);
        invB.IncreaseStock(20, 500m);
        db.BranchInventories.Add(invA);
        db.BranchInventories.Add(invB);

        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO public.user_role_assignments (user_id, role_id, branch_id) VALUES ({_ownerUserId}, {ownerRole.Id}, NULL);");
        await _fixture.ApplyPostMigrateAsync();

        _ownerToken = await LoginAsync($"owner@{_tenantId:N}.test", "Password123!");
        _branchAOnlyToken = await LoginAsync($"ba@{_tenantId:N}.test", "Password123!");
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT public.delete_tenant_data_for_restore(@t); DELETE FROM public.tenants WHERE id = @t;";
        cmd.Parameters.AddWithValue("t", _tenantId);
        await cmd.ExecuteNonQueryAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Checkout_WithDueDate_ValidatesAndPersistsOnUdhaarSale()
    {
        var dueDate = _today.AddDays(10);

        // Valid udhaar checkout with due date
        var okResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _ownerToken,
            _branchAId,
            new
            {
                Lines = new[] { new { ProductId = _productId, Qty = 1, IsGift = false } },
                CustomerId = _customerId,
                InvoiceDiscount = 0m,
                InvoiceType = InvoiceType.TaxInvoice,
                Payments = Array.Empty<object>(),
                DueDate = dueDate
            },
            Guid.NewGuid().ToString("N")));

        okResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var checkout = (await okResp.Content.ReadFromJsonAsync<CheckoutResult>())!;
        checkout.DueDate.Should().Be(dueDate);
        checkout.Balance.Should().Be(1000m);

        // Sale detail exposes due date
        var detailResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get, $"/api/sales/{checkout.SaleId}", _ownerToken, _branchAId));
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail = (await detailResp.Content.ReadFromJsonAsync<SaleDetailDto>())!;
        detail.DueDate.Should().Be(dueDate);

        // Reject due date on Estimate
        var estResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _ownerToken,
            _branchAId,
            new
            {
                Lines = new[] { new { ProductId = _productId, Qty = 1, IsGift = false } },
                CustomerId = _customerId,
                InvoiceDiscount = 0m,
                InvoiceType = InvoiceType.Estimate,
                Payments = Array.Empty<object>(),
                DueDate = dueDate
            },
            Guid.NewGuid().ToString("N")));
        estResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Reject due date on walk-in sale
        var walkInResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _ownerToken,
            _branchAId,
            new
            {
                Lines = new[] { new { ProductId = _productId, Qty = 1, IsGift = false } },
                WalkInCustomerName = "Cash Buyer",
                InvoiceDiscount = 0m,
                InvoiceType = InvoiceType.TaxInvoice,
                Payments = Array.Empty<object>(),
                DueDate = dueDate
            },
            Guid.NewGuid().ToString("N")));
        walkInResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Reject due date on fully paid sale
        var paidResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Post,
            "/api/pos/checkout",
            _ownerToken,
            _branchAId,
            new
            {
                Lines = new[] { new { ProductId = _productId, Qty = 1, IsGift = false } },
                CustomerId = _customerId,
                InvoiceDiscount = 0m,
                InvoiceType = InvoiceType.TaxInvoice,
                Payments = new[] { new { PaymentMode = PaymentMode.Cash, Amount = 1000m } },
                DueDate = dueDate
            },
            Guid.NewGuid().ToString("N")));
        paidResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SetSaleDueDate_OverdueReport_Draft_Logging_AppendOnly_AndBackupRoundtrip()
    {
        var sale10DaysOverdue = await SeedUdhaarSaleAsync(_branchAId, _customerId, "SA/26-27/0010", 1200m, 200m, _today.AddDays(-10));
        var sale3DaysOverdue = await SeedUdhaarSaleAsync(_branchBId, _otherCustomerId, "SB/26-27/0020", 800m, 0m, _today.AddDays(-3));
        var saleUpcoming = await SeedUdhaarSaleAsync(_branchAId, _customerId, "SA/26-27/0030", 500m, 0m, _today.AddDays(5));
        var saleUndated = await SeedUdhaarSaleAsync(_branchAId, _customerId, "SA/26-27/0040", 300m, 0m, null);

        // PATCH due date: set on undated sale, update, then clear (with idempotency key to verify backup receipt preservation)
        var dueDateIdemKey = Guid.NewGuid().ToString();
        var setResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Patch, $"/api/sales/{saleUndated}/due-date", _ownerToken, _branchAId,
            new { DueDate = _today.AddDays(-1) }, dueDateIdemKey));
        setResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var setResult = (await setResp.Content.ReadFromJsonAsync<SaleDueDateResult>())!;
        setResult.DueDate.Should().Be(_today.AddDays(-1));

        var clearResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Patch, $"/api/sales/{saleUndated}/due-date", _ownerToken, _branchAId,
            new { DueDate = (DateOnly?)null }));
        clearResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await clearResp.Content.ReadFromJsonAsync<SaleDueDateResult>())!.DueDate.Should().BeNull();

        // Cross-shop worker can update due date per req §4.3; re-verify explicit branchId filter and handler-level branch scope check below.
        var workerDueResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Patch, $"/api/sales/{sale3DaysOverdue}/due-date", _branchAOnlyToken, _branchAId,
            new { DueDate = _today.AddDays(-3) }));
        workerDueResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Restricted branch scope (AllBranches = false) cannot update branch B sale due date
        var restrictedAccess = new FixedBranchAccessScope(_tenantId, _branchAOnlyUserId, _branchAId);
        var restrictedOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .Options;
        await using (var restrictedDb = new MuhaasibDbContext(restrictedOpts, restrictedAccess))
        {
            await using var rtx = await restrictedDb.Database.BeginTransactionAsync();
            await restrictedDb.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('app.tenant_id', {_tenantId.ToString()}, true), set_config('app.all_branches', 'false', true), set_config('app.branch_ids', {_branchAId.ToString()}, true);");
            var handler = new SetSaleDueDateHandler(restrictedDb, restrictedAccess, new NoOpAuditWriter());
            var act = () => handler.Handle(new SetSaleDueDateCommand(sale3DaysOverdue, _today.AddDays(2)), CancellationToken.None);
            (await act.Should().ThrowAsync<Muhaasib.Domain.Exceptions.DomainValidationException>())
                .Which.Code.Should().BeOneOf("sale_not_found", "forbidden");
            await rtx.RollbackAsync();
        }

        // Draft reminder for bill-level (uses shop_profile shopName "Sharma Electronics" on Branch A)
        var draftResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            $"/api/customers/{_customerId}/payment-reminder-draft?saleId={sale10DaysOverdue}",
            _ownerToken,
            _branchAId));
        draftResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var draft = (await draftResp.Content.ReadFromJsonAsync<PaymentReminderDraftDto>())!;
        draft.ShopName.Should().Be("Sharma Electronics");
        draft.CustomerName.Should().Be("Meera Joshi");
        draft.InvoiceNumber.Should().Be("SA/26-27/0010");
        draft.AmountDue.Should().Be(1000m);
        draft.DaysOverdue.Should().Be(10);
        draft.Message.Should().Contain("Sharma Electronics");
        draft.Message.Should().Contain("Meera Joshi");
        draft.Message.Should().Contain("SA/26-27/0010");
        draft.Message.Should().Contain("1000.00");
        draft.WhatsAppUrl.Should().StartWith("https://wa.me/919811122233?text=");
        draft.SmsUrl.Should().StartWith("sms:919811122233?body=");

        // Draft consolidated reminder (total due across customer's active bills = 1000 + 500 + 300 = 1800)
        var consolidatedResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            $"/api/customers/{_customerId}/payment-reminder-draft",
            _ownerToken,
            _branchAId));
        consolidatedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var consolidated = (await consolidatedResp.Content.ReadFromJsonAsync<PaymentReminderDraftDto>())!;
        consolidated.AmountDue.Should().Be(1800m);
        consolidated.InvoiceNumber.Should().BeNull();
        consolidated.Message.Should().Contain("1800.00");

        // Record an unallocated account payment of 300 -> customer-level reminder must reflect net outstanding 1500 (not 1800)
        var unallocPayResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payments",
            _ownerToken,
            _branchAId,
            new { Amount = 300m, PaymentMode = PaymentMode.Cash, BranchId = _branchAId },
            Guid.NewGuid().ToString()));
        unallocPayResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var consolidatedAfterPayResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            $"/api/customers/{_customerId}/payment-reminder-draft",
            _ownerToken,
            _branchAId));
        consolidatedAfterPayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var consolidatedAfterPay = (await consolidatedAfterPayResp.Content.ReadFromJsonAsync<PaymentReminderDraftDto>())!;
        consolidatedAfterPay.AmountDue.Should().Be(1500m);
        consolidatedAfterPay.Message.Should().Contain("1500.00");

        // CheckoutCommand omits dueDate when null so pre-feature idempotency hashes stay identical
        var serializedCheckout = JsonSerializer.Serialize(
            new CheckoutCommand(
                Array.Empty<CheckoutCartLine>(),
                _customerId,
                null,
                0m,
                InvoiceType.TaxInvoice,
                Array.Empty<CheckoutPayment>(),
                null),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serializedCheckout.Should().NotContain("dueDate");

        // Reject cross-customer draft/log
        var mismatchDraft = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            $"/api/customers/{_otherCustomerId}/payment-reminder-draft?saleId={sale10DaysOverdue}",
            _ownerToken,
            _branchAId));
        mismatchDraft.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Log reminder with idempotency replay
        var idemKey = Guid.NewGuid().ToString();
        var logResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payment-reminders",
            _ownerToken,
            _branchAId,
            new { Channel = "WHATSAPP", SaleId = sale10DaysOverdue, Notes = "Called customer before WhatsApp" },
            idemKey));
        logResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var logged = (await logResp.Content.ReadFromJsonAsync<PaymentReminderDto>())!;
        logged.Channel.Should().Be(PaymentReminderChannel.WhatsApp);
        logged.AmountDueSnapshot.Should().Be(1000m);
        logged.SentByUserName.Should().Be("Owner User");
        logged.InvoiceNumber.Should().Be("SA/26-27/0010");

        var replayResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Post,
            $"/api/customers/{_customerId}/payment-reminders",
            _ownerToken,
            _branchAId,
            new { Channel = "WHATSAPP", SaleId = sale10DaysOverdue, Notes = "Called customer before WhatsApp" },
            idemKey));
        replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
        replayResp.Headers.TryGetValues("Idempotent-Replayed", out var replayValues).Should().BeTrue();
        replayValues!.Single().Should().Be("true");
        (await replayResp.Content.ReadFromJsonAsync<PaymentReminderDto>())!.Id.Should().Be(logged.Id);

        // History endpoint returns exactly one record
        var historyResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            $"/api/customers/{_customerId}/payment-reminders",
            _ownerToken,
            _branchAId));
        historyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var history = (await historyResp.Content.ReadFromJsonAsync<PagedResult<PaymentReminderDto>>())!;
        history.TotalCount.Should().Be(1);
        history.Items.Single().Id.Should().Be(logged.Id);

        // Overdue report default: only past-due bills, sorted by daysOverdue desc
        var overdueResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            "/api/customers/overdue?sortBy=daysOverdue&sortDirection=desc",
            _ownerToken,
            _branchAId));
        overdueResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var overdue = (await overdueResp.Content.ReadFromJsonAsync<OverdueBillsReportDto>())!;
        overdue.TotalCount.Should().Be(2);
        overdue.TotalOverdueAmount.Should().Be(1800m);
        overdue.OverdueCustomerCount.Should().Be(2);
        overdue.Items.Select(x => x.SaleId).Should().Equal(sale10DaysOverdue, sale3DaysOverdue);
        overdue.Items[0].DaysOverdue.Should().Be(10);
        overdue.Items[0].ReminderCount.Should().Be(1);
        overdue.Items[0].LastReminderChannel.Should().Be(PaymentReminderChannel.WhatsApp);

        // Ascending daysOverdue with undated + upcoming included puts 0-day items before overdue
        var ascResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            "/api/customers/overdue?includeUpcoming=true&includeWithoutDueDate=true&sortBy=daysOverdue&sortDirection=asc",
            _ownerToken,
            _branchAId));
        ascResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var asc = (await ascResp.Content.ReadFromJsonAsync<OverdueBillsReportDto>())!;
        asc.TotalCount.Should().Be(4);
        asc.Items.First().SaleId.Should().Be(saleUndated);
        asc.Items.Last().SaleId.Should().Be(sale10DaysOverdue);

        // minDaysOverdue filter
        var minResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get,
            "/api/customers/overdue?minDaysOverdue=7",
            _ownerToken,
            _branchAId));
        minResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await minResp.Content.ReadFromJsonAsync<OverdueBillsReportDto>())!.Items
            .Select(x => x.SaleId).Should().Equal(sale10DaysOverdue);

        // Explicit branchId filter restricts overdue bills to branch A
        var workerOverdueResp = await _client.SendAsync(BuildRequest(
            HttpMethod.Get, $"/api/customers/overdue?branchId={_branchAId}", _branchAOnlyToken, _branchAId));
        workerOverdueResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await workerOverdueResp.Content.ReadFromJsonAsync<OverdueBillsReportDto>())!.Items
            .Select(x => x.SaleId).Should().Equal(sale10DaysOverdue);

        // Append-only enforcement as storeos_app
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await using (var cfg = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true);", appConn, tx))
            {
                cfg.Parameters.AddWithValue("t", _tenantId.ToString());
                await cfg.ExecuteScalarAsync();
            }

            await using var upd = new NpgsqlCommand("UPDATE public.payment_reminders SET notes = 'hacked' WHERE id = @id;", appConn, tx);
            upd.Parameters.AddWithValue("id", logged.Id);
            var updAct = () => upd.ExecuteNonQueryAsync();
            (await updAct.Should().ThrowAsync<PostgresException>())
                .Which.SqlState.Should().Be("42501");

            await tx.RollbackAsync();
        }

        // Backup export / import roundtrip preserves Sale.DueDate and PaymentReminders
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        var accessScope = scope.ServiceProvider.GetRequiredService<IAccessScope>();
        accessScope.UseSystemContext(_tenantId);
        await using var btx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('app.tenant_id', {_tenantId.ToString()}, true), set_config('app.all_branches', 'true', true);");

        var exporter = new ExportTenantDataHandler(db, accessScope, new NoOpStorage(), scope.ServiceProvider.GetRequiredService<IBusinessClock>());
        var backup = await exporter.Handle(new ExportTenantDataCommand(), CancellationToken.None);
        backup.PaymentReminders.Should().HaveCount(1);
        backup.Sales.Cast<BackupSaleDto>().First(s => s.Id == sale10DaysOverdue).DueDate.Should().Be(_today.AddDays(-10));

        var importer = new ImportTenantDataHandler(db, accessScope, scope.ServiceProvider.GetRequiredService<IBusinessClock>());
        var restored = await importer.Handle(new ImportTenantDataCommand(backup), CancellationToken.None);
        restored.Success.Should().BeTrue();
        restored.RecordCounts["payment_reminders"].Should().Be(1);
        await btx.CommitAsync();

        await using var verifyDb = CreateOwnerDb();
        var reloadedSale = await verifyDb.Set<Sale>().IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(s => s.Id == sale10DaysOverdue);
        reloadedSale.DueDate.Should().Be(_today.AddDays(-10));

        // Backup restore must preserve completed idempotency receipts for both new scopes
        var preservedReminderReceipt = await verifyDb.IdempotencyRecords.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(ik => ik.TenantId == _tenantId
                && ik.Endpoint == "customers.log_payment_reminder"
                && ik.Key == idemKey);
        preservedReminderReceipt.Should().BeTrue();

        var preservedDueDateReceipt = await verifyDb.IdempotencyRecords.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(ik => ik.TenantId == _tenantId
                && ik.Endpoint == "sales.set_due_date"
                && ik.Key == dueDateIdemKey);
        preservedDueDateReceipt.Should().BeTrue();
        _ = saleUpcoming;
    }

    private async Task<Guid> SeedUdhaarSaleAsync(
        Guid branchId,
        Guid customerId,
        string invoiceNo,
        decimal grandTotal,
        decimal amountPaid,
        DateOnly? dueDate)
    {
        await using var db = CreateOwnerDb();
        var sale = Sale.CreateTaxInvoice(
            _tenantId, branchId, invoiceNo, _now, customerId,
            customerId == _customerId ? "Meera Joshi" : "Ravi Kapoor",
            null, grandTotal, 0m, 0m, grandTotal, 0m, amountPaid, null, null, null, _ownerUserId, _now);
        if (dueDate.HasValue)
        {
            sale.SetDueDate(dueDate.Value);
        }
        db.Sales.Add(sale);
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(
            _tenantId, customerId, sale.Id, CustomerLedgerEntryType.Invoice,
            grandTotal, branchId, _today, invoiceNo, _now));
        if (amountPaid > 0m)
        {
            db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(
                _tenantId, customerId, sale.Id, CustomerLedgerEntryType.Payment,
                amountPaid, branchId, _today, invoiceNo, _now));
        }
        await db.SaveChangesAsync();
        return sale.Id;
    }

    private MuhaasibDbContext CreateOwnerDb()
    {
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        return new MuhaasibDbContext(opts, new NullAccessScope());
    }

    private async Task<string> LoginAsync(string email, string password)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = password })
        };
        req.Headers.Add("X-Device-Id", "integration-test-device");
        var resp = await _client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("accessToken").GetString()!;
    }

    private static HttpRequestMessage BuildRequest(
        HttpMethod method,
        string uri,
        string token,
        Guid branchId,
        object? body = null,
        string? idempotencyKey = null)
    {
        var req = new HttpRequestMessage(method, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Branch-Id", branchId.ToString());
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    private sealed class FixedBranchAccessScope : IAccessScope
    {
        private readonly HashSet<Guid> _branchIds;
        private readonly HashSet<string> _permissions = new() { PermissionCatalog.PosCheckout };

        public FixedBranchAccessScope(Guid tenantId, Guid userId, Guid branchId)
        {
            TenantId = tenantId;
            UserId = userId;
            _branchIds = new HashSet<Guid> { branchId };
        }

        public Guid TenantId { get; }
        public Guid UserId { get; }
        public IReadOnlySet<Guid> BranchIds => _branchIds;
        public bool AllBranches => false;
        public IReadOnlySet<string> Permissions => _permissions;
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;
        public bool HasTenantContext => true;
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
        public bool HasBranchAccess(Guid branchId) => _branchIds.Contains(branchId);
        public bool HasPermission(string permissionCode) => _permissions.Contains(permissionCode);
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId, object? changes = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class NoOpStorage : IObjectStorageService
    {
        public Task<string> UploadAsync(string bucket, string key, byte[] content, string contentType, CancellationToken ct)
            => Task.FromResult(key);
        public Task<StoredObject?> GetAsync(string bucket, string key, CancellationToken ct)
            => Task.FromResult<StoredObject?>(null);
        public Task DeleteAsync(string bucket, string key, CancellationToken ct)
            => Task.CompletedTask;
        public Task EnsureBucketsAsync(CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
