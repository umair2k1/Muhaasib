using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.CustomerOutstanding;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.MonthlySales;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Reporting;

[Collection("postgres")]
public class PriorityReportsTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _branchAUserId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _staffRoleId = Guid.NewGuid();

    private Guid _customerId;
    private Guid _customer2Id;
    private DateOnly _day1;
    private DateOnly _day2;
    private DateOnly _day3;
    private int _year;
    private int _month;

    public PriorityReportsTests(PostgresTestFixture fixture)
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
        var tz = ResolveIst();
        // Fixed month inside 2026 so day1/day2/day3 are always in the same calendar month.
        _year = 2026;
        _month = 11;
        _day1 = new DateOnly(_year, _month, 2);
        _day2 = new DateOnly(_year, _month, 5);
        _day3 = new DateOnly(_year, _month, 10);

        DateTimeOffset ToUtc(DateOnly d, int hour, int minute)
        {
            var local = d.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Unspecified);
            return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
        }

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Priority Reports Tenant", timezone: "Asia/Kolkata", subdomain: "prr-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "SHA", "Shop Alpha");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        var branchB = Branch.Create(_tenantId, "SHB", "Shop Beta");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.AddRange(branchA, branchB);

        var owner = User.Create(_tenantId, $"owner-{_ownerUserId:N}@muhaasib.test", passwordHash, "Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerUserId);
        var staff = User.Create(_tenantId, $"staff-{_branchAUserId:N}@muhaasib.test", passwordHash, "Staff Alpha");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(staff, _branchAUserId);
        db.Users.AddRange(owner, staff);

        var ownerRole = Role.Create(_tenantId, "Owner");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var staffRole = Role.Create(_tenantId, "Cashier");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(staffRole, _staffRoleId);
        db.Roles.AddRange(ownerRole, staffRole);

        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchBId, isDefault: false));

        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_branchAUserId, _staffRoleId, _branchAId));
        db.UserBranches.Add(UserBranch.Create(_branchAUserId, _branchAId, isDefault: true));

        // Products
        var cooker = Product.Create(_tenantId, "Prestige 5L", "Cookers", 3000m, 2000m, 18m, "7615");
        var flask = Product.Create(_tenantId, "Milton Flask", "Flasks", 1000m, 600m, 18m, "9617");
        var emptyCatProduct = Product.Create(_tenantId, "Spare Lid", "Spares", 200m, 100m, 18m, "7615");
        db.Products.AddRange(cooker, flask, emptyCatProduct);

        // Customers
        var customer1 = Customer.Create(_tenantId, "Ravi Verma", "9800000001", null);
        customer1.SetCreditLimit(2000m);
        _customerId = customer1.Id;
        var customer2 = Customer.Create(_tenantId, "Asha Patel", "9800000002", null);
        customer2.SetCreditLimit(10000m);
        _customer2Id = customer2.Id;
        db.Customers.AddRange(customer1, customer2);

        // Prior month credit sale (for customer1) so day2 payment tests dual interpretation of collected vs outstanding
        var priorSaleDate = new DateOnly(_year, _month - 1, 20);
        var priorSale = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-PR-000", ToUtc(priorSaleDate, 11, 0),
            _customerId, customer1.Name, null,
            847.46m, 76.27m, 76.27m, 1000m, 0m, 0m, PaymentMode.Credit, null, null, _ownerUserId, ToUtc(priorSaleDate, 11, 0));
        db.Sales.Add(priorSale);
        db.SaleItems.Add(SaleItem.Create(_tenantId, priorSale.Id, flask.Id, flask.Name, flask.Category ?? "Uncategorized", 1, 1000m, 600m, "9617", false, 847.46m, 76.27m, 76.27m, null));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(_tenantId, _customerId, priorSale.Id, CustomerLedgerEntryType.Invoice, 1000m, _branchAId, priorSaleDate, priorSale.Id.ToString(), ToUtc(priorSaleDate, 11, 0)));

        // Day 1 - Branch A: Sale 1 (3000, Cash paid 3000)
        var sale1 = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-PR-001", ToUtc(_day1, 10, 0),
            _customerId, customer1.Name, null,
            2542.37m, 228.81m, 228.82m, 3000m, 0m, 3000m, PaymentMode.Cash, null, null, _ownerUserId, ToUtc(_day1, 10, 0));
        db.Sales.Add(sale1);
        db.SaleItems.Add(SaleItem.Create(_tenantId, sale1.Id, cooker.Id, cooker.Name, cooker.Category ?? "Uncategorized", 1, 3000m, 2000m, "7615", false, 2542.37m, 228.81m, 228.82m, null));
        db.SaleItems.Add(SaleItem.Create(_tenantId, sale1.Id, emptyCatProduct.Id, "Free Lid Gift", emptyCatProduct.Category ?? "Uncategorized", 1, 0m, 100m, "7615", true, 0m, 0m, 0m, null));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(_tenantId, _customerId, sale1.Id, CustomerLedgerEntryType.Invoice, 3000m, _branchAId, _day1, sale1.Id.ToString(), ToUtc(_day1, 10, 0)));
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, sale1.Id, 3000m, PaymentMode.Cash, _day1, _ownerUserId, ToUtc(_day1, 10, 0)));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(_tenantId, _customerId, sale1.Id, CustomerLedgerEntryType.Payment, 3000m, _branchAId, _day1, sale1.Id.ToString(), ToUtc(_day1, 10, 0)));

        // Day 2 - Branch A: Sale 2 (4000 credit, unpaid at checkout; 1500 account payment allocated to it)
        var sale2 = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-PR-002", ToUtc(_day2, 12, 0),
            _customerId, customer1.Name, null,
            3389.83m, 305.08m, 305.09m, 4000m, 0m, 0m, PaymentMode.Credit, null, null, _ownerUserId, ToUtc(_day2, 12, 0));
        sale2.ApplyPayment(1500m);
        db.Sales.Add(sale2);
        db.SaleItems.Add(SaleItem.Create(_tenantId, sale2.Id, flask.Id, flask.Name, flask.Category ?? "Uncategorized", 4, 1000m, 600m, "9617", false, 3389.83m, 305.08m, 305.09m, null));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(_tenantId, _customerId, sale2.Id, CustomerLedgerEntryType.Invoice, 4000m, _branchAId, _day2, sale2.Id.ToString(), ToUtc(_day2, 12, 0)));

        // Account payment of 2000 on day2 (1500 allocated to sale2, 500 unallocated -> MUST NOT double-count allocation!)
        var acctPayment = CustomerAccountPayment.Create(
            _tenantId, _customerId, _branchAId, 2000m, PaymentMode.UPI, _day2, _ownerUserId, "UPI-ACCT-1", null, ToUtc(_day2, 14, 0));
        db.CustomerAccountPayments.Add(acctPayment);
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(_tenantId, _customerId, null, CustomerLedgerEntryType.Payment, 2000m, _branchAId, _day2, acctPayment.Id.ToString(), ToUtc(_day2, 14, 0)));
        db.CustomerPaymentAllocations.Add(CustomerPaymentAllocation.Create(
            _tenantId, _customerId, acctPayment.Id, sale2.Id, _branchAId, _branchAId, Guid.NewGuid(),
            1500m, CustomerPaymentAllocationType.Manual, _day2, _ownerUserId, null, ToUtc(_day2, 14, 5)));

        // Payment on day2 for priorSale (500) -> counts in collectedAmount, NOT in day2's own-sale outstanding deduction!
        priorSale.ApplyPayment(500m);
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, priorSale.Id, 500m, PaymentMode.Cash, _day2, _ownerUserId, ToUtc(_day2, 15, 0)));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(_tenantId, _customerId, priorSale.Id, CustomerLedgerEntryType.Payment, 500m, _branchAId, _day2, priorSale.Id.ToString(), ToUtc(_day2, 15, 0)));

        // Day 3 - Branch B: Sale 3 (6000, UPI paid 6000)
        var sale3 = Sale.CreateTaxInvoice(
            _tenantId, _branchBId, "INV-PR-003", ToUtc(_day3, 13, 0),
            _customer2Id, customer2.Name, null,
            5084.75m, 457.62m, 457.63m, 6000m, 0m, 6000m, PaymentMode.UPI, null, null, _ownerUserId, ToUtc(_day3, 13, 0));
        db.Sales.Add(sale3);
        db.SaleItems.Add(SaleItem.Create(_tenantId, sale3.Id, cooker.Id, cooker.Name, cooker.Category ?? "Uncategorized", 2, 3000m, 2000m, "7615", false, 5084.75m, 457.62m, 457.63m, null));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(_tenantId, _customer2Id, sale3.Id, CustomerLedgerEntryType.Invoice, 6000m, _branchBId, _day3, sale3.Id.ToString(), ToUtc(_day3, 13, 0)));
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, sale3.Id, 6000m, PaymentMode.UPI, _day3, _ownerUserId, ToUtc(_day3, 13, 0)));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(_tenantId, _customer2Id, sale3.Id, CustomerLedgerEntryType.Payment, 6000m, _branchBId, _day3, sale3.Id.ToString(), ToUtc(_day3, 13, 0)));

        // Estimate (MUST be excluded everywhere)
        var estimate = Sale.CreateEstimate(
            _tenantId, _branchAId, "EST-PR-001", ToUtc(_day1, 16, 0),
            null, "Walk-in", null, 5000m, 0m, 0m, 5000m, 0m, 0m, null, null, null, _ownerUserId, ToUtc(_day1, 16, 0));
        db.Sales.Add(estimate);

        // Voided TaxInvoice on day2 in Branch A (excluded from monthly/daily sales; appears in business ledger + reversal)
        var voidedSale = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-PR-VOID", ToUtc(_day2, 17, 0),
            _customer2Id, customer2.Name, null,
            847.46m, 76.27m, 76.27m, 1000m, 0m, 0m, PaymentMode.Credit, null, null, _ownerUserId, ToUtc(_day2, 17, 0));
        voidedSale.MarkVoided();
        db.Sales.Add(voidedSale);
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(_tenantId, _customer2Id, voidedSale.Id, CustomerLedgerEntryType.Invoice, 1000m, _branchAId, _day2, voidedSale.Id.ToString(), ToUtc(_day2, 17, 0)));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(_tenantId, _customer2Id, voidedSale.Id, CustomerLedgerEntryType.InvoiceVoid, 1000m, _branchAId, _day2, voidedSale.Id.ToString(), ToUtc(_day2, 17, 5)));

        // Savings accounts + Deposit (separate liability!) + Balanced customer-to-customer transfer pair
        var sav1 = CustomerSavingsAccount.Create(_tenantId, _customerId, _ownerUserId, "owner-dev", ToUtc(_day1, 9, 0));
        var sav2 = CustomerSavingsAccount.Create(_tenantId, _customer2Id, _ownerUserId, "owner-dev", ToUtc(_day1, 9, 5));
        db.CustomerSavingsAccounts.AddRange(sav1, sav2);
        db.CustomerSavingsLedgerEntries.Add(CustomerSavingsLedgerEntry.CreateDeposit(
            _tenantId, sav1.Id, _customerId, _branchAId, 1200m, _day1, SavingsPaymentMode.Cash, null, "SAV-DEP-1", null, _ownerUserId, "owner-dev", "op-sav-1", ToUtc(_day1, 9, 30)));
        db.CustomerSavingsLedgerEntries.Add(CustomerSavingsLedgerEntry.CreateDeposit(
            _tenantId, sav2.Id, _customer2Id, _branchBId, 800m, _day3, SavingsPaymentMode.UPI, null, "SAV-DEP-2", null, _ownerUserId, "owner-dev", "op-sav-2", ToUtc(_day3, 9, 30)));
        var (savOut, savIn) = CustomerSavingsLedgerEntry.CreateTransferPair(
            _tenantId, sav1.Id, _customerId, sav2.Id, _customer2Id, _branchAId, 300m, _day2, "SAV-TR-1", "Family transfer",
            null, _ownerUserId, "owner-dev", ToUtc(_day2, 11, 0), _ownerUserId, "owner-dev", "op-sav-tr", ToUtc(_day2, 11, 0));
        db.CustomerSavingsLedgerEntries.AddRange(savOut, savIn);
        // Sub-ledger OpeningBalance duplicate (MUST be excluded in BusinessLedger because journal holds it)
        db.CustomerSavingsLedgerEntries.Add(CustomerSavingsLedgerEntry.CreateOpeningBalance(
            _tenantId, sav1.Id, _customerId, 500m, _day1, "OB-SAV-1", "Migrated", _ownerUserId, "owner-dev", "op-ob-sav", ToUtc(_day1, 8, 0)));

        // Financial Accounts + Internal Transfer pair + PaymentIn mirror (PaymentIn MUST be excluded!)
        var cashA = FinancialAccount.Create(_tenantId, "CASH_A", "Shop Alpha Cash", FinancialAccountType.ShopCash, _ownerUserId, ToUtc(_day1, 8, 0), branchId: _branchAId, deviceId: "owner-dev");
        var bankMain = FinancialAccount.Create(_tenantId, "BANK_1", "HDFC Main", FinancialAccountType.Bank, _ownerUserId, ToUtc(_day1, 8, 0), bankName: "HDFC", accountNumberLast4: "4321", deviceId: "owner-dev");
        db.FinancialAccounts.AddRange(cashA, bankMain);
        var transfer = InternalTransfer.Create(_tenantId, "TR-PR-001", cashA.Id, _branchAId, bankMain.Id, _branchBId, 1500m, _day2, _ownerUserId, ToUtc(_day2, 18, 0), "BANK-DEP", "Cash deposit", "owner-dev", "op-tr-1");
        db.InternalTransfers.Add(transfer);
        var (tOut, tIn) = FinancialAccountLedgerEntry.CreateInternalTransferPair(
            _tenantId, transfer.Id, cashA.Id, _branchAId, bankMain.Id, _branchBId, 1500m, _day2, "Cash deposit", _ownerUserId, "owner-dev", "op-tr-1", ToUtc(_day2, 18, 0));
        db.FinancialAccountLedgerEntries.AddRange(tOut, tIn);
        // PaymentIn mirror of sale1 cash payment (MUST NOT double-count in BusinessLedger!)
        db.FinancialAccountLedgerEntries.Add(FinancialAccountLedgerEntry.CreateSingle(
            _tenantId, cashA.Id, _branchAId, FinancialAccountLedgerEntryType.PaymentIn, 3000m, _day1, "Sale", sale1.Id.ToString(), "Mirror", _ownerUserId, "owner-dev", "op-mirror-1", ToUtc(_day1, 10, 1)));
        // OpeningBalance duplicate in FinancialAccountLedgerEntry (MUST be excluded in BusinessLedger!)
        db.FinancialAccountLedgerEntries.Add(FinancialAccountLedgerEntry.CreateSingle(
            _tenantId, cashA.Id, _branchAId, FinancialAccountLedgerEntryType.OpeningBalance, 2500m, _day1, "OpeningBalance", "OB-CASH-1", "Migrated", _ownerUserId, "owner-dev", "op-ob-cash", ToUtc(_day1, 8, 1)));

        // Employee Advance (Disbursement + Repayment)
        var adv = EmployeeAdvance.CreateApproved(_tenantId, _branchAUserId, _branchAId, EmployeeAdvanceType.SalaryAdvance, 2000m, _day1, "Festival advance", _ownerUserId, "owner-dev", ToUtc(_day1, 11, 0));
        adv.MarkDisbursed(_ownerUserId, "owner-dev", _branchAId, _day1, ExpensePaymentMode.Cash, cashA.Id, "ADV-DISB-1", ToUtc(_day1, 11, 5));
        db.EmployeeAdvances.Add(adv);
        db.EmployeeAdvanceLedgerEntries.Add(EmployeeAdvanceLedgerEntry.Create(
            _tenantId, adv.Id, _branchAUserId, _branchAId, EmployeeAdvanceLedgerEntryType.Disbursement, 2000m, _day1, ExpensePaymentMode.Cash, cashA.Id, null, null, "ADV-DISB-1", "Disbursed", _ownerUserId, "owner-dev", "op-adv-1", ToUtc(_day1, 11, 5)));
        db.EmployeeAdvanceLedgerEntries.Add(EmployeeAdvanceLedgerEntry.Create(
            _tenantId, adv.Id, _branchAUserId, _branchAId, EmployeeAdvanceLedgerEntryType.Repayment, 500m, _day3, ExpensePaymentMode.Cash, cashA.Id, null, null, "ADV-REP-1", "Partial repayment", _ownerUserId, "owner-dev", "op-adv-2", ToUtc(_day3, 11, 5)));

        // Expense (Branch A) and Business-wide LiabilityPayment (BranchId null -> owner only!)
        db.Expenses.Add(Expense.Create(_tenantId, _branchAId, "Electricity bill", 750m, "Utilities", _day2, null, _ownerUserId, ToUtc(_day2, 19, 0)));
        var liability = Liability.Create(_tenantId, "Shop Loan", LiabilityType.Loan, "SBI", 50000m, _day3.AddMonths(12), null, ToUtc(_day1, 8, 0));
        db.Liabilities.Add(liability);
        db.LiabilityPayments.Add(LiabilityPayment.Create(_tenantId, liability.Id, 2500m, "BankTransfer", _day3, "EMI 1", ToUtc(_day3, 12, 0)));

        // Purchase & Supplier Payment (Branch A)
        var supplier = Supplier.Create(_tenantId, "TTK Prestige", "9900000001", null, "Cookers", null, ToUtc(_day1, 8, 0));
        db.Suppliers.Add(supplier);
        db.PurchaseInvoices.Add(PurchaseInvoice.Create(
            _tenantId, _branchAId, _day1, _ownerUserId,
            new[] { new PurchaseInvoiceLineSpec(cooker.Id, null, 2, 2000m) },
            supplierId: supplier.Id, supplierName: supplier.Name, supplierPhone: supplier.Phone,
            supplierInvoiceNo: "SUP-INV-1", createdAt: ToUtc(_day1, 9, 0), mirrorSingleLinePaymentTerms: true));
        db.SupplierTransactions.Add(SupplierTransaction.Create(
            _tenantId, supplier.Id, _branchAId, SupplierTransactionType.Payment, 1500m, SupplierPaymentMode.Cash, "SUP-PAY-1", _day2, "Part payment", _ownerUserId, ToUtc(_day2, 16, 0)));

        // Opening Balance Journal (balanced DR/CR pair)
        var obSession = OpeningBalanceMigrationSession.Create(_tenantId, _day1, _ownerUserId, ToUtc(_day1, 7, 0));
        db.OpeningBalanceMigrationSessions.Add(obSession);
        var obBatch = OpeningBalanceBatch.CreateStaged(
            _tenantId, obSession.Id, "OB-BATCH-1", OpeningBalanceCategory.ShopCash, "Manual", null, _day1, "hash123",
            1, 1, 0, 0, 2500m, _ownerUserId, "owner-dev", "op-ob-batch", ToUtc(_day1, 7, 5));
        db.OpeningBalanceBatches.Add(obBatch);
        var (obAsset, obEquity) = OpeningBalanceJournalEntry.CreateBalancedPair(
            _tenantId, obSession.Id, obBatch.Id, OpeningBalanceCategory.ShopCash, 2500m, _day1,
            "FinancialAccount", cashA.Id.ToString(), cashA.Id, _branchAId, "Opening cash", _ownerUserId, "owner-dev", "op-ob-j1", ToUtc(_day1, 7, 10));
        db.OpeningBalanceJournalEntries.AddRange(obAsset, obEquity);

        // Additional edge-case data in a separate month (December 2026) so November reconciliation assertions stay untouched:
        var decDay1 = new DateOnly(2026, 12, 2);
        var decDay3 = new DateOnly(2026, 12, 10);

        // 1) Discounted invoice (line gross 1000, invoice discount 100 -> GrandTotal 900)
        var discSale = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-DEC-DISC", ToUtc(decDay1, 10, 0),
            null, "Walk-in Disc", null,
            847.46m, 76.27m, 76.27m, 900m, 100m, 900m, PaymentMode.Cash, null, null, _ownerUserId, ToUtc(decDay1, 10, 0));
        db.Sales.Add(discSale);
        db.SaleItems.Add(SaleItem.Create(_tenantId, discSale.Id, flask.Id, flask.Name, flask.Category ?? "Uncategorized", 1, 1000m, 600m, "9617", false, 847.46m, 76.27m, 76.27m, null));
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, discSale.Id, 900m, PaymentMode.Cash, decDay1, _ownerUserId, ToUtc(decDay1, 10, 0)));

        // 2) Walk-in paid invoice sold on decDay1 (500 Cash), voided on decDay3 via AuditLogEntry
        var walkInVoid = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-DEC-WVOID", ToUtc(decDay1, 11, 0),
            null, "Walk-in Void", null,
            423.73m, 38.13m, 38.14m, 500m, 0m, 500m, PaymentMode.Cash, null, null, _ownerUserId, ToUtc(decDay1, 11, 0));
        walkInVoid.MarkVoided();
        db.Sales.Add(walkInVoid);
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, walkInVoid.Id, 500m, PaymentMode.Cash, decDay1, _ownerUserId, ToUtc(decDay1, 11, 0)));
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            _tenantId, _branchAId, "corr-wvoid", _ownerUserId, "sale.voided", "Sale", walkInVoid.Id.ToString(),
            "{\"InvoiceNumber\":\"INV-DEC-WVOID\",\"GrandTotal\":500.00}", ToUtc(decDay3, 14, 0), "owner-dev"));

        // 3) Walk-in invoice with partial refund (200) on decDay3 via AuditLogEntry
        var walkInRef = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-DEC-WREF", ToUtc(decDay1, 12, 0),
            null, "Walk-in Refund", null,
            423.73m, 38.13m, 38.14m, 500m, 0m, 500m, PaymentMode.Cash, null, null, _ownerUserId, ToUtc(decDay1, 12, 0));
        db.Sales.Add(walkInRef);
        db.SaleItems.Add(SaleItem.Create(_tenantId, walkInRef.Id, flask.Id, flask.Name, flask.Category ?? "Uncategorized", 1, 500m, 300m, "9617", false, 423.73m, 38.13m, 38.14m, null));
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, walkInRef.Id, 500m, PaymentMode.Cash, decDay1, _ownerUserId, ToUtc(decDay1, 12, 0)));
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            _tenantId, _branchAId, "corr-wref", _ownerUserId, "sale.refunded", "Sale", walkInRef.Id.ToString(),
            "{\"RefundAmount\":200.00,\"IsWholeSaleRefund\":false}", ToUtc(decDay3, 15, 0), "owner-dev"));

        // 4) Branch-A-attributed LiabilityPayment via PaymentOut mirror on decDay3
        var branchLp = LiabilityPayment.Create(_tenantId, liability.Id, 600m, "Cash", decDay3, "Branch A EMI", ToUtc(decDay3, 16, 0), paymentAccountId: cashA.Id);
        db.LiabilityPayments.Add(branchLp);
        db.FinancialAccountLedgerEntries.Add(FinancialAccountLedgerEntry.CreateSingle(
            _tenantId, cashA.Id, _branchAId, FinancialAccountLedgerEntryType.PaymentOut, 600m, decDay3,
            "LiabilityPayment", branchLp.Id.ToString(), "Branch A EMI", _ownerUserId, "owner-dev", "op-lp-mirror", ToUtc(decDay3, 16, 0)));

        db.Devices.Add(Device.CreateApprovedBootstrap(_tenantId, "test-device", "Test Device", DevicePlatform.Web, _ownerUserId, ToUtc(_day1, 7, 0)));

        await db.SaveChangesAsync();
        await db.ExecuteRawSqlAsync(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            new object[] { _ownerUserId, _ownerRoleId });
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM opening_balance_journal_entries WHERE tenant_id = @tId; " +
            "DELETE FROM opening_balance_batches WHERE tenant_id = @tId; " +
            "DELETE FROM opening_balance_sessions WHERE tenant_id = @tId; " +
            "DELETE FROM financial_account_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM internal_transfers WHERE tenant_id = @tId; " +
            "DELETE FROM financial_accounts WHERE tenant_id = @tId; " +
            "DELETE FROM employee_advance_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM employee_advances WHERE tenant_id = @tId; " +
            "DELETE FROM customer_savings_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM customer_savings_accounts WHERE tenant_id = @tId; " +
            "DELETE FROM liability_payments WHERE tenant_id = @tId; " +
            "DELETE FROM liabilities WHERE tenant_id = @tId; " +
            "DELETE FROM expenses WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_transactions WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM purchases WHERE tenant_id = @tId; " +
            "DELETE FROM purchase_invoices WHERE tenant_id = @tId; " +
            "DELETE FROM suppliers WHERE tenant_id = @tId; " +
            "DELETE FROM customer_payment_allocations WHERE tenant_id = @tId; " +
            "DELETE FROM customer_account_payments WHERE tenant_id = @tId; " +
            "DELETE FROM customer_payments WHERE tenant_id = @tId; " +
            "DELETE FROM customer_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM sale_items WHERE tenant_id = @tId; " +
            "DELETE FROM sales WHERE tenant_id = @tId; " +
            "DELETE FROM customers WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM user_role_assignments WHERE user_id IN (@oId, @sId); " +
            "DELETE FROM user_branches WHERE user_id IN (@oId, @sId); " +
            "DELETE FROM roles WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE tenant_id = @tId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("oId", _ownerUserId);
        cmd.Parameters.AddWithValue("sId", _branchAUserId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken(bool allBranches = true)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var userId = allBranches ? _ownerUserId : _branchAUserId;
        var branches = allBranches ? new[] { _branchAId, _branchBId } : new[] { _branchAId };
        var (token, _) = jwt.IssueAccessToken(userId, _tenantId, allBranches, branches, Array.Empty<string>(), tokenVersion: 1, deviceId: "test-device");
        return token;
    }

    private async Task<T> GetJsonAsync<T>(string url, bool allBranches = true)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(allBranches));
        req.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var dto = await res.Content.ReadFromJsonAsync<T>();
        dto.Should().NotBeNull();
        return dto!;
    }

    [Fact]
    public async Task MonthlySales_ReconcilesExactlyWithSumOfDailySales_PerBranchAndConsolidated()
    {
        var monthly = await GetJsonAsync<MonthlySalesReportDto>($"/api/reports/monthly-sales?year={_year}&month={_month}");

        monthly.DailyBreakdown.Should().HaveCount(30);
        monthly.ByBranch.Should().HaveCount(2);

        // Expected consolidated:
        // Sale1 (3000, cost 2000) + Sale2 (4000, cost 2400) + Sale3 (6000, cost 4000) = 13000 rev, 8400 cost, 4600 profit
        // Estimate & voided sale excluded. Gift excluded from itemsSold (1+4+2 = 7).
        monthly.Sales.Revenue.Should().Be(13000m);
        monthly.Sales.BuyingCost.Should().Be(8400m);
        monthly.Sales.Profit.Should().Be(4600m);
        monthly.Sales.InvoiceCount.Should().Be(3);
        monthly.Sales.ItemsSold.Should().Be(7);

        // Payments collected: Sale1 (3000) + acctPayment (2000) + priorSale payment (500) + Sale3 (6000) = 11500
        monthly.CollectedAmount.Should().Be(11500m);
        // Outstanding: Day1 (0) + Day2 (4000 - 1500 allocated = 2500) + Day3 (0) = 2500
        monthly.OutstandingAmount.Should().Be(2500m);
        // Savings deposits kept strictly separate: 1200 + 800 = 2000
        monthly.SavingsDepositsCollected.Should().Be(2000m);

        // Reconcile EVERY active day against GET /api/reports/daily-sales (consolidated and per-branch)
        foreach (var day in new[] { _day1, _day2, _day3 })
        {
            var daily = await GetJsonAsync<DailySalesReportDto>($"/api/reports/daily-sales?date={day:yyyy-MM-dd}");
            var row = monthly.DailyBreakdown.Single(d => d.Date == day);
            row.Sales.Should().Be(daily.Sales);
            row.Payments.Should().Be(daily.Payments);
            row.CollectedAmount.Should().Be(daily.CollectedAmount);
            row.OutstandingAmount.Should().Be(daily.OutstandingAmount);
            row.SavingsDepositsCollected.Should().Be(daily.SavingsDepositsCollected);
        }

        // Reconcile per-branch totals against sum of daily calls for each branch
        foreach (var branchId in new[] { _branchAId, _branchBId })
        {
            var branchMonthly = await GetJsonAsync<MonthlySalesReportDto>(
                $"/api/reports/monthly-sales?year={_year}&month={_month}&branchIds={branchId}");
            decimal sumRev = 0m, sumCost = 0m, sumProfit = 0m, sumGst = 0m, sumCollected = 0m, sumOutstanding = 0m, sumSavings = 0m;
            int sumInv = 0;
            decimal sumItems = 0m;

            foreach (var day in new[] { _day1, _day2, _day3 })
            {
                var d = await GetJsonAsync<DailySalesReportDto>($"/api/reports/daily-sales?date={day:yyyy-MM-dd}&branchIds={branchId}");
                sumRev += d.Sales.Revenue;
                sumCost += d.Sales.BuyingCost;
                sumProfit += d.Sales.Profit;
                sumGst += d.Sales.GstCollected;
                sumInv += d.Sales.InvoiceCount;
                sumItems += d.Sales.ItemsSold;
                sumCollected += d.CollectedAmount;
                sumOutstanding += d.OutstandingAmount;
                sumSavings += d.SavingsDepositsCollected;
            }

            branchMonthly.Sales.Should().Be(new SalesSummaryDto(sumRev, sumCost, sumProfit, sumGst, sumInv, sumItems));
            branchMonthly.CollectedAmount.Should().Be(sumCollected);
            branchMonthly.OutstandingAmount.Should().Be(sumOutstanding);
            branchMonthly.SavingsDepositsCollected.Should().Be(sumSavings);
            branchMonthly.ByBranch.Single().Sales.Should().Be(branchMonthly.Sales);
        }

        // Product & category breakdowns include zero-filled unused category "Spares"
        monthly.ByCategory.Single(c => c.Category == "Spares").Revenue.Should().Be(0m);
        monthly.ByProduct.Sum(p => p.QtySold).Should().Be(monthly.Sales.ItemsSold);
    }

    [Fact]
    public async Task BusinessLedger_SeparatesClassifications_AvoidsDoubleCounting_AndTrialBalanceReconciles()
    {
        var ledger = await GetJsonAsync<CompleteBusinessLedgerDto>(
            $"/api/reports/business-ledger?from={_day1:yyyy-MM-dd}&to={_day3:yyyy-MM-dd}");

        var r = ledger.Reconciliation;
        r.IsBalanced.Should().BeTrue();
        r.IsClassificationTotalsReconciled.Should().BeTrue();
        r.IsInternalTransfersBalanced.Should().BeTrue();
        r.IsSavingsTransfersBalanced.Should().BeTrue();
        r.IsOpeningBalancesBalanced.Should().BeTrue();

        // Sales revenue (3000 + 4000 + 6000 + voided 1000 = 14000 gross; void reversal 1000 -> 13000 net)
        r.GrossSalesRevenue.Should().Be(14000m);
        r.SalesReversals.Should().Be(1000m);
        r.NetSalesRevenue.Should().Be(13000m);

        // Customer payments (3000 + 2000 acct + 500 prior-sale + 6000 = 11500; 1500 allocation NOT double-counted!)
        r.CustomerPaymentsTotal.Should().Be(11500m);

        // Savings deposits (1200 + 800 = 2000; separate from revenue & customer payments)
        r.SavingsDepositsTotal.Should().Be(2000m);
        r.SavingsTransferDebit.Should().Be(300m);
        r.SavingsTransferCredit.Should().Be(300m);

        // Employee advances & liability payments kept distinct from expenses
        r.EmployeeAdvancesDisbursed.Should().Be(2000m);
        r.EmployeeAdvancesRepaid.Should().Be(500m);
        r.LiabilityPaymentsTotal.Should().Be(2500m);
        r.ExpensesTotal.Should().Be(750m);

        // Internal transfer balanced pair (1500/1500); PaymentIn mirror excluded
        r.InternalTransferDebit.Should().Be(1500m);
        r.InternalTransferCredit.Should().Be(1500m);
        r.InternalTransfersTotal.Should().Be(1500m);
        ledger.Entries.Should().NotContain(e => e.EntryType == FinancialAccountLedgerEntryType.PaymentIn);

        // Purchases & supplier payments
        r.PurchasesTotal.Should().Be(4000m);
        r.SupplierPaymentsTotal.Should().Be(1500m);

        // Opening balance strictly from balanced journal (2500 DR / 2500 CR; no sub-ledger duplicates)
        r.OpeningBalanceDebit.Should().Be(2500m);
        r.OpeningBalanceCredit.Should().Be(2500m);
        ledger.Entries.Where(e => e.Classification == BusinessLedgerClassification.OpeningBalance).Should().HaveCount(2);

        // Classification summary check: only sales classifications affect revenue
        ledger.ByClassification.Where(c => c.AffectsRevenue)
            .Select(c => c.Classification)
            .Should().BeEquivalentTo(new[] { BusinessLedgerClassification.SalesRevenue, BusinessLedgerClassification.SalesReversal });
    }

    [Fact]
    public async Task BusinessLedger_BranchScopedUser_SeesOnlyAuthorizedBranchRows()
    {
        var ledger = await GetJsonAsync<CompleteBusinessLedgerDto>(
            $"/api/reports/business-ledger?from={_day1:yyyy-MM-dd}&to={_day3:yyyy-MM-dd}",
            allBranches: false);

        ledger.Entries.Should().NotBeEmpty();
        ledger.Entries.Should().OnlyContain(e => e.BranchId == _branchAId);
        // Business-wide liability payment (BranchId = null) and Shop Beta rows must not appear
        ledger.Reconciliation.LiabilityPaymentsTotal.Should().Be(0m);
        ledger.Reconciliation.GrossSalesRevenue.Should().Be(8000m); // 3000 + 4000 + 1000 voided (Branch A only)
    }

    [Fact]
    public async Task CustomerOutstandingReport_ReconcilesWithBalanceSummary_AndEnforcesBranchAccess()
    {
        var report = await GetJsonAsync<CustomerOutstandingReportDto>("/api/reports/customer-outstanding");
        var summary1 = await GetJsonAsync<CustomerBalanceSummaryDto>($"/api/customers/{_customerId}/balance-summary");

        var row1 = report.Customers.Single(c => c.CustomerId == _customerId);
        row1.NetBalance.Should().Be(summary1.NetBalance);
        row1.OutstandingBalance.Should().Be(summary1.OutstandingBalance);
        row1.UnpaidBillsBalance.Should().Be(summary1.UnpaidBillsBalance);
        row1.UnallocatedPayments.Should().Be(summary1.UnallocatedPayments);
        row1.IsReconciled.Should().BeTrue();
        row1.IsOverLimit.Should().BeTrue(); // 2500 net > 2000 limit
        report.OverLimitCustomers.Should().Be(1);

        // Unauthorized branch request returns 403
        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/reports/customer-outstanding?branchId={_branchBId}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(allBranches: false));
        req.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Exports_MonthlySalesAndBusinessLedger_SupportCsvXlsxPdf()
    {
        async Task<byte[]> DownloadAsync(string url, string expectedContentType)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken());
            req.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
            var res = await _client.SendAsync(req);
            res.StatusCode.Should().Be(HttpStatusCode.OK, url);
            res.Content.Headers.ContentType!.MediaType.Should().Be(expectedContentType);
            return await res.Content.ReadAsByteArrayAsync();
        }

        // Monthly sales CSV, XLSX, PDF
        var msCsv = await DownloadAsync($"/api/exports/monthly-sales?year={_year}&month={_month}&format=csv", "text/csv");
        msCsv[..3].Should().Equal(0xEF, 0xBB, 0xBF);
        Encoding.UTF8.GetString(msCsv[3..]).Should().Contain("13000.00");

        var msXlsx = await DownloadAsync($"/api/exports/monthly-sales?year={_year}&month={_month}&format=xlsx", OpeningBalanceXlsxCodec.ContentType);
        using (var zip = new ZipArchive(new MemoryStream(msXlsx), ZipArchiveMode.Read))
            zip.GetEntry("xl/workbook.xml").Should().NotBeNull();

        var msPdf = await DownloadAsync($"/api/reports/monthly-sales.pdf?year={_year}&month={_month}", "application/pdf");
        Encoding.ASCII.GetString(msPdf[..4]).Should().Be("%PDF");

        // Business ledger CSV, XLSX, PDF
        var blCsv = await DownloadAsync($"/api/exports/business-ledger?from={_day1:yyyy-MM-dd}&to={_day3:yyyy-MM-dd}&format=csv", "text/csv");
        Encoding.UTF8.GetString(blCsv[3..]).Should().Contain("SALES_REVENUE").And.Contain("INTERNAL_TRANSFER").And.Contain("SAVINGS_DEPOSIT");

        var blXlsx = await DownloadAsync($"/api/exports/business-ledger?from={_day1:yyyy-MM-dd}&to={_day3:yyyy-MM-dd}&format=xlsx", OpeningBalanceXlsxCodec.ContentType);
        using (var zip = new ZipArchive(new MemoryStream(blXlsx), ZipArchiveMode.Read))
            zip.GetEntry("xl/workbook.xml").Should().NotBeNull();

        var blPdf = await DownloadAsync($"/api/reports/business-ledger.pdf?from={_day1:yyyy-MM-dd}&to={_day3:yyyy-MM-dd}", "application/pdf");
        Encoding.ASCII.GetString(blPdf[..4]).Should().Be("%PDF");
    }

    [Fact]
    public async Task MonthlySales_AppliesInvoiceDiscount_AndMasksCostProfitWithoutPermission()
    {
        var ownerReport = await GetJsonAsync<MonthlySalesReportDto>("/api/reports/monthly-sales?year=2026&month=12");
        ownerReport.Sales.Revenue.Should().Be(1400m); // 900 discounted + 500 walk-in refund sale (voided excluded)
        ownerReport.ByCategory.Sum(c => c.Revenue).Should().Be(ownerReport.Sales.Revenue);
        ownerReport.ByProduct.Sum(p => p.Revenue).Should().Be(ownerReport.Sales.Revenue);
        ownerReport.ByProduct.Sum(p => p.Profit).Should().Be(ownerReport.Sales.Profit);

        var staffReport = await GetJsonAsync<MonthlySalesReportDto>("/api/reports/monthly-sales?year=2026&month=12", allBranches: false);
        staffReport.ByProduct.Should().NotBeEmpty();
        staffReport.ByProduct.Should().OnlyContain(p => p.Cost == 0m && p.Profit == 0m);
    }

    [Fact]
    public async Task BusinessLedger_WalkInVoidsRefunds_PreserveReceipts_AndEnforceFinanceOpsAuth()
    {
        // Dec 2: original sale + cash receipt for subsequently voided walk-in invoice MUST remain
        var dec2Owner = await GetJsonAsync<CompleteBusinessLedgerDto>("/api/reports/business-ledger?from=2026-12-02&to=2026-12-02");
        dec2Owner.Entries.Should().Contain(e => e.Classification == BusinessLedgerClassification.CustomerPayment && e.ReferenceId == "INV-DEC-WVOID" && e.Debit == 500m);
        dec2Owner.Entries.Should().NotContain(e => e.Classification == BusinessLedgerClassification.SalesReversal && e.ReferenceId == "INV-DEC-WVOID");

        // Dec 10: walk-in void (500) + partial refund (200) appear on event date, NOT sale date
        var dec10Owner = await GetJsonAsync<CompleteBusinessLedgerDto>("/api/reports/business-ledger?from=2026-12-10&to=2026-12-10");
        dec10Owner.Entries.Should().Contain(e => e.Classification == BusinessLedgerClassification.SalesReversal && e.ReferenceId == "INV-DEC-WVOID" && e.Debit == 500m);
        dec10Owner.Entries.Should().Contain(e => e.Classification == BusinessLedgerClassification.SalesReversal && e.ReferenceId == "INV-DEC-WREF" && e.Debit == 200m);
        dec10Owner.Reconciliation.LiabilityPaymentsTotal.Should().Be(600m);

        // Non-owner without FinanceOps permissions: omitted from default ledger, 403 on explicit request
        var staffLedger = await GetJsonAsync<CompleteBusinessLedgerDto>($"/api/reports/business-ledger?from={_day1:yyyy-MM-dd}&to={_day3:yyyy-MM-dd}", allBranches: false);
        staffLedger.Reconciliation.ExpensesTotal.Should().Be(0m);
        staffLedger.Reconciliation.EmployeeAdvancesDisbursed.Should().Be(0m);
        staffLedger.Reconciliation.LiabilityPaymentsTotal.Should().Be(0m);

        var forbiddenExpenseReq = new HttpRequestMessage(HttpMethod.Get, $"/api/reports/business-ledger?from={_day1:yyyy-MM-dd}&to={_day3:yyyy-MM-dd}&classifications=EXPENSE");
        forbiddenExpenseReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(allBranches: false));
        forbiddenExpenseReq.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        (await _client.SendAsync(forbiddenExpenseReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Customer outstanding rejects NUL search with 400 (not 500)
        var nulSearchReq = new HttpRequestMessage(HttpMethod.Get, "/api/reports/customer-outstanding?search=%00");
        nulSearchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken());
        nulSearchReq.Headers.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
        (await _client.SendAsync(nulSearchReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void ShopBrandingHelper_ResolveAuthorizedBranchId_NeverLeaksUnauthorizedBranch()
    {
        var staffScope = new TestAccessScope(_tenantId, _branchAUserId, allBranches: false, new[] { _branchAId });

        Muhaasib.Api.Controllers.ShopBrandingHelper.ResolveAuthorizedBranchId(
            new[] { _branchBId, _branchAId }, staffScope).Should().Be(_branchAId);
        Muhaasib.Api.Controllers.ShopBrandingHelper.ResolveAuthorizedBranchId(
            new[] { _branchBId }, staffScope).Should().BeNull();
    }

    private sealed class TestAccessScope(Guid tenantId, Guid userId, bool allBranches, IEnumerable<Guid> branchIds) : IAccessScope
    {
        private readonly HashSet<Guid> _branchIds = branchIds.ToHashSet();
        private readonly HashSet<string> _permissions = new(StringComparer.Ordinal);
        public bool IsAuthenticated => true;
        public bool HasTenantContext => true;
        public Guid TenantId => tenantId;
        public Guid UserId => userId;
        public bool AllBranches => allBranches;
        public IReadOnlySet<Guid> BranchIds => _branchIds;
        public IReadOnlySet<string> Permissions => _permissions;
        public int TokenVersion => 1;
        public string? DeviceId => "test-device";
        public bool HasPermission(string permission) => _permissions.Contains(permission);
        public bool HasBranchAccess(Guid branchId) => allBranches || _branchIds.Contains(branchId);
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    private static TimeZoneInfo ResolveIst()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
    }
}
