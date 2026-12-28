using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Provisioning;

namespace Muhaasib.Seed;

public static class SeedDemoTenant
{
    public static async Task<SeedResult> SeedAsync(
        MuhaasibDbContext db,
        string tenantName = "Apex Kitchen Demo",
        string subdomain = "apex",
        bool force = false,
        CancellationToken ct = default,
        TimeProvider? timeProvider = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        // 1. Idempotency check: does tenant exist?
        var existing = await db.Tenants.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Name == tenantName || t.Subdomain == subdomain, ct);

        if (existing != null)
        {
            if (!force)
            {
                return new SeedResult
                {
                    Success = true,
                    Skipped = true,
                    Message = $"Tenant '{existing.Name}' ({existing.Subdomain}) already exists. Pass --force to wipe and re-seed.",
                    TenantId = existing.Id
                };
            }

            // Wipe existing tenant: delete imeis & purchases first to satisfy fk_purchases_supplier, then delete_tenant_data_for_restore
            await db.ExecuteRawSqlAsync("DELETE FROM public.inventory_imeis WHERE tenant_id = {0}", new object[] { existing.Id }, ct);
            await db.ExecuteRawSqlAsync("DELETE FROM public.purchases WHERE tenant_id = {0}", new object[] { existing.Id }, ct);
            await db.ExecuteRawSqlAsync("DELETE FROM public.purchase_invoices WHERE tenant_id = {0}", new object[] { existing.Id }, ct);
            await db.ExecuteRawSqlAsync("DELETE FROM public.invoice_sequences WHERE tenant_id = {0}", new object[] { existing.Id }, ct);
            await db.ExecuteRawSqlAsync("SELECT public.delete_tenant_data_for_restore({0})", new object[] { existing.Id }, ct);
            await db.ExecuteRawSqlAsync("DELETE FROM public.tenants WHERE id = {0}", new object[] { existing.Id }, ct);
        }

        // 2. Provision Tenant, Branch B01, Roles, Owner via ProvisioningService (P-1206)
        var provService = new ProvisioningService(db);
        var provResult = await provService.ProvisionAsync(new ProvisionRequest(
            Name: tenantName,
            Subdomain: subdomain,
            OwnerEmail: "owner@apex.example",
            OwnerName: "Owner User",
            BranchCode: "B01",
            BranchName: "Main Branch",
            Gstin: "27AAAAA0000A1Z5",
            Timezone: "Asia/Kolkata",
            OwnerPassword: "Demo@12345"
        ), ct);

        if (!provResult.Success)
        {
            throw new InvalidOperationException($"Provisioning failed: {provResult.Error}");
        }

        var tenantId = provResult.TenantId;
        var branchB01Id = provResult.BranchId;
        var ownerUserId = provResult.OwnerUserId;

        // 3. Create Branch B02 ("Mall Branch" - Shop) and GD1 ("Central Godown" - Godown)
        var shopType = await db.LocationTypes.IgnoreQueryFilters()
            .FirstAsync(lt => lt.TenantId == tenantId && lt.Code == LocationTypeCodes.Shop, ct);
        var godownType = await db.LocationTypes.IgnoreQueryFilters()
            .FirstAsync(lt => lt.TenantId == tenantId && lt.Code == LocationTypeCodes.Godown, ct);

        var branchB02 = Branch.Create(
            tenantId, "B02", "Mall Branch",
            locationType: LocationTypeCodes.Shop,
            maintainsCashBalance: shopType.MaintainsCashBalance,
            holdsInventory: shopType.HoldsInventory,
            locationTypeId: shopType.Id);
        branchB02.UpdateProfile("Mall Branch", "Phoenix Mall, Lower Parel, Mumbai", "022-98765432", "mall@apex.example", "27AAAAA0000A1Z5");
        await db.Branches.AddAsync(branchB02, ct);

