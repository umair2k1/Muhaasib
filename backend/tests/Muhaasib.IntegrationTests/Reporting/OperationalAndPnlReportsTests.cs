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
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.DateRangeSales;
using Muhaasib.Application.Reporting.DiscountsAndReturns;
using Muhaasib.Application.Reporting.MonthlySales;
using Muhaasib.Application.Reporting.ProfitAndLoss;
using Muhaasib.Application.Reporting.StockAdjustments;
using Muhaasib.Application.Reporting.SupplierOutstanding;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Reporting;

[Collection("postgres")]
public class OperationalAndPnlReportsTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _branchBId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _workerNoPermUserId = Guid.NewGuid();
    private readonly Guid _workerPnlUserId = Guid.NewGuid();
    private readonly Guid _ownerRoleId = Guid.NewGuid();
    private readonly Guid _workerRoleId = Guid.NewGuid();
    private readonly Guid _managerRoleId = Guid.NewGuid();

    private Guid _cookerId;
    private Guid _cookerVariantId;
    private Guid _flaskId;
    private Guid _supplierAId;
    private Guid _supplierBId;
    private DateOnly _day1;
    private DateOnly _day2;
    private DateOnly _day3;
    private string _subdomain = default!;

    public OperationalAndPnlReportsTests(PostgresTestFixture fixture)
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
        _day1 = new DateOnly(2026, 11, 2);
        _day2 = new DateOnly(2026, 11, 5);
        _day3 = new DateOnly(2026, 11, 8);
        _subdomain = "opr-" + _tenantId.ToString("N")[..8];

        DateTimeOffset ToUtc(DateOnly d, int hour, int minute)
        {
            var local = d.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Unspecified);
            return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
        }

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Operational Reports Tenant", timezone: "Asia/Kolkata", subdomain: _subdomain);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branchA = Branch.Create(_tenantId, "SHA", "Shop Alpha");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        var branchB = Branch.Create(_tenantId, "SHB", "Shop Beta");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchB, _branchBId);
        db.Branches.AddRange(branchA, branchB);

        var owner = User.Create(_tenantId, $"owner-{_ownerUserId:N}@muhaasib.test", passwordHash, "Owner One");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(owner, _ownerUserId);
        var workerNoPerm = User.Create(_tenantId, $"worker-{_workerNoPermUserId:N}@muhaasib.test", passwordHash, "Worker Basic");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(workerNoPerm, _workerNoPermUserId);
        var workerPnl = User.Create(_tenantId, $"mgr-{_workerPnlUserId:N}@muhaasib.test", passwordHash, "Manager PnL");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(workerPnl, _workerPnlUserId);
        db.Users.AddRange(owner, workerNoPerm, workerPnl);

        var ownerRole = Role.Create(_tenantId, "Owner");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleId);
        var workerRole = Role.Create(_tenantId, "Cashier");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleId);
        var managerRole = Role.Create(_tenantId, "BranchManager");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(managerRole, _managerRoleId);
        db.Roles.AddRange(ownerRole, workerRole, managerRole);

        db.RolePermissions.Add(RolePermission.Create(_managerRoleId, PermissionCatalog.ReportsProfitView));
        db.RolePermissions.Add(RolePermission.Create(_managerRoleId, PermissionCatalog.ExpensesManage));

        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_ownerUserId, _branchBId, isDefault: false));

        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_workerNoPermUserId, _workerRoleId, _branchAId));
        db.UserBranches.Add(UserBranch.Create(_workerNoPermUserId, _branchAId, isDefault: true));

        db.UserRoleAssignments.Add(UserRoleAssignment.Create(_workerPnlUserId, _managerRoleId, _branchAId));
        db.UserBranches.Add(UserBranch.Create(_workerPnlUserId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_workerPnlUserId, _branchBId, isDefault: false));

        // Products & variants
        var cooker = Product.Create(_tenantId, "Prestige Cooker", "Cookers", 2000m, 1200m, 18m, "7615");
        _cookerId = cooker.Id;
        var cookerVariant = ProductVariant.Create(_tenantId, cooker.Id, "PC-5L-RED", "5L Red", 2000m, 1200m, isDefault: true);
        _cookerVariantId = cookerVariant.Id;
        var flask = Product.Create(_tenantId, "Milton Flask", "Flasks", 1000m, 600m, 18m, "9617");
        _flaskId = flask.Id;
        db.Products.AddRange(cooker, flask);
        db.ProductVariants.Add(cookerVariant);

        // Cost pool & dated cost history: 650 at sale time (day1 08:00), later purchase raises live pool to 999 (day3 18:00).
        // Null-snapshot lines MUST use the dated 650 cost, never the later 999 live pool cost.
        db.InventoryCostPools.Add(InventoryCostPool.Create(_tenantId, flask.Id, null, 999m, 20, ToUtc(_day3, 18, 0)));
        var day1Recalc = new PooledWacRecalculation(0m, 650m, 0, 10, 10, 0m, 6500m, 6500m, 650m);
        var day1Alloc = new LandedCostAllocation(6500m, 0m, 0m, 0m, 0m, 6500m, 650m);
        db.Set<InventoryCostHistory>().Add(InventoryCostHistory.Create(
            _tenantId, _branchAId, flask.Id, null, null, day1Recalc, 650m, day1Alloc, _ownerUserId, ToUtc(_day1, 8, 0)));
        var day3Recalc = new PooledWacRecalculation(650m, 999m, 10, 10, 20, 6500m, 13480m, 19980m, 1348m);
        var day3Alloc = new LandedCostAllocation(13480m, 0m, 0m, 0m, 0m, 13480m, 1348m);
        db.Set<InventoryCostHistory>().Add(InventoryCostHistory.Create(
            _tenantId, _branchAId, flask.Id, null, null, day3Recalc, 1348m, day3Alloc, _ownerUserId, ToUtc(_day3, 18, 0)));

        // Customers
        var customer = Customer.Create(_tenantId, "Kiran Shah", "9811111111", null);
        db.Customers.Add(customer);

        // Sale 1 (Branch A, Day 1): 1 Cooker (list 2000, line disc 100 => 1900) + 1 Flask (1000) => subtotal 2900
        // Regular bill disc 150 + savings benefit disc 50 => Sale.Discount = 200, GrandTotal = 2700
        // Cooker cost = 1200 (snapshot), Flask cost = 650 (pooled WAC fallback because snapshot is null)
        var sale1 = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-OP-001", ToUtc(_day1, 10, 0),
            customer.Id, customer.Name, null,
            2288.14m, 205.93m, 205.93m, 2700m, 200m, 2000m, PaymentMode.Cash, null, null, _ownerUserId, ToUtc(_day1, 10, 0));
        sale1.AttachSavingsBenefit(50m, 5m);
        db.Sales.Add(sale1);
        db.SaleItems.Add(SaleItem.Create(
            _tenantId, sale1.Id, cooker.Id, cooker.Name, cooker.Category ?? "Uncategorized", 1,
            1900m, 1200m, "7615", false, 1610.17m, 144.92m, 144.91m, null,
            productVariantId: cookerVariant.Id, listPricePerUnit: 2000m, discountAmount: 100m, discountPercent: 5m));
        db.SaleItems.Add(SaleItem.Create(
            _tenantId, sale1.Id, flask.Id, flask.Name, flask.Category ?? "Uncategorized", 1,
            1000m, null, "9617", false, 847.46m, 76.27m, 76.27m, null));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateDebit(_tenantId, customer.Id, sale1.Id, CustomerLedgerEntryType.Invoice, 2700m, _branchAId, _day1, sale1.InvoiceNumber, ToUtc(_day1, 10, 0)));
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, sale1.Id, 2000m, PaymentMode.Cash, _day1, _ownerUserId, ToUtc(_day1, 10, 0)));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(_tenantId, customer.Id, sale1.Id, CustomerLedgerEntryType.Payment, 2000m, _branchAId, _day1, sale1.InvoiceNumber, ToUtc(_day1, 10, 0)));

        // Sale 2 (Branch B, Day 2): 2 Flasks = 2000, Cash paid 2000, cost = 1200 (snapshot 600 each)
        var sale2 = Sale.CreateTaxInvoice(
            _tenantId, _branchBId, "INV-OP-002", ToUtc(_day2, 11, 0),
            null, "Walk-in Guest", null,
            1694.92m, 152.54m, 152.54m, 2000m, 0m, 2000m, PaymentMode.UPI, null, null, _ownerUserId, ToUtc(_day2, 11, 0));
        db.Sales.Add(sale2);
        db.SaleItems.Add(SaleItem.Create(
            _tenantId, sale2.Id, flask.Id, flask.Name, flask.Category ?? "Uncategorized", 2,
            1000m, 600m, "9617", false, 1694.92m, 152.54m, 152.54m, null));
        db.CustomerPayments.Add(CustomerPayment.Create(_tenantId, sale2.Id, 2000m, PaymentMode.UPI, _day2, _ownerUserId, ToUtc(_day2, 11, 0)));

        // Named-customer partial refund on Day 2 for Branch A (₹500) + sellable return movement
        // Note: destination inventory cost is 450, but Sale 1 Flask's original recognized cost is 650 (dated history).
        // P&L MUST reverse original sale recognized cost (650), NOT destination movement UnitCost (450)!
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(_tenantId, customer.Id, sale1.Id, CustomerLedgerEntryType.Refund, 500m, _branchAId, _day2, sale1.InvoiceNumber, ToUtc(_day2, 14, 0)));
        db.InventoryMovements.Add(InventoryMovement.Create(_tenantId, _branchAId, flask.Id, null, MovementType.SaleRefund, 1, 450m, "SaleRefund", sale1.Id.ToString(), _ownerUserId, ToUtc(_day2, 14, 0)));
        // Damaged return movement (info only — NOT deducted from COGS; original recognized cost = 1200)
        db.InventoryMovements.Add(InventoryMovement.Create(_tenantId, _branchAId, cooker.Id, null, MovementType.SaleRefundDamaged, 1, 150m, "SaleRefund", sale1.Id.ToString(), _ownerUserId, ToUtc(_day2, 15, 0)));

        // Walk-in void on Day 3 for Branch B (₹400) via AuditLogEntry
        var walkInVoidSale = Sale.CreateTaxInvoice(
            _tenantId, _branchBId, "INV-OP-003", ToUtc(_day3, 9, 0),
            null, "Walk-in Void", null,
            338.98m, 30.51m, 30.51m, 400m, 0m, 0m, PaymentMode.Cash, null, null, _ownerUserId, ToUtc(_day3, 9, 0));
        walkInVoidSale.MarkVoided();
        db.Sales.Add(walkInVoidSale);
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            _tenantId, _branchBId, "corr-void", _ownerUserId,
            "sale.voided", "Sale", walkInVoidSale.Id.ToString(),
            """{"GrandTotal":400.00}""", ToUtc(_day3, 10, 0)));

        // Suppliers & ledger entries
        var supplierA = Supplier.Create(_tenantId, "Alpha Steel", "9000000001", "Mumbai", "Cookers", null, ToUtc(_day1, 9, 0));
        _supplierAId = supplierA.Id;
        var supplierB = Supplier.Create(_tenantId, "Beta Glass", "9000000002", "Pune", "Flasks", null, ToUtc(_day1, 9, 0));
        _supplierBId = supplierB.Id;
        db.Suppliers.AddRange(supplierA, supplierB);

        // Supplier A: opening 1000, bill 5000 (Branch A), payment 2000 (Branch A), return credit 600 (Branch A) => payable 3400
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateCredit(_tenantId, supplierA.Id, _branchAId, SupplierLedgerEntryType.OpeningBalance, 1000m, _day1, "OB-1", ToUtc(_day1, 9, 0)));
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateCredit(_tenantId, supplierA.Id, _branchAId, SupplierLedgerEntryType.Bill, 5000m, _day1, "BILL-1", ToUtc(_day1, 9, 30)));
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateDebit(_tenantId, supplierA.Id, _branchAId, SupplierLedgerEntryType.Payment, 2000m, _day2, "PAY-1", ToUtc(_day2, 12, 0)));
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateDebit(_tenantId, supplierA.Id, _branchAId, SupplierLedgerEntryType.ReturnCredit, 600m, _day2, "RET-1", ToUtc(_day2, 13, 0)));

        // Supplier B: bill 1000 (Branch B), payment 1300 (Branch B) => net -300 (advance credit 300)
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateCredit(_tenantId, supplierB.Id, _branchBId, SupplierLedgerEntryType.Bill, 1000m, _day1, "BILL-2", ToUtc(_day1, 9, 45)));
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateDebit(_tenantId, supplierB.Id, _branchBId, SupplierLedgerEntryType.Payment, 1300m, _day2, "PAY-2", ToUtc(_day2, 12, 30)));

        // Supplier return on Branch A: return credit 600 vs posted movement cost 550 (even though item PurchasePrice is 600) => P&L variance +50
        var supRet = SupplierReturn.Create(_tenantId, _branchAId, "SHA-R-20261105-001", _day2, supplierA.Id, supplierA.Phone, supplierA.Address, SettlementType.PayableDeduction, "Defective handle", null, _ownerUserId, ToUtc(_day2, 13, 0));
        supRet.AddItem(flask.Id, flask.Name, 1, 600m, 600m);
        db.SupplierReturns.Add(supRet);
        db.InventoryMovements.Add(InventoryMovement.Create(
            _tenantId, _branchAId, flask.Id, null, MovementType.SupplierReturn, -1, 550m, "SupplierReturn", supRet.Id.ToString(), _ownerUserId, ToUtc(_day2, 13, 0)));

        // Settled supplier (bill 100 + payment 100 => CurrentPayable = 0) to verify includeZeroBalance=false excludes it.
        var settledSup = Supplier.Create(_tenantId, "Settled Co", "9000000003", "Delhi", "Misc", null, ToUtc(_day1, 9, 0));
        db.Suppliers.Add(settledSup);
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateCredit(_tenantId, settledSup.Id, _branchAId, SupplierLedgerEntryType.Bill, 100m, _day1, "BILL-SET", ToUtc(_day1, 9, 50)));
        db.SupplierLedgerEntries.Add(SupplierLedgerEntry.CreateDebit(_tenantId, settledSup.Id, _branchAId, SupplierLedgerEntryType.Payment, 100m, _day2, "PAY-SET", ToUtc(_day2, 12, 50)));

        // Stock adjustments history: manual adjustment (+audit RefId), stock count variance (+session), damaged write-off (+audit)
        var adjAt = ToUtc(_day2, 16, 0);
        db.InventoryMovements.Add(InventoryMovement.Create(_tenantId, _branchAId, cooker.Id, null, MovementType.Adjustment, 5, 1200m, "Adjustment", "adj-1", _ownerUserId, adjAt, deviceId: "DEV-A1", operationId: "OP-ADJ-1", productVariantId: cookerVariant.Id));
        db.AuditLogEntries.Add(AuditLogEntry.Create(_tenantId, _branchAId, "corr-adj", _ownerUserId, "inventory.adjusted", "Product", cooker.Id.ToString(), """{"RefId":"adj-1","QtyDelta":5,"Reason":"Found extra stock on shelf"}""", adjAt, deviceId: "DEV-A1", operationId: "OP-ADJ-1"));

        var countSession = StockCountSession.Create(_tenantId, _branchBId, "CNT-20261106-001", _ownerUserId, ToUtc(_day2, 17, 0), notes: "Monthly physical count");
        countSession.AddOrUpdateLine(flask.Id, null, 10, 8, 600m, "Short by 2");
        countSession.Reconcile(_ownerUserId, ToUtc(_day2, 18, 0));
        db.StockCountSessions.Add(countSession);
        db.InventoryMovements.Add(InventoryMovement.Create(_tenantId, _branchBId, flask.Id, null, MovementType.StockCountAdjustment, -2, 600m, "StockCount", countSession.Id.ToString(), _ownerUserId, ToUtc(_day2, 18, 0), deviceId: "DEV-B1", operationId: "OP-CNT-1"));

        var dmgAt = ToUtc(_day3, 11, 0);
        db.InventoryMovements.Add(InventoryMovement.Create(_tenantId, _branchAId, flask.Id, null, MovementType.DamagedAdjustment, -1, 600m, "DamagedStock", "dmg-1", _ownerUserId, dmgAt, deviceId: "DEV-A2", operationId: "OP-DMG-1"));
        db.AuditLogEntries.Add(AuditLogEntry.Create(_tenantId, _branchAId, "corr-dmg", _ownerUserId, "inventory.damaged_recorded", "Product", flask.Id.ToString(), """{"RefId":"dmg-1","Action":"WriteOffDamaged","QtyDelta":-1,"Reason":"Cracked lid"}""", dmgAt, deviceId: "DEV-A2", operationId: "OP-DMG-1"));

        // Expenses: Branch A = 400, Business-wide (null branch) = 100 => Total = 500
        db.Expenses.Add(Expense.Create(_tenantId, _branchAId, "Shop Electricity", 400m, "Utilities", _day2, null, _ownerUserId, ToUtc(_day2, 12, 0)));
        db.Expenses.Add(Expense.Create(_tenantId, null, "Software Renewal", 100m, "Overhead", _day2, null, _ownerUserId, ToUtc(_day2, 12, 5)));

        // Named-customer even exchange (SaleExchange + Refund ledger credit 600 + replacement sale 600 settled via ExchangeCreditApplied)
        // Verifies: (a) ExchangeCreditApplied lowers OutstandingAmount without entering CollectedAmount,
        //           (b) named-customer exchange is classified as ExchangeReturn (not Refund, no double counting).
        var exSale = Sale.CreateTaxInvoice(
            _tenantId, _branchAId, "INV-OP-EX-REP", ToUtc(_day3, 12, 0),
            customer.Id, customer.Name, null,
            508.47m, 45.76m, 45.77m, 600m, 0m, 0m, PaymentMode.Cash, null, null, _ownerUserId, ToUtc(_day3, 12, 0));
        exSale.ApplyExchangeCredit(600m);
        db.Sales.Add(exSale);
        db.SaleItems.Add(SaleItem.Create(
            _tenantId, exSale.Id, flask.Id, flask.Name, flask.Category ?? "Uncategorized", 1,
            600m, 400m, "9617", false, 508.47m, 45.76m, 45.77m, null));
        db.SaleExchanges.Add(SaleExchange.Create(
            _tenantId, _branchAId, sale1.Id, exSale.Id, _branchAId,
            600m, 600m, 0m, null, "Color swap", _ownerUserId, ToUtc(_day3, 12, 0)));
        db.CustomerLedgerEntries.Add(CustomerLedgerEntry.CreateCredit(
            _tenantId, customer.Id, sale1.Id, CustomerLedgerEntryType.Refund,
            600m, _branchAId, _day3, sale1.InvoiceNumber, ToUtc(_day3, 12, 0)));

        // Non-P&L items that MUST be strictly excluded from P&L profit:
        // 1) Customer savings deposit ₹1,500
        var savingsAcc = CustomerSavingsAccount.Create(_tenantId, customer.Id, _ownerUserId, "DEV-OWNER", ToUtc(_day1, 9, 0));
        db.CustomerSavingsAccounts.Add(savingsAcc);
        db.CustomerSavingsLedgerEntries.Add(CustomerSavingsLedgerEntry.CreateDeposit(
            _tenantId, savingsAcc.Id, customer.Id, _branchAId, 1500m, _day1, PaymentMode.Cash,
            null, "SAV-1", null, _ownerUserId, "DEV-OWNER", "OP-SAV-1", ToUtc(_day1, 12, 0)));

        // 2) Employee advance disbursed ₹800 + repaid ₹200
        var adv = EmployeeAdvance.CreateApproved(
            _tenantId, _workerNoPermUserId, _branchAId, EmployeeAdvanceType.SalaryAdvance,
            800m, _day1, "Festival advance", _ownerUserId, "DEV-OWNER", ToUtc(_day1, 13, 0));
        adv.MarkDisbursed(_ownerUserId, "DEV-OWNER", _branchAId, _day1, PaymentMode.Cash, null, "ADV-1", ToUtc(_day1, 13, 5));
        db.EmployeeAdvances.Add(adv);
        db.EmployeeAdvanceLedgerEntries.Add(EmployeeAdvanceLedgerEntry.Create(
            _tenantId, adv.Id, _workerNoPermUserId, _branchAId, EmployeeAdvanceLedgerEntryType.Disbursement,
            800m, _day1, PaymentMode.Cash, null, null, null, "ADV-1", null, _ownerUserId, "DEV-OWNER", "OP-ADV-1", ToUtc(_day1, 13, 5)));
        db.EmployeeAdvanceLedgerEntries.Add(EmployeeAdvanceLedgerEntry.Create(
            _tenantId, adv.Id, _workerNoPermUserId, _branchAId, EmployeeAdvanceLedgerEntryType.Repayment,
            200m, _day2, PaymentMode.Cash, null, null, null, "ADV-REP-1", null, _ownerUserId, "DEV-OWNER", "OP-ADV-2", ToUtc(_day2, 13, 5)));

        // 3) Internal transfer ₹1,200 between Shop A cash & Bank
        var cashA = FinancialAccount.Create(_tenantId, "CASH-A", "Shop A Cash", FinancialAccountType.ShopCash, _ownerUserId, ToUtc(_day1, 8, 0), branchId: _branchAId, isSystem: true);
        var bank = FinancialAccount.Create(_tenantId, "BANK-1", "Main Bank", FinancialAccountType.Bank, _ownerUserId, ToUtc(_day1, 8, 0), isSystem: true);
        db.FinancialAccounts.AddRange(cashA, bank);
        db.InternalTransfers.Add(InternalTransfer.Create(
            _tenantId, "TRF-OP-1", cashA.Id, _branchAId, bank.Id, null, 1200m, _day2, _ownerUserId, ToUtc(_day2, 15, 0)));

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
            "DELETE FROM inventory_movements WHERE tenant_id = @tId; " +
            "DELETE FROM stock_count_lines WHERE tenant_id = @tId; " +
            "DELETE FROM stock_count_sessions WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_history WHERE tenant_id = @tId; " +
            "DELETE FROM inventory_cost_pools WHERE tenant_id = @tId; " +
            "DELETE FROM debit_note_items WHERE tenant_id = @tId; " +
            "DELETE FROM debit_notes WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_return_items WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_returns WHERE tenant_id = @tId; " +
            "DELETE FROM supplier_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM suppliers WHERE tenant_id = @tId; " +
            "DELETE FROM internal_transfers WHERE tenant_id = @tId; " +
            "DELETE FROM financial_accounts WHERE tenant_id = @tId; " +
            "DELETE FROM employee_advance_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM employee_advances WHERE tenant_id = @tId; " +
            "DELETE FROM customer_savings_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM customer_savings_accounts WHERE tenant_id = @tId; " +
            "DELETE FROM expenses WHERE tenant_id = @tId; " +
            "DELETE FROM credit_note_items WHERE tenant_id = @tId; " +
            "DELETE FROM credit_notes WHERE tenant_id = @tId; " +
            "DELETE FROM sale_exchanges WHERE tenant_id = @tId; " +
            "DELETE FROM customer_payments WHERE tenant_id = @tId; " +
            "DELETE FROM customer_ledger_entries WHERE tenant_id = @tId; " +
            "DELETE FROM sale_items WHERE tenant_id = @tId; " +
            "DELETE FROM sales WHERE tenant_id = @tId; " +
            "DELETE FROM customers WHERE tenant_id = @tId; " +
            "DELETE FROM product_variants WHERE tenant_id = @tId; " +
            "DELETE FROM products WHERE tenant_id = @tId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM role_permissions WHERE role_id = @mRoleId; " +
            "DELETE FROM user_role_assignments WHERE user_id IN (@oId, @wId, @mId); " +
            "DELETE FROM user_branches WHERE user_id IN (@oId, @wId, @mId); " +
            "DELETE FROM roles WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE tenant_id = @tId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        cmd.Parameters.AddWithValue("mRoleId", _managerRoleId);
        cmd.Parameters.AddWithValue("oId", _ownerUserId);
        cmd.Parameters.AddWithValue("wId", _workerNoPermUserId);
        cmd.Parameters.AddWithValue("mId", _workerPnlUserId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task DateRangeSales_ReconcilesWithMonthlySalesAndSupportsFilters()
    {
        var token = await LoginAsync($"owner-{_ownerUserId:N}@muhaasib.test", "Password123!");
        SetAuth(token);

        var drs = await _client.GetFromJsonAsync<DateRangeSalesReportDto>(
            $"/api/reports/date-range-sales?from=2026-11-01&to=2026-11-30");
        var monthly = await _client.GetFromJsonAsync<MonthlySalesReportDto>(
            "/api/reports/monthly-sales?year=2026&month=11");

        drs.Should().NotBeNull();
        monthly.Should().NotBeNull();
        drs!.Sales.Revenue.Should().Be(monthly!.Sales.Revenue);
        drs.Sales.InvoiceCount.Should().Be(monthly.Sales.InvoiceCount);
        drs.CollectedAmount.Should().Be(monthly.CollectedAmount);
        drs.SavingsDepositsCollected.Should().Be(1500m);

        // Variant & dated cost history verified (header GST on Sale 1 is 411.86, NOT pre-discount line sum 442.37)
        var cookerRow = drs.ByProductVariant.Single(p => p.ProductId == _cookerId);
        cookerRow.ProductVariantId.Should().Be(_cookerVariantId);
        cookerRow.VariantName.Should().Be("5L Red");
        cookerRow.Sku.Should().Be("PC-5L-RED");
        cookerRow.LineDiscountAmount.Should().Be(100m);
        drs.Sales.GstCollected.Should().Be(716.94m + 91.53m); // Sale 1 (411.86) + Sale 2 (305.08) + Exchange replacement (91.53)
        drs.ByProductVariant.Sum(p => p.GstCollected).Should().Be(808.47m);
        drs.Sales.BuyingCost.Should().Be(3450m); // 1200 cooker + 650 flask (dated day1 cost, NOT day3 999) + 1200 sale2 flasks + 400 exSale
        drs.CollectedAmount.Should().Be(4000m); // ExchangeCreditApplied (600) is NOT new tender collected
        drs.OutstandingAmount.Should().Be(700m); // Sale 1 (2700-2000=700) + Sale 2 (0) + exSale (600-600 exchange credit = 0)

        // Branch filter
        var branchA = await _client.GetFromJsonAsync<DateRangeSalesReportDto>(
            $"/api/reports/date-range-sales?from=2026-11-01&to=2026-11-30&branchIds={_branchAId}");
        branchA!.Sales.Revenue.Should().Be(3300m); // 2700 + 600 exchange replacement
        branchA.ByBranch.Should().ContainSingle(b => b.BranchId == _branchAId);

        // Category filter marks IsLineFiltered and keeps payments zeroed
        var cookersOnly = await _client.GetFromJsonAsync<DateRangeSalesReportDto>(
            "/api/reports/date-range-sales?from=2026-11-01&to=2026-11-30&category=Cookers");
        cookersOnly!.IsLineFiltered.Should().BeTrue();
        cookersOnly.CollectedAmount.Should().Be(0m);
        cookersOnly.ByProductVariant.Should().ContainSingle(p => p.ProductId == _cookerId);

        // Basic worker without cost/profit permissions sees zeroed cost & profit
        var workerToken = await LoginAsync($"worker-{_workerNoPermUserId:N}@muhaasib.test", "Password123!");
        SetAuth(workerToken);
        var workerDrs = await _client.GetFromJsonAsync<DateRangeSalesReportDto>(
            "/api/reports/date-range-sales?from=2026-11-01&to=2026-11-30");
        workerDrs!.Sales.BuyingCost.Should().Be(0m);
        workerDrs.Sales.Profit.Should().Be(0m);
        workerDrs.ByProductVariant.Should().OnlyContain(p => p.Cost == 0m && p.Profit == 0m);
    }

    [Fact]
    public async Task DiscountsAndReturns_ReconcilesDiscountsSalesReturnsAndPurchaseReturns()
    {
        var token = await LoginAsync($"owner-{_ownerUserId:N}@muhaasib.test", "Password123!");
        SetAuth(token);

        var report = await _client.GetFromJsonAsync<DiscountsAndReturnsReportDto>(
            "/api/reports/discounts-returns?from=2026-11-01&to=2026-11-30");

        report.Should().NotBeNull();
        report!.Discounts.LineDiscountTotal.Should().Be(100m);
        report.Discounts.RegularBillDiscountTotal.Should().Be(150m);
        report.Discounts.SavingsBenefitDiscountTotal.Should().Be(50m);
        report.Discounts.TotalDiscounts.Should().Be(300m);
        report.Discounts.DiscountedInvoiceCount.Should().Be(1);

        report.RefundsTotal.Should().Be(500m);
        report.ExchangeReturnsTotal.Should().Be(600m); // named-customer exchange reclassified from Refund, zero double count
        report.VoidReversalsTotal.Should().Be(400m);
        report.SalesReturnsTotal.Should().Be(1500m);
        report.PurchaseReturnCount.Should().Be(1);
        report.PurchaseReturnsTotal.Should().Be(600m);

        // Consolidated equals sum of branches
        report.ByBranch.Sum(b => b.Discounts.TotalDiscounts).Should().Be(report.Discounts.TotalDiscounts);
        report.ByBranch.Sum(b => b.SalesReturnsTotal).Should().Be(report.SalesReturnsTotal);
        report.ByBranch.Sum(b => b.PurchaseReturnsTotal).Should().Be(report.PurchaseReturnsTotal);

        // Branch filter
        var branchA = await _client.GetFromJsonAsync<DiscountsAndReturnsReportDto>(
            $"/api/reports/discounts-returns?from=2026-11-01&to=2026-11-30&branchIds={_branchAId}");
        branchA!.SalesReturnsTotal.Should().Be(1100m); // 500 refund + 600 exchange return
        branchA.PurchaseReturnsTotal.Should().Be(600m);
    }

    [Fact]
    public async Task SupplierOutstanding_ReconcilesPayablesAdvanceCreditAndBranchAccess()
    {
        var token = await LoginAsync($"owner-{_ownerUserId:N}@muhaasib.test", "Password123!");
        SetAuth(token);

        var consolidated = await _client.GetFromJsonAsync<SupplierOutstandingReportDto>(
            "/api/reports/supplier-outstanding");

        consolidated.Should().NotBeNull();
        consolidated!.TotalSuppliers.Should().Be(2); // Settled Co (CurrentPayable=0) excluded when includeZeroBalance=false
        consolidated.TotalOpeningBalance.Should().Be(1000m);
        consolidated.TotalPurchases.Should().Be(6000m);
        consolidated.TotalPayments.Should().Be(3300m);
        consolidated.TotalReturns.Should().Be(600m);
        consolidated.TotalOutstandingPayable.Should().Be(3400m);
        consolidated.TotalAdvanceCredit.Should().Be(300m);
        consolidated.NetPayableBalance.Should().Be(3100m);

        var withZero = await _client.GetFromJsonAsync<SupplierOutstandingReportDto>(
            "/api/reports/supplier-outstanding?includeZeroBalance=true");
        withZero!.TotalSuppliers.Should().Be(3);

        var supA = consolidated.Suppliers.Single(s => s.SupplierId == _supplierAId);
        supA.CurrentPayable.Should().Be(3400m);
        var supB = consolidated.Suppliers.Single(s => s.SupplierId == _supplierBId);
        supB.AdvanceCredit.Should().Be(300m);

        // Worker without purchases:manage gets 403 even on consolidated or branch-scoped views
        var workerToken = await LoginAsync($"worker-{_workerNoPermUserId:N}@muhaasib.test", "Password123!");
        SetAuth(workerToken);
        var forbidden = await _client.GetAsync($"/api/reports/supplier-outstanding?branchId={_branchBId}");
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var forbiddenConsolidated = await _client.GetAsync("/api/reports/supplier-outstanding?includeZeroBalance=true");
        forbiddenConsolidated.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task StockAdjustments_ReturnsAttributedManualCountAndDamagedMovements()
    {
        var token = await LoginAsync($"owner-{_ownerUserId:N}@muhaasib.test", "Password123!");
        SetAuth(token);

        var report = await _client.GetFromJsonAsync<StockAdjustmentsReportDto>(
            "/api/reports/stock-adjustments?from=2026-11-01&to=2026-11-30");

        report.Should().NotBeNull();
        report!.TotalMovements.Should().Be(3);
        report.TotalQtyAdded.Should().Be(5);
        report.TotalQtyRemoved.Should().Be(3);
        report.NetQtyDelta.Should().Be(2);

        var manual = report.Entries.Single(e => e.MovementType == MovementType.Adjustment);
        manual.CreatedByName.Should().Be("Owner One");
        manual.DeviceId.Should().Be("DEV-A1");
        manual.Reason.Should().Be("Found extra stock on shelf");
        manual.VariantName.Should().Be("5L Red");

        var countAdj = report.Entries.Single(e => e.MovementType == MovementType.StockCountAdjustment);
        countAdj.ReferenceLabel.Should().Be("CNT-20261106-001");
        countAdj.Reason.Should().Be("Monthly physical count");

        var damaged = report.Entries.Single(e => e.MovementType == MovementType.DamagedAdjustment);
        damaged.Reason.Should().Contain("Cracked lid");
        damaged.DeviceId.Should().Be("DEV-A2");

        // Filter by movement type
        var onlyDamaged = await _client.GetFromJsonAsync<StockAdjustmentsReportDto>(
            "/api/reports/stock-adjustments?from=2026-11-01&to=2026-11-30&movementTypes=DamagedAdjustment");
        onlyDamaged!.Entries.Should().ContainSingle(e => e.MovementType == MovementType.DamagedAdjustment);

        // Worker without inventory:cost:view / reports:profit:view sees redacted UnitCost & ValueDelta across rows and summaries
        var workerToken = await LoginAsync($"worker-{_workerNoPermUserId:N}@muhaasib.test", "Password123!");
        SetAuth(workerToken);
        var redacted = await _client.GetFromJsonAsync<StockAdjustmentsReportDto>(
            "/api/reports/stock-adjustments?from=2026-11-01&to=2026-11-30");
        redacted!.NetValueDelta.Should().Be(0m);
        redacted.ByMovementType.Should().OnlyContain(t => t.NetValueDelta == 0m);
        redacted.ByBranch.Should().OnlyContain(b => b.NetValueDelta == 0m);
        redacted.Entries.Should().OnlyContain(e => e.UnitCost == 0m && e.ValueDelta == 0m);
    }

    [Fact]
    public async Task ProfitAndLoss_ReconcilesWithLedgerExcludesNonPnlAndEnforcesPermissions()
    {
        var ownerToken = await LoginAsync($"owner-{_ownerUserId:N}@muhaasib.test", "Password123!");
        SetAuth(ownerToken);

        var pnl = await _client.GetFromJsonAsync<ProfitAndLossReportDto>(
            "/api/reports/profit-and-loss?from=2026-11-01&to=2026-11-30");
        var ledger = await _client.GetFromJsonAsync<CompleteBusinessLedgerDto>(
            "/api/reports/business-ledger?from=2026-11-01&to=2026-11-30");

        pnl.Should().NotBeNull();
        ledger.Should().NotBeNull();

        // Exact reconciliation with Complete Business Ledger
        pnl!.Summary.GrossSalesRevenue.Should().Be(ledger!.Reconciliation.GrossSalesRevenue); // 2700 + 2000 + 400 = 5100
        pnl.Summary.SalesReturns.Should().Be(ledger.Reconciliation.SalesReversals);           // 500 + 400 = 900
        pnl.Summary.NetSalesRevenue.Should().Be(ledger.Reconciliation.NetSalesRevenue);     // 4200
        pnl.Summary.PurchaseReturnsTotal.Should().Be(ledger.Reconciliation.SupplierReturnsTotal); // 600
        pnl.Summary.OperatingExpenses.Should().Be(ledger.Reconciliation.ExpensesTotal);     // 400 + 100 = 500

        // Discounts breakdown
        pnl.Summary.LineDiscounts.Should().Be(100m);
        pnl.Summary.RegularBillDiscounts.Should().Be(150m);
        pnl.Summary.SavingsBenefitDiscounts.Should().Be(50m);
        pnl.Summary.GrossSalesBeforeDiscounts.Should().Be(6000m);

        // COGS uses dated cost history for Flask on Sale 1 (650, NOT day3 999) + Cooker (1200) + Sale 2 Flasks (1200) + exSale (400) = 3450
        // Returned sellable COGS reverses ORIGINAL Sale 1 Flask cost (650, NOT destination movement cost 450) => NetCogs = 2800
        // Damaged return reverses ORIGINAL Sale 1 Cooker cost (1200, info only — NOT deducted from NetCogs)
        pnl.Summary.GrossCogs.Should().Be(3450m);
        pnl.Summary.ReturnedSellableCogs.Should().Be(650m);
        pnl.Summary.ReturnedDamagedValue.Should().Be(1200m);
        pnl.Summary.NetCogs.Should().Be(2800m);

        // Purchase return variance = 600 credit - 550 posted SupplierReturn movement cost (NOT item PurchasePrice 600) = +50
        pnl.Summary.PurchaseReturnVariance.Should().Be(50m);
        // GrossProfit = (5700 - 1500 = 4200) - 2800 + 50 = 1450; NetProfit = 1450 - 500 = 950
        pnl.Summary.GrossProfit.Should().Be(1450m);
        pnl.Summary.NetProfit.Should().Be(950m);
        pnl.UnassignedOperatingExpenses.Should().Be(100m);

        // Excluded non-P&L items surfaced for owner without affecting NetProfit
        pnl.ExcludedNonPnlItems.SavingsDeposits.Should().Be(1500m);
        pnl.ExcludedNonPnlItems.EmployeeAdvancesDisbursed.Should().Be(800m);
        pnl.ExcludedNonPnlItems.EmployeeAdvancesRepaid.Should().Be(200m);
        pnl.ExcludedNonPnlItems.InternalTransfers.Should().Be(1200m);
        pnl.ExcludedNonPnlItems.CustomerPaymentsReceived.Should().Be(4000m);

        // Worker without reports:profit:view + expenses:manage gets 403
        var workerToken = await LoginAsync($"worker-{_workerNoPermUserId:N}@muhaasib.test", "Password123!");
        SetAuth(workerToken);
        (await _client.GetAsync("/api/reports/profit-and-loss?from=2026-11-01&to=2026-11-30"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Non-owner manager with reports:profit:view + expenses:manage sees P&L, but advances remain hidden (0)
        var managerToken = await LoginAsync($"mgr-{_workerPnlUserId:N}@muhaasib.test", "Password123!");
        SetAuth(managerToken);
        var managerPnl = await _client.GetFromJsonAsync<ProfitAndLossReportDto>(
            "/api/reports/profit-and-loss?from=2026-11-01&to=2026-11-30");
        managerPnl!.Summary.NetProfit.Should().Be(950m);
        managerPnl.ExcludedNonPnlItems.EmployeeAdvancesDisbursed.Should().Be(0m);
        managerPnl.ExcludedNonPnlItems.EmployeeAdvancesRepaid.Should().Be(0m);
    }

    [Fact]
    public async Task AllFiveExports_ProduceValidCsvXlsxAndPdf()
    {
        var token = await LoginAsync($"owner-{_ownerUserId:N}@muhaasib.test", "Password123!");
        SetAuth(token);

        var endpoints = new[]
        {
            "/api/exports/date-range-sales?from=2026-11-01&to=2026-11-30",
            "/api/exports/discounts-returns?from=2026-11-01&to=2026-11-30",
            "/api/exports/supplier-outstanding?",
            "/api/exports/stock-adjustments?from=2026-11-01&to=2026-11-30",
            "/api/exports/profit-and-loss?from=2026-11-01&to=2026-11-30"
        };

        foreach (var ep in endpoints)
        {
            var sep = ep.EndsWith('?') ? string.Empty : "&";

            var csvResp = await _client.GetAsync($"{ep}{sep}format=csv");
            csvResp.StatusCode.Should().Be(HttpStatusCode.OK, ep);
            csvResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
            var csvBytes = await csvResp.Content.ReadAsByteArrayAsync();
            csvBytes.Length.Should().BeGreaterThan(20);
            csvBytes[..3].Should().Equal(0xEF, 0xBB, 0xBF);

            var xlsxResp = await _client.GetAsync($"{ep}{sep}format=xlsx");
            xlsxResp.StatusCode.Should().Be(HttpStatusCode.OK, ep);
            var xlsxBytes = await xlsxResp.Content.ReadAsByteArrayAsync();
            xlsxBytes[0].Should().Be((byte)'P');
            xlsxBytes[1].Should().Be((byte)'K');
            using (var ms = new MemoryStream(xlsxBytes))
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                zip.Entries.Should().Contain(e => e.FullName == "xl/workbook.xml");
            }

            var pdfResp = await _client.GetAsync($"{ep}{sep}format=pdf");
            pdfResp.StatusCode.Should().Be(HttpStatusCode.OK, ep);
            pdfResp.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
            var pdfBytes = await pdfResp.Content.ReadAsByteArrayAsync();
            Encoding.ASCII.GetString(pdfBytes, 0, 4).Should().Be("%PDF");
        }
    }

    private Task<string> LoginAsync(string email, string password)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        Guid userId;
        bool allBranches;
        Guid[] branches;
        string[] perms;

        if (email.StartsWith("owner-", StringComparison.Ordinal))
        {
            userId = _ownerUserId;
            allBranches = true;
            branches = new[] { _branchAId, _branchBId };
            perms = Array.Empty<string>();
        }
        else if (email.StartsWith("mgr-", StringComparison.Ordinal))
        {
            userId = _workerPnlUserId;
            allBranches = true;
            branches = new[] { _branchAId, _branchBId };
            perms = new[] { PermissionCatalog.ReportsProfitView, PermissionCatalog.ExpensesManage };
        }
        else
        {
            userId = _workerNoPermUserId;
            allBranches = false;
            branches = new[] { _branchAId };
            perms = Array.Empty<string>();
        }

        var (token, _) = jwt.IssueAccessToken(userId, _tenantId, allBranches, branches, perms, tokenVersion: 1, deviceId: "test-device");
        return Task.FromResult(token);
    }

    private void SetAuth(string token)
    {
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        _client.DefaultRequestHeaders.Remove(BranchContextMiddleware.HeaderName);
        _client.DefaultRequestHeaders.Add(BranchContextMiddleware.HeaderName, _branchAId.ToString());
    }

    private static TimeZoneInfo ResolveIst()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
    }
}
