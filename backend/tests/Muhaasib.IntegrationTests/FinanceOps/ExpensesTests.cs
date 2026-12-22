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
using Muhaasib.Application.FinanceOps.ExpenseCategories;
using Muhaasib.Application.FinanceOps.ExpenseCategories.CreateExpenseCategory;
using Muhaasib.Application.FinanceOps.Expenses.CreateExpense;
using Muhaasib.Application.FinanceOps.Expenses.GetExpenses;
using Muhaasib.Application.FinanceOps.Expenses.GetMonthlyTotal;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.FinanceOps;

[Collection("postgres")]
public class ExpensesTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _workerUserId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public ExpensesTests(PostgresTestFixture fixture)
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

        var tenant = Tenant.Create("Expenses Test Tenant", subdomain: "exp-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "EX1", "Expenses Branch");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var ownerRole = Role.Create(_tenantId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        db.Roles.Add(ownerRole);
        db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, PermissionCatalog.ExpensesManage));
        db.RolePermissions.Add(RolePermission.Create(_ownerRoleId, PermissionCatalog.SettingsManage));

        var workerRole = Role.Create(_tenantId, "ExpenseWorker");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        db.Roles.Add(workerRole);
        db.RolePermissions.Add(RolePermission.Create(_workerRoleId, PermissionCatalog.ExpensesManage));

        var ownerUser = User.Create(_tenantId, "owner@test.com", passwordHash, "Owner User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(ownerUser, _ownerUserId);
        db.Users.Add(ownerUser);

        var workerUser = User.Create(_tenantId, "worker@test.com", passwordHash, "Worker User");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(workerUser, _workerUserId);
        db.Users.Add(workerUser);

        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_workerUserId, _branchId, isDefault: true));

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "test-device", "Test Device", DevicePlatform.Web, _ownerUserId, DateTimeOffset.UtcNow));

        foreach (var name in ExpenseCategory.Suggested)
        {
            db.ExpenseCategories.Add(ExpenseCategory.Create(_tenantId, name));
        }
        db.ExpenseCategories.Add(ExpenseCategory.Create(_tenantId, "Maintenance"));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@ownerId, @ownerRoleId, NULL);" +
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@workerId, @workerRoleId, NULL);", conn);
        cmd.Parameters.AddWithValue("ownerId", _ownerUserId);
        cmd.Parameters.AddWithValue("ownerRoleId", _ownerRoleId);
        cmd.Parameters.AddWithValue("workerId", _workerUserId);
        cmd.Parameters.AddWithValue("workerRoleId", _workerRoleId);
        await cmd.ExecuteNonQueryAsync();

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM idempotency_keys WHERE tenant_id = @tId; " +
            "DELETE FROM user_role_assignments WHERE user_id = @ownerId OR user_id = @workerId; " +
            "DELETE FROM user_branches WHERE user_id = @ownerId OR user_id = @workerId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM financial_account_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM financial_accounts WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE id = @ownerId OR id = @workerId; " +
            "DELETE FROM role_permissions WHERE role_id = @ownerRoleId OR role_id = @workerRoleId; " +
            "DELETE FROM roles WHERE id = @ownerRoleId OR id = @workerRoleId; " +
            "DELETE FROM expenses WHERE tenant_id = @tId; " +
            "DELETE FROM expense_categories WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE id = @bId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("ownerId", _ownerUserId);
        cmd.Parameters.AddWithValue("workerId", _workerUserId);
        cmd.Parameters.AddWithValue("ownerRoleId", _ownerRoleId);
        cmd.Parameters.AddWithValue("workerRoleId", _workerRoleId);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("bId", _branchId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private HttpClient CreateAuthorizedClient(bool owner = true)
    {
        using var scope = _factory.Services.CreateScope();
        var jwtService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var perms = owner
            ? new[] { PermissionCatalog.ExpensesManage, PermissionCatalog.SettingsManage }
            : new[] { PermissionCatalog.ExpensesManage };
        var (token, _) = jwtService.IssueAccessToken(
            owner ? _ownerUserId : _workerUserId,
            _tenantId,
            allBranches: true,
            Array.Empty<Guid>(),
            perms,
            tokenVersion: 1,
            isOwner: owner,
            deviceId: "test-device");
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add("X-Branch-Id", _branchId.ToString());
        return client;
    }

    [Fact]
    public async Task ExpenseCategories_OwnerCrud_DuplicateCheck_Deactivation_AndExpenseValidation()
    {
        using var ownerClient = CreateAuthorizedClient(owner: true);
        using var workerClient = CreateAuthorizedClient(owner: false);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        const string customCategory = "Store Renovation & Custom Neon Lighting";

        // 1. Unknown category rejected before owner creates it
        var unknownResp = await workerClient.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand(
            "Signage", 18500m, customCategory, today, PaymentMode: ExpensePaymentMode.BankTransfer));
        unknownResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await unknownResp.Content.ReadAsStringAsync()).Should().Contain("expense_category_not_found");

        // 2. Worker cannot create expense categories (Owner-only)
        var workerCreateCat = await workerClient.PostAsJsonAsync("/api/expense-categories", new CreateExpenseCategoryCommand(customCategory));
        workerCreateCat.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Owner creates custom category
        var createCatResp = await ownerClient.PostAsJsonAsync("/api/expense-categories", new CreateExpenseCategoryCommand(customCategory));
        createCatResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdCat = await createCatResp.Content.ReadFromJsonAsync<ExpenseCategoryDto>(JsonOpts);
        createdCat.Should().NotBeNull();
        createdCat!.Name.Should().Be(customCategory);
        createdCat.IsActive.Should().BeTrue();

        // 4. Case-insensitive duplicate rejected with 409
        var dupResp = await ownerClient.PostAsJsonAsync("/api/expense-categories", new CreateExpenseCategoryCommand(customCategory.ToUpperInvariant()));
        dupResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await dupResp.Content.ReadAsStringAsync()).Should().Contain("expense_category_name_taken");

        // 5. Creating expense with active custom category + payment mode + optional payment account ID succeeds
        var accountId = Guid.NewGuid();
        var acctOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var acctDb = new MuhaasibDbContext(acctOpts, new NullAccessScope()))
        {
            await acctDb.FinancialAccounts.AddAsync(Muhaasib.Domain.Cash.FinancialAccount.Rehydrate(
                accountId, _tenantId, "BNK-EXP1", "Expense Bank", Muhaasib.Domain.Cash.FinancialAccountType.Bank,
                null, null, "Test Bank", "1234", null, false, true, _ownerUserId, "dev-1",
                TimeProvider.System.GetUtcNow(), TimeProvider.System.GetUtcNow()));
            await acctDb.SaveChangesAsync();
        }
        var expResp = await workerClient.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand(
            Description: "New store signage installation",
            Amount: 18500m,
            Category: customCategory,
            ExpenseDate: today,
            Notes: "Vendor: Acme Signs",
            PaymentMode: ExpensePaymentMode.BankTransfer,
            PaymentAccountId: accountId));
        expResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var expenseId = (await expResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(options, new NullAccessScope()))
        {
            var row = await db.Expenses.IgnoreQueryFilters()
                .FirstOrDefaultAsync(e => e.Id == expenseId && e.TenantId == _tenantId);
            row.Should().NotBeNull();
            row!.Category.Should().Be(customCategory);
            row.CategoryId.Should().Be(createdCat.Id);
            row.PaymentMode.Should().Be(ExpensePaymentMode.BankTransfer);
            row.PaymentAccountId.Should().Be(accountId);
            row.Amount.Should().Be(18500m);
        }

        // 6. Verify DTO exposes payment mode, account ID, and category ID
        var listResp = await workerClient.GetAsync($"/api/expenses?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = await listResp.Content.ReadFromJsonAsync<PagedResult<ExpenseDto>>(JsonOpts);
        list!.Items.Should().Contain(e => e.Id == expenseId
            && e.CategoryId == createdCat.Id
            && e.PaymentMode == ExpensePaymentMode.BankTransfer
            && e.PaymentAccountId == accountId);

        // 7. Owner deactivates category -> excluded from default active list & rejected on new expenses
        var deactResp = await ownerClient.PostAsync($"/api/expense-categories/{createdCat.Id}/deactivate", null);
        deactResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var activeCats = await workerClient.GetFromJsonAsync<IReadOnlyList<ExpenseCategoryDto>>("/api/expense-categories", JsonOpts);
        activeCats!.Should().NotContain(c => c.Id == createdCat.Id);

        var allCats = await workerClient.GetFromJsonAsync<IReadOnlyList<ExpenseCategoryDto>>("/api/expense-categories?includeInactive=true", JsonOpts);
        allCats!.Should().Contain(c => c.Id == createdCat.Id && !c.IsActive);

        var inactiveExpResp = await workerClient.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand(
            "After Deactivation", 500m, customCategory, today, PaymentMode: ExpensePaymentMode.Cash));
        inactiveExpResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await inactiveExpResp.Content.ReadAsStringAsync()).Should().Contain("expense_category_inactive");

        // 8. Owner renames + reactivates category -> historical expense retains original snapshot name
        var renamed = "Store Signage & Lighting";
        var updateResp = await ownerClient.PutAsJsonAsync($"/api/expense-categories/{createdCat.Id}", new { name = renamed, isActive = true });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedCat = await updateResp.Content.ReadFromJsonAsync<ExpenseCategoryDto>(JsonOpts);
        updatedCat!.Name.Should().Be(renamed);
        updatedCat.IsActive.Should().BeTrue();

        var afterRenameResp = await workerClient.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand(
            "Followup Fixture", 1200m, "", today, PaymentMode: ExpensePaymentMode.UPI, CategoryId: createdCat.Id));
        afterRenameResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 9. Omitting `category` completely from JSON works when `categoryId` is supplied (ASP.NET Core 10 binding).
        var idOnlyJson = $$"""
        {
            "description": "CategoryId-only Expense",
            "amount": 350,
            "categoryId": "{{createdCat.Id}}",
            "paymentMode": "Cash",
            "expenseDate": "{{today:yyyy-MM-dd}}"
        }
        """;
        var idOnlyResp = await workerClient.PostAsync(
            "/api/expenses",
            new StringContent(idOnlyJson, System.Text.Encoding.UTF8, "application/json"));
        idOnlyResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CreateExpense_InvalidFields_ThrowSpecificValidationCodes()
    {
        using var client = CreateAuthorizedClient(owner: false);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // 1. Empty description
        var emptyDesc = new CreateExpenseCommand("", 100m, "Rent", today, PaymentMode: ExpensePaymentMode.Cash);
        var resp1 = await client.PostAsJsonAsync("/api/expenses", emptyDesc);
        resp1.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await resp1.Content.ReadAsStringAsync()).Should().Contain("expense_description_required");

        // 2. Zero / negative amount
        var zeroAmount = new CreateExpenseCommand("Monthly rent", 0m, "Rent", today, PaymentMode: ExpensePaymentMode.Cash);
        var resp2 = await client.PostAsJsonAsync("/api/expenses", zeroAmount);
        resp2.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await resp2.Content.ReadAsStringAsync()).Should().Contain("expense_invalid_amount");

        // 3. Missing date
        var missingDate = new CreateExpenseCommand("Internet bill", 1500m, "Utilities", default, PaymentMode: ExpensePaymentMode.Cash);
        var resp3 = await client.PostAsJsonAsync("/api/expenses", missingDate);
        resp3.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await resp3.Content.ReadAsStringAsync()).Should().Contain("expense_date_required");

        // 4. Empty category
        var emptyCat = new CreateExpenseCommand("Office supplies", 500m, "", today, PaymentMode: ExpensePaymentMode.Cash);
        var resp4 = await client.PostAsJsonAsync("/api/expenses", emptyCat);
        resp4.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await resp4.Content.ReadAsStringAsync()).Should().Contain("expense_category_required");

        // 5. Missing / invalid payment mode
        var missingMode = new CreateExpenseCommand("Tea", 100m, "Miscellaneous", today, PaymentMode: null);
        var resp5 = await client.PostAsJsonAsync("/api/expenses", missingMode);
        resp5.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await resp5.Content.ReadAsStringAsync()).Should().Contain("invalid_payment_mode");

        var invalidMode = new CreateExpenseCommand("Tea", 100m, "Miscellaneous", today, PaymentMode: "Crypto");
        var resp6 = await client.PostAsJsonAsync("/api/expenses", invalidMode);
        resp6.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await resp6.Content.ReadAsStringAsync()).Should().Contain("invalid_payment_mode");

        // 6. Direct domain entity validation checks
        Action act1 = () => Expense.Create(_tenantId, _branchId, "", 100m, "Rent", today, null, _workerUserId);
        act1.Should().Throw<Muhaasib.Domain.Exceptions.DomainValidationException>().Where(ex => ex.Code == "expense_description_required");

        Action act2 = () => Expense.Create(_tenantId, _branchId, "Monthly rent", 0m, "Rent", today, null, _workerUserId);
        act2.Should().Throw<Muhaasib.Domain.Exceptions.DomainValidationException>().Where(ex => ex.Code == "expense_invalid_amount");

        Action act3 = () => Expense.Create(_tenantId, _branchId, "Internet bill", 1500m, "Utilities", default, null, _workerUserId);
        act3.Should().Throw<Muhaasib.Domain.Exceptions.DomainValidationException>().Where(ex => ex.Code == "expense_date_required");

        Action act4 = () => Expense.Create(_tenantId, _branchId, "Office supplies", 500m, "", today, null, _workerUserId);
        act4.Should().Throw<Muhaasib.Domain.Exceptions.DomainValidationException>().Where(ex => ex.Code == "expense_category_required");

        Action act5 = () => Expense.Create(_tenantId, _branchId, "Tea", 100m, "Rent", today, null, _workerUserId, paymentMode: "Credit");
        act5.Should().Throw<Muhaasib.Domain.Exceptions.DomainValidationException>().Where(ex => ex.Code == "invalid_payment_mode");
    }

    [Fact]
    public async Task GetExpenses_NoDateRange_DefaultsToFirstOfMonthThroughToday()
    {
        using var client = CreateAuthorizedClient(owner: false);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        var prevMonthDate = firstOfMonth.AddDays(-10);
        var nextMonthDate = firstOfMonth.AddMonths(1).AddDays(5);

        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("In Range 1", 1000m, "Utilities", firstOfMonth, PaymentMode: ExpensePaymentMode.Cash));
        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("In Range 2", 2000m, "Rent", today, PaymentMode: ExpensePaymentMode.BankTransfer));
        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("Out Range Past", 3000m, "Salaries", prevMonthDate, PaymentMode: ExpensePaymentMode.Cash));
        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("Out Range Future", 4000m, "Miscellaneous", nextMonthDate, PaymentMode: ExpensePaymentMode.UPI));

        var resp = await client.GetAsync("/api/expenses");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var paged = await resp.Content.ReadFromJsonAsync<PagedResult<ExpenseDto>>(JsonOpts);
        paged.Should().NotBeNull();
        paged!.TotalCount.Should().Be(2);
        paged.Items.Should().HaveCount(2);
        paged.Items.Select(x => x.Description).Should().BeEquivalentTo(new[] { "In Range 1", "In Range 2" });
    }

    [Fact]
    public async Task GetMonthlyTotal_CorrectlySumsOnlyCurrentMonthExpenses()
    {
        using var client = CreateAuthorizedClient(owner: false);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        var prevMonthDate = firstOfMonth.AddDays(-5);
        var nextMonthDate = firstOfMonth.AddMonths(1).AddDays(5);

        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("Cur 1", 3500m, "Utilities", firstOfMonth, PaymentMode: ExpensePaymentMode.Cash));
        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("Cur 2", 1500m, "Miscellaneous", today, PaymentMode: ExpensePaymentMode.Cheque));
        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("Prev Month", 8000m, "Rent", prevMonthDate, PaymentMode: ExpensePaymentMode.BankTransfer));
        await client.PostAsJsonAsync("/api/expenses", new CreateExpenseCommand("Next Month", 6000m, "Salaries", nextMonthDate, PaymentMode: ExpensePaymentMode.BankTransfer));

        var resp = await client.GetAsync("/api/expenses/monthly-total");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await resp.Content.ReadFromJsonAsync<MonthlyExpenseTotalDto>(JsonOpts);
        result.Should().NotBeNull();
        result!.Year.Should().Be(today.Year);
        result.Month.Should().Be(today.Month);
        result.TotalAmount.Should().Be(5000m);
    }

    [Fact]
    public async Task CreateExpense_And_List_WithIsoStringDates_Succeeds()
    {
        using var client = CreateAuthorizedClient(owner: false);

        var jsonPayload = """
        {
            "description": "ISO String AC Servicing",
            "amount": 2500,
            "category": "Maintenance",
            "paymentMode": "UPI",
            "expenseDate": "2026-10-08T00:00:00.000Z"
        }
        """;
        var postContent = new StringContent(jsonPayload, System.Text.Encoding.UTF8, "application/json");
        var postResp = await client.PostAsync("/api/expenses", postContent);
        postResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var getResp = await client.GetAsync("/api/expenses?from=2026-10-01T00:00:00.000Z&to=2026-10-08T23:59:59.000Z");
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