        var branchGd1 = Branch.Create(
            tenantId, "GD1", "Central Godown",
            locationType: LocationTypeCodes.Godown,
            maintainsCashBalance: godownType.MaintainsCashBalance,
            holdsInventory: godownType.HoldsInventory,
            locationTypeId: godownType.Id);
        branchGd1.UpdateProfile("Central Godown", "Bhiwandi Logistics Park, Mumbai", "022-44556677", "godown@apex.example", null);
        await db.Branches.AddAsync(branchGd1, ct);

        await db.SaveChangesAsync(ct);
        var branchB02Id = branchB02.Id;
        var branchGd1Id = branchGd1.Id;

        // 4. Create Co-Owner and cross-shop Worker accounts with known password "Demo@12345"
        var roles = await db.Roles.IgnoreQueryFilters().Where(r => r.TenantId == tenantId).ToDictionaryAsync(r => r.Name, StringComparer.OrdinalIgnoreCase, ct);
        var ownerRole = roles[StandardRoles.Owner];
        var workerRole = roles[StandardRoles.Worker];

        var hasher = new Argon2PasswordHasher();
        var demoPasswordHash = hasher.Hash("Demo@12345");

        var coOwnerUser = User.Create(tenantId, "coowner@apex.example", demoPasswordHash, "Co-Owner User");
        await db.Users.AddAsync(coOwnerUser, ct);

        var workerUser = User.Create(tenantId, "worker@apex.example", demoPasswordHash, "Shop Worker");
        await db.Users.AddAsync(workerUser, ct);

        await db.SaveChangesAsync(ct);

        // Assign default active shop for quick branch context startup
        await db.UserBranches.AddAsync(UserBranch.Create(coOwnerUser.Id, branchB01Id, isDefault: true), ct);
        await db.UserBranches.AddAsync(UserBranch.Create(workerUser.Id, branchB01Id, isDefault: true), ct);
        await db.SaveChangesAsync(ct);

        // Assign tenant-wide Owner & Worker roles (cross-shop access per req §4.3)
        await db.ExecuteRawSqlAsync(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            new object[] { coOwnerUser.Id, ownerRole.Id }, ct);
        await db.ExecuteRawSqlAsync(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
            new object[] { workerUser.Id, workerRole.Id }, ct);

        // 5. Catalog Products (Kitchenware & Appliances)
        var products = new List<Product>();

        // 5.1 Pressure Cookers (5 items)
        var cookers = new List<Product>
        {
            Product.Create(tenantId, "Prestige Deluxe Alpha 5L Pressure Cooker", "Pressure Cooker", 3490m, 2600m, 18m, "76151011"),
            Product.Create(tenantId, "Hawkins Futura 3L Hard Anodised Cooker", "Pressure Cooker", 2850m, 2150m, 18m, "76151011"),
            Product.Create(tenantId, "Butterfly Curve 5L Stainless Steel Cooker", "Pressure Cooker", 3199m, 2400m, 18m, "73239390"),
            Product.Create(tenantId, "Pigeon Favourite 3L Aluminium Cooker", "Pressure Cooker", 1499m, 1050m, 18m, "76151011"),
            Product.Create(tenantId, "Stahl Artisanal Triply 4L Cooker", "Pressure Cooker", 4250m, 3200m, 18m, "73239390")
        };
        products.AddRange(cookers);

        // 5.2 Mixer Grinders (5 items)
        var grinders = new List<Product>
        {
            Product.Create(tenantId, "Preethi Zodiac MG-218 750W Mixer Grinder", "Mixer Grinder", 8490m, 6600m, 18m, "85094010"),
            Product.Create(tenantId, "Bajaj Rex 500W 3-Jar Mixer Grinder", "Mixer Grinder", 2999m, 2200m, 18m, "85094010"),
            Product.Create(tenantId, "Philips HL7756/00 750W Mixer Grinder", "Mixer Grinder", 4490m, 3400m, 18m, "85094010"),
            Product.Create(tenantId, "Sujata Dynamix DX 900W Mixer Grinder", "Mixer Grinder", 6299m, 4900m, 18m, "85094010"),
            Product.Create(tenantId, "Prestige Iris Eco 750W 4-Jar Grinder", "Mixer Grinder", 3799m, 2850m, 18m, "85094010")
        };
        products.AddRange(grinders);

        // 5.3 Cookware, Dinner Sets & Kitchen Accessories (10 items)
        var cookwareAndAccessories = new List<Product>
        {
            Product.Create(tenantId, "Hawkins Futura Non-Stick Tawa 28cm", "Cookware", 1150m, 820m, 12m, "76151021"),
            Product.Create(tenantId, "Milton Duo Deluxe 1000ml Thermosteel Flask", "Kitchen Accessories", 999m, 680m, 18m, "96170011"),
            Product.Create(tenantId, "La Opala Diva Classique 27-Pc Dinner Set", "Dinner Set", 3299m, 2300m, 12m, "70134900"),
            Product.Create(tenantId, "Borosil Classic 3-Pc Glass Mixing Bowls", "Kitchen Accessories", 799m, 520m, 18m, "70134900"),
            Product.Create(tenantId, "Prestige Triply Cast Iron Kadhai 26cm", "Cookware", 2499m, 1800m, 12m, "73239390"),
            Product.Create(tenantId, "Cello Opalware Dazzle 18-Pc Tea Set", "Dinner Set", 1699m, 1150m, 12m, "70134900"),
            Product.Create(tenantId, "Meyer Select Stainless Steel Frypan 24cm", "Cookware", 2199m, 1550m, 12m, "73239390"),
            Product.Create(tenantId, "Wonderchef Nutri-Blend Gasket & Jar Kit", "Kitchen Accessories", 549m, 290m, 18m, "85099000"),
            Product.Create(tenantId, "Pigeon Cast Iron Dosa Tawa 30cm", "Cookware", 1299m, 890m, 12m, "73239390"),
            Product.Create(tenantId, "Vinod Platinum Triply Saucepan 18cm", "Cookware", 1899m, 1320m, 12m, "73239390")
        };
        products.AddRange(cookwareAndAccessories);

        await db.Products.AddRangeAsync(products, ct);
        await db.SaveChangesAsync(ct);

        // 6. Suppliers (3 items)
        var s1 = Supplier.Create(tenantId, "TTK Prestige Regional Distributors", "9820011111", "Crawford Market, Mumbai", "Pressure Cookers & Cookware", "Authorized kitchenware distributor");
        var s2 = Supplier.Create(tenantId, "Bharat Small Appliances Wholesale", "9820022222", "Lohar Chawl, Mumbai", "Mixer Grinders & Appliances", "Wholesale appliance partner");
        var s3 = Supplier.Create(tenantId, "Borosil & Opalware Crockery Hub", "9820033333", "Abdul Rehman Street, Mumbai", "Dinner Sets & Kitchen Accessories", "Glassware and crockery supplier");

        await db.Suppliers.AddRangeAsync(new[] { s1, s2, s3 }, ct);
        await db.SaveChangesAsync(ct);

        // Supplier Transactions & Ledgers
        var txnDate1 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-20));
        var txnDate2 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10));

        // Supplier 1: Bill 500,000, Payment 300,000 -> 200,000 payable
        var s1Bill = SupplierTransaction.Create(tenantId, s1.Id, branchB01Id, SupplierTransactionType.Bill, 500000m, null, "BILL-PR-001", txnDate1, "Initial cookware shipment", ownerUserId);
        var s1BillLedger = SupplierLedgerEntry.CreateCredit(tenantId, s1.Id, branchB01Id, "Bill", 500000m, txnDate1, "BILL-PR-001");
        var s1Pay = SupplierTransaction.Create(tenantId, s1.Id, branchB01Id, SupplierTransactionType.Payment, 300000m, SupplierPaymentMode.BankTransfer, "PAY-PR-001", txnDate2, "Partial payment", ownerUserId);
        var s1PayLedger = SupplierLedgerEntry.CreateDebit(tenantId, s1.Id, branchB01Id, "Payment", 300000m, txnDate2, "PAY-PR-001");

        // Supplier 2: Bill 300,000, Payment 200,000 -> 100,000 payable
        var s2Bill = SupplierTransaction.Create(tenantId, s2.Id, branchB01Id, SupplierTransactionType.Bill, 300000m, null, "BILL-BA-001", txnDate1, "Mixer grinders lot", ownerUserId);
        var s2BillLedger = SupplierLedgerEntry.CreateCredit(tenantId, s2.Id, branchB01Id, "Bill", 300000m, txnDate1, "BILL-BA-001");
        var s2Pay = SupplierTransaction.Create(tenantId, s2.Id, branchB01Id, SupplierTransactionType.Payment, 200000m, SupplierPaymentMode.BankTransfer, "PAY-BA-001", txnDate2, "Settlement", ownerUserId);
        var s2PayLedger = SupplierLedgerEntry.CreateDebit(tenantId, s2.Id, branchB01Id, "Payment", 200000m, txnDate2, "PAY-BA-001");

        // Supplier 3: Bill 100,000 -> 100,000 payable
        var s3Bill = SupplierTransaction.Create(tenantId, s3.Id, branchB01Id, SupplierTransactionType.Bill, 100000m, null, "BILL-BO-001", txnDate1, "Crockery & flasks batch", ownerUserId);
        var s3BillLedger = SupplierLedgerEntry.CreateCredit(tenantId, s3.Id, branchB01Id, "Bill", 100000m, txnDate1, "BILL-BO-001");

        await db.SupplierTransactions.AddRangeAsync(new[] { s1Bill, s1Pay, s2Bill, s2Pay, s3Bill }, ct);
        await db.SupplierLedgerEntries.AddRangeAsync(new[] { s1BillLedger, s1PayLedger, s2BillLedger, s2PayLedger, s3BillLedger }, ct);

        // Supplier Return: Return to Supplier 1
        var sReturn = SupplierReturn.Create(
            tenantId, branchB01Id, "RET-B01-001", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            s1.Id, s1.Phone, s1.Address, SettlementType.PendingCredit, "Defective pressure valve", "Returned 1 unit", ownerUserId);
        var sReturnItem = SupplierReturnItem.Create(tenantId, sReturn.Id, cookers[0].Id, cookers[0].Name, 1, 2600m, 2600m);
        sReturn.AddItem(sReturnItem);

        await db.SupplierReturns.AddAsync(sReturn, ct);
        await db.SupplierReturnItems.AddAsync(sReturnItem, ct);
        await db.SaveChangesAsync(ct);

        // 7. Stock: BranchInventory rows at B01, B02, and GD1 for every product (20 products)
        var physicalProducts = cookers.Concat(grinders).Concat(cookwareAndAccessories).ToList();
        var branchList = new[]
        {
            (Id: branchB01Id, Code: "B01"),
            (Id: branchB02Id, Code: "B02"),
            (Id: branchGd1Id, Code: "GD1")
        };
        var branchInventories = new List<BranchInventory>();
        var totalImeis = new List<InventoryImei>();
        var totalPurchaseInvoices = new List<PurchaseInvoice>();

        for (int bIdx = 0; bIdx < branchList.Length; bIdx++)
        {
            var branchId = branchList[bIdx].Id;
            var branchCode = branchList[bIdx].Code;

            for (int pIdx = 0; pIdx < physicalProducts.Count; pIdx++)
            {
                var prod = physicalProducts[pIdx];
                var inv = BranchInventory.Create(tenantId, branchId, prod.Id);

                // Requirements:
                // - At least one item deliberately at/below low-stock threshold (pIdx == 0 at B01: stock 2, threshold 5)
                // - At least one item at exactly zero (pIdx == 1 at B02: stock 0, threshold 3)
                // - Rest have positive stock (10, 15, or 20)
                int stockQty;
                int threshold = 3;

                if (bIdx == 0 && pIdx == 2)
                {
                    stockQty = 2;
                    threshold = 5;
                }
                else if (bIdx == 1 && pIdx == 1)
                {
                    stockQty = 0;
                    threshold = 3;
                }
                else
                {
                    stockQty = 10 + (pIdx % 3) * 5;
                }

                if (stockQty > 0)
                {
                    inv.IncreaseStock(stockQty, prod.PurchasePrice);
                }
                inv.SetLowStockThreshold(threshold);
                branchInventories.Add(inv);

                // For serialized cookware & appliances (first 10 items), create Purchase and at least 3 InStock serials per branch
                if (pIdx < 10)
                {
                    var supplierId = pIdx < 5 ? s1.Id : s2.Id;
                    var supplierName = pIdx < 5 ? s1.Name : s2.Name;
                    var purchaseQty = Math.Max(stockQty, 3);
                    var purchaseDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-15));

                    var invoice = PurchaseInvoice.Create(
                        tenantId: tenantId,
                        branchId: branchId,
                        purchaseDate: purchaseDate,
                        createdBy: ownerUserId,
                        lineSpecs: new[]
                        {
                            new PurchaseInvoiceLineSpec(
                                ProductId: prod.Id,
                                ProductVariantId: null,
                                Qty: purchaseQty,
                                PurchaseRate: prod.PurchasePrice,
                                HsnCode: prod.HsnCode,
                                GstRate: 0m,
                                IsTaxCreditable: true)
                        },
                        supplierId: supplierId,
                        supplierName: supplierName,
                        supplierPhone: "9820011111",
                        supplierAddress: "Mumbai",
                        supplierInvoiceNo: $"INV-SUP-{branchCode}-{pIdx:D2}",
                        mirrorSingleLinePaymentTerms: true);
                    var purchase = invoice.Lines[0];
                    totalPurchaseInvoices.Add(invoice);

                    // Create at least 3 InStock IMEIs
                    for (int k = 1; k <= purchaseQty; k++)
                    {
                        var imeiString = $"35{bIdx + 1}{pIdx:D2}{k:D2}{RandomNumberGenerator.GetInt32(1000000, 9999999)}";
                        var imei = InventoryImei.Create(
                            tenantId, branchId, prod.Id, purchase.Id, imeiString,
                            purchaseDate, prod.PurchasePrice);
                        totalImeis.Add(imei);
                    }
                }
            }
        }

        await db.BranchInventories.AddRangeAsync(branchInventories, ct);
        await db.PurchaseInvoices.AddRangeAsync(totalPurchaseInvoices, ct);
        await db.InventoryImeis.AddRangeAsync(totalImeis, ct);
        await db.SaveChangesAsync(ct);

        // 8. Customers (At least 5)
        var customers = new List<Customer>
        {
            Customer.Create(tenantId, "Rahul Dravid", "9845012345", "29ABCDE1234F1Z5"),
            Customer.Create(tenantId, "Sachin Tendulkar", "9820054321", null),
            Customer.Create(tenantId, "VVS Laxman", "9849011223", null),
            Customer.Create(tenantId, "Sourav Ganguly", "9830099887", null),
            Customer.Create(tenantId, "Anonymized Target", "9900011122", null)
        };

        // Customer 3: Credit limit set
        customers[2].SetCreditLimit(50000m);

        // Customer 5: Anonymized
        customers[4].Anonymize();

        await db.Customers.AddRangeAsync(customers, ct);
        await db.SaveChangesAsync(ct);

        // 9. Sales History
        // 9.1 Daily TaxInvoices spanning last 7 days (to populate revenue chart)
        var sales = new List<Sale>();
        var saleItems = new List<SaleItem>();

        for (int dayOffset = -6; dayOffset <= 0; dayOffset++)
        {
            var saleDate = DateTimeOffset.UtcNow.AddDays(dayOffset);
            var invNum = $"B01/26-27/0000{Math.Abs(dayOffset) + 1:D2}";
            var customer = customers[Math.Abs(dayOffset) % customers.Count];
            var itemProduct = cookwareAndAccessories[Math.Abs(dayOffset) % cookwareAndAccessories.Count];
            var taxDivisor = 1m + itemProduct.GstRate / 100m;
            var taxable = Math.Round(itemProduct.SellPrice / taxDivisor, 2);
            var totalGst = itemProduct.SellPrice - taxable;
            var gstHalves = Math.Round(totalGst / 2m, 2);

            var sale = Sale.CreateTaxInvoice(
                tenantId, branchB01Id, invNum, saleDate, customer.Id, customer.Name, customer.Gstin,
                taxable, gstHalves, totalGst - gstHalves, itemProduct.SellPrice, 0m, itemProduct.SellPrice,
                PaymentMode.UPI, null, "Daily Sale", ownerUserId);

            var item = SaleItem.Create(
                tenantId, sale.Id, itemProduct.Id, itemProduct.Name, itemProduct.Category ?? string.Empty, 1, itemProduct.SellPrice,
                itemProduct.PurchasePrice, itemProduct.HsnCode, false, taxable, gstHalves, totalGst - gstHalves, null);

            sale.AddItem(item);
            sales.Add(sale);
            saleItems.Add(item);
        }

        // 9.2 Estimate
        var estimate = Sale.CreateEstimate(
            tenantId, branchB01Id, "B01/E/26-27/000001", DateTimeOffset.UtcNow.AddDays(-2),
            customers[0].Id, customers[0].Name, customers[0].Gstin,
            2957.63m, 266.19m, 266.18m, 3490m, 0m, 0m,
            null, null, "Prestige Cooker Quote", ownerUserId);
        var estItem = SaleItem.Create(
            tenantId, estimate.Id, cookers[0].Id, cookers[0].Name, cookers[0].Category ?? string.Empty, 1, 3490m,
            cookers[0].PurchasePrice, cookers[0].HsnCode, false, 2957.63m, 266.19m, 266.18m, null);
        estimate.AddItem(estItem);
        sales.Add(estimate);
        saleItems.Add(estItem);

        // 9.3 Credit Sale with Customer Laxman & subsequent partial payment
        var laxman = customers[2];
        var creditSale = Sale.CreateTaxInvoice(
            tenantId, branchB01Id, "B01/26-27/000040", DateTimeOffset.UtcNow.AddDays(-4),
            laxman.Id, laxman.Name, laxman.Gstin,
            7194.92m, 647.54m, 647.54m, 8490m, 0m, 2000m,
            PaymentMode.Cash, null, "Credit Sale - Partial Paid", ownerUserId);
        var creditItem = SaleItem.Create(
            tenantId, creditSale.Id, grinders[0].Id, grinders[0].Name, grinders[0].Category ?? string.Empty, 1, 8490m,
            grinders[0].PurchasePrice, grinders[0].HsnCode, false, 7194.92m, 647.54m, 647.54m, null);
        creditSale.AddItem(creditItem);
        sales.Add(creditSale);
        saleItems.Add(creditItem);

        // Debit ledger entry for credit balance: 6,490 balance due
        var creditLedgerEntry = CustomerLedgerEntry.CreateDebit(
            tenantId, laxman.Id, creditSale.Id, CustomerLedgerEntryType.Invoice, 6490m, branchB01Id,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-4)), creditSale.InvoiceNumber);
        await db.CustomerLedgerEntries.AddAsync(creditLedgerEntry, ct);

        // Partial subsequent payment (1,500 paid 2 days later, leaving balance 4,990)
        var custPayment = CustomerPayment.Create(
            tenantId, creditSale.Id, 1500m, PaymentMode.UPI, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), ownerUserId);
        await db.CustomerPayments.AddAsync(custPayment, ct);
        creditSale.ApplyPayment(1500m);

        var custPayLedger = CustomerLedgerEntry.CreateCredit(
            tenantId, laxman.Id, creditSale.Id, "Payment", 1500m, branchB01Id,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), "RCPT-001");
        await db.CustomerLedgerEntries.AddAsync(custPayLedger, ct);

        // 9.4 Voided Sale
        var voidSale = Sale.CreateTaxInvoice(
            tenantId, branchB01Id, "B01/26-27/000050", DateTimeOffset.UtcNow.AddDays(-3),
            customers[1].Id, customers[1].Name, null,
            974.58m, 87.71m, 87.71m, 1150m, 0m, 1150m,
            PaymentMode.Cash, null, "Voided Sale Test", ownerUserId);
        var voidItem = SaleItem.Create(
            tenantId, voidSale.Id, cookwareAndAccessories[0].Id, cookwareAndAccessories[0].Name, cookwareAndAccessories[0].Category ?? string.Empty, 1, 1150m,
            cookwareAndAccessories[0].PurchasePrice, cookwareAndAccessories[0].HsnCode, false, 974.58m, 87.71m, 87.71m, null);
        voidSale.AddItem(voidItem);
        voidSale.MarkVoided();
        sales.Add(voidSale);
        saleItems.Add(voidItem);

        // 9.5 Refunded Sale
        var refundSale = Sale.CreateTaxInvoice(
            tenantId, branchB01Id, "B01/26-27/000051", DateTimeOffset.UtcNow.AddDays(-2),
            customers[3].Id, customers[3].Name, null,
            846.61m, 76.20m, 76.19m, 999m, 0m, 999m,
            PaymentMode.Card, null, "Refunded Sale Test", ownerUserId);
        var refundItem = SaleItem.Create(
            tenantId, refundSale.Id, cookwareAndAccessories[1].Id, cookwareAndAccessories[1].Name, cookwareAndAccessories[1].Category ?? string.Empty, 1, 999m,
            cookwareAndAccessories[1].PurchasePrice, cookwareAndAccessories[1].HsnCode, false, 846.61m, 76.20m, 76.19m, null);
        refundSale.AddItem(refundItem);
        refundSale.MarkRefunded();
        sales.Add(refundSale);
        saleItems.Add(refundItem);

        // 9.6 Card Payment Appliance Sale
        var cardSale = Sale.CreateTaxInvoice(
            tenantId, branchB01Id, "B01/26-27/000060", DateTimeOffset.UtcNow.AddDays(-1),
            customers[0].Id, customers[0].Name, customers[0].Gstin,
            5338.14m, 480.43m, 480.43m, 6299m, 0m, 6299m,
            PaymentMode.Card, null,
            "Card Payment - Sujata Mixer Grinder", ownerUserId);
        var cardItem = SaleItem.Create(
            tenantId, cardSale.Id, grinders[3].Id, grinders[3].Name, grinders[3].Category ?? string.Empty, 1, 6299m,
            grinders[3].PurchasePrice, grinders[3].HsnCode, false, 5338.14m, 480.43m, 480.43m, null);
        cardSale.AddItem(cardItem);
        sales.Add(cardSale);
        saleItems.Add(cardItem);

        await db.Sales.AddRangeAsync(sales, ct);
        await db.SaleItems.AddRangeAsync(saleItems, ct);
        await db.SaveChangesAsync(ct);

        // Initialize invoice sequences matching seeded sales
        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(DateOnly.FromDateTime(DateTime.UtcNow));
        var seqTax = InvoiceSequence.Create(tenantId, branchB01Id, $"FY{fyLabel}", 70);
        var seqEst = InvoiceSequence.Create(tenantId, branchB01Id, $"EST-FY{fyLabel}", 1);
        await db.InvoiceSequences.AddRangeAsync(new[] { seqTax, seqEst }, ct);
        await db.SaveChangesAsync(ct);

        // 10. Expenses
        var expenseCats = await db.ExpenseCategories.IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId)
            .ToDictionaryAsync(c => c.Name, StringComparer.OrdinalIgnoreCase, ct);
        if (!expenseCats.TryGetValue("Office", out var officeCat))
        {
            officeCat = ExpenseCategory.Create(tenantId, "Office");
            await db.ExpenseCategories.AddAsync(officeCat, ct);
            expenseCats["Office"] = officeCat;
            await db.SaveChangesAsync(ct);
        }

        var expenses = new List<Expense>
        {
            Expense.Create(tenantId, branchB01Id, "Store Rent - Main Branch", 45000m, "Rent", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-15)), "Monthly lease", ownerUserId, categoryId: expenseCats["Rent"].Id, paymentMode: ExpensePaymentMode.BankTransfer),
            Expense.Create(tenantId, branchB01Id, "Electricity Bill - Main Branch", 6500m, "Utilities", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-12)), "BESCOM power bill", ownerUserId, categoryId: expenseCats["Utilities"].Id, paymentMode: ExpensePaymentMode.UPI),
            Expense.Create(tenantId, branchB01Id, "Staff Tea & Coffee", 1800m, "Office", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)), "Pantry supplies", ownerUserId, categoryId: officeCat.Id, paymentMode: ExpensePaymentMode.Cash),
            Expense.Create(tenantId, branchB02Id, "Store Rent - Mall Branch", 60000m, "Rent", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-15)), "Mall lease", ownerUserId, categoryId: expenseCats["Rent"].Id, paymentMode: ExpensePaymentMode.BankTransfer),
            Expense.Create(tenantId, branchB02Id, "Fiber Broadband - Mall Branch", 2400m, "Utilities", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-8)), "Internet bill", ownerUserId, categoryId: expenseCats["Utilities"].Id, paymentMode: ExpensePaymentMode.UPI)
        };
        await db.Expenses.AddRangeAsync(expenses, ct);

        // 11. Liabilities & Payment
        var loan = Liability.Create(
            tenantId, "Working Capital Business Loan", LiabilityType.Loan,
            "HDFC Bank", 500000m, DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(12)), "3-year facility");
        await db.Liabilities.AddAsync(loan, ct);
        await db.SaveChangesAsync(ct);

        var loanPayment = LiabilityPayment.Create(
            tenantId, loan.Id, 50000m, "BankTransfer", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-7)), "Monthly principal installment");
        await db.LiabilityPayments.AddAsync(loanPayment, ct);

        // 12. Sample pending Owner ApprovalRequest from Worker for approval queue walkthroughs
        var pendingApproval = ApprovalRequest.Create(
            tenantId,
            branchB01Id,
            ApprovalOperationTypes.ExcessDiscount,
            "Sale",
            "DEMO-DISC-001",
            workerUser.Id,
            "seed-android-pos-1",
            clock.GetUtcNow().AddHours(-2),
            requestedValue: 850m,
            baselineValue: 500m,
            requestReason: "Festival bundle customer discount above worker limit");
        await db.ApprovalRequests.AddAsync(pendingApproval, ct);
        await db.SaveChangesAsync(ct);

        return new SeedResult
        {
            Success = true,
            Skipped = false,
            Message = "Demo tenant seeded successfully.",
            TenantId = tenantId,
            BranchB01Id = branchB01Id,
            BranchB02Id = branchB02Id,
            GodownGd1Id = branchGd1Id,
            ProductCount = products.Count,
            InventoryCount = branchInventories.Count,
            ImeiCount = totalImeis.Count,
            CustomerCount = customers.Count,
            SupplierCount = 3,
            SaleCount = sales.Count,
            ExpenseCount = expenses.Count,
            LiabilityCount = 1
        };
    }
}
