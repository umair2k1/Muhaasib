# Muhaasib — Requirements Completeness Audit

**Authoritative Baseline:** [`requirements.md`](../requirements.md) (Finalized Baseline, 11 December 2026)  
**Engineering Rules:** [`CODING_STANDARDS.md`](../CODING_STANDARDS.md) · [`AGENTS.md`](../AGENTS.md)  
**Gap Tracker & Dependency Graph:** GitHub Issue [`#1`](https://github.com/umair2k1/Muhaasib/issues/1) · [`tools/issue_graph.json`](../tools/issue_graph.json)  
**Audit Date:** 2026-12-15 (Phase 0 baseline after `#2` and `#37`; prior StoreOS Cloud audit archived at [`docs/archive/storeos-completeness-audit.md`](./archive/storeos-completeness-audit.md))

> [!IMPORTANT]
> **Status Summary:** Muhaasib is **under active Phase 0/Phase 1 transition** from the legacy StoreOS Cloud codebase. While core ASP.NET Core / PostgreSQL / RLS / Angular POS infrastructure is operational on `main`, **many Muhaasib-specific capabilities (Android offline client, savings scheme, *wasooli*, pooled WAC, zero-stock discrepancy workflow, cash accounts/daily close, device enrollment, hybrid key management, localization) are `partial` or `missing`.** No document in this repository certifies Muhaasib v1 as complete.

---

## 1. Status Legend & Latest Baseline Verification

| State | Meaning |
|---|---|
| **`implemented`** | Every requirement in the section/subsection is implemented across applicable layers and verified by automated tests on `main`. |
| **`partial`** | Foundational or inherited capabilities exist and are tested, while remaining Muhaasib-specific requirements are tracked in open sub-issues. |
| **`missing`** | Not yet implemented in the repository; tracked in open sub-issues (or deferred `later-phase` where explicitly marked). |

### Latest Full-Stack Verification Snapshot (`main` prior to `#3`)
Recorded in the [Issue #37 verification proof](https://github.com/umair2k1/Muhaasib/issues/37#issuecomment-7716712042) ([PR #44](https://github.com/umair2k1/Muhaasib/pull/44), commit `22c672c`, merged in `9b4fd8d` on 2026-12-14) via `python3 tools/muhaasib_dev.py verify 37`:
- **Guardrails & Layering:** `scan_forbidden_patterns` (0 violations), migration immutability (0 altered migrations), `Muhaasib.Application` -> `Muhaasib.Domain` only.
- **Backend & Tooling Suites (Release + PostgreSQL + MinIO):** `Muhaasib.Domain.Tests` (`279/279`), `Muhaasib.IntegrationTests` (`427/427`), `Muhaasib.ConcurrencyTests` (`8/8`), `pz-migrate.Tests` (`10/10`), `seed.Tests` (`2/2`).
- **Frontend & E2E:** OpenAPI/NSwag drift check (0 diff), `ng build --configuration production` (exit 0), Vitest (`198/198`), Playwright E2E ([`frontend/e2e/smoke.spec.ts`](../frontend/e2e/smoke.spec.ts), `12/12`).
- **Android (`android/`):** Directory does not exist yet (`#16`, `#17`, `#18` open).

---

## 2. Master Section Rollup (All 25 Sections of `requirements.md`)

Covers all 25 numbered requirements sections (`§1`–`§25`; `§26` is the terminology glossary). Detailed subsection rows for `§4`–`§24` appear in Section 3 below.

| Section | Title | Status | Tracking Issues | Primary Code & Test Evidence |
|---|---|:---:|---|---|
| **§1** | Purpose (private single-business, API-first, Android-first) | **`partial`** | `#16`, `#17`, `#18` | [`033_PinSingleBusiness.cs`](../backend/src/Muhaasib.Infrastructure/Migrations/20261211162932_033_PinSingleBusiness.cs) (`ux_tenants_single_business`), [`Program.cs`](../backend/src/Muhaasib.Api/Program.cs), `ProvisioningTests.SecondActiveBusiness_FailsWithExitCode2_AndCreatesNothing`; missing `android/` client |
| **§2** | Goals (11 core operational goals) | **`partial`** | `#4`–`#42` | Cloud backend/web cover Goals 1, 5–11 partially (`CustomerLedgerEntry`, `AuditWriter`, `ReportingDbContext`, `PermissionCatalog`, `CorrelationIdMiddleware`, `ExportTenantDataHandler`); Goals 2–4 (multi-device Android offline queue & sync) unbuilt |
| **§3** | Scope (`§3.1` In scope, `§3.2` Out of scope) | **`partial`** | `#2` (closed), `#37` (closed), `#4`–`#42` | Repairs removed ([`032_RemoveRepairs.cs`](../backend/src/Muhaasib.Infrastructure/Migrations/20261211161811_032_RemoveRepairs.cs), `#2`); PhoneZone/EMI/MarginScheme removed ([`034_RemovePhoneZoneLeftovers.cs`](../backend/src/Muhaasib.Infrastructure/Migrations/20261214222416_034_RemovePhoneZoneLeftovers.cs), `#37`); no SaaS signup ([`ProvisioningService.cs`](../tools/Muhaasib.Provisioning/ProvisioningService.cs)); `#35` deferred `later-phase` |
| **§4** | Business structure and users | **`partial`** | `#36`, `#13`, `#16`, `#29` | [`Branch.cs`](../backend/src/Muhaasib.Domain/Tenancy/Branch.cs), [`PermissionCatalog.cs`](../backend/src/Muhaasib.Domain/Identity/PermissionCatalog.cs), [`BranchContextMiddleware.cs`](../backend/src/Muhaasib.Api/Middleware/BranchContextMiddleware.cs), `RlsBranchScopedPolicyTests`; missing `LocationType`, cross-shop worker access, shared `ApprovalRequest` (`#36`) |
| **§5** | Product and inventory management | **`partial`** | `#37` (closed), `#4`, `#5`, `#6`, `#19`, `#20`, `#21`, `#24`, `#25` | [`Product.cs`](../backend/src/Muhaasib.Domain/Catalog/Product.cs), [`BranchInventory.cs`](../backend/src/Muhaasib.Domain/Inventory/BranchInventory.cs), [`InventoryTransfer.cs`](../backend/src/Muhaasib.Domain/Inventory/InventoryTransfer.cs), [`ValuationCalculator.cs`](../backend/src/Muhaasib.Domain/Inventory/ValuationCalculator.cs), `ProductTests`, `BranchTransferTests`; missing variants/attributes, MSP, barcodes, pooled WAC, partial transfer receipt, zero-stock discrepancy |
| **§6** | Sales, billing and payments | **`partial`** | `#37` (closed), `#7`, `#18`, `#24`, `#38`, `#41` | [`Sale.cs`](../backend/src/Muhaasib.Domain/Sales/Sale.cs), [`PaymentMode.cs`](../backend/src/Muhaasib.Domain/Sales/PaymentMode.cs), [`TaxEngine.cs`](../backend/src/Muhaasib.Domain/Tax/TaxEngine.cs), [`DiscountEngine.cs`](../backend/src/Muhaasib.Domain/Tax/DiscountEngine.cs), [`CheckoutHandler.cs`](../backend/src/Muhaasib.Application/Sales/Checkout/CheckoutHandler.cs), `CheckoutHandlerTests`, `EndToEndCheckoutConcurrencyTests` |
| **§7** | Customer management and ledger | **`partial`** | `#8`, `#22`, `#23`, `#39` | [`Customer.cs`](../backend/src/Muhaasib.Domain/Customers/Customer.cs), [`CustomerLedgerService.cs`](../backend/src/Muhaasib.Infrastructure/Customers/CustomerLedgerService.cs), [`CreditLimitChecker.cs`](../backend/src/Muhaasib.Application/Sales/Checkout/CreditLimitChecker.cs), `CustomerAndLedgerTests`, `RecordPaymentTests`, `GetCreditBalanceTests` |
| **§8** | Customer savings scheme | **`missing`** | `#9` | No savings entity, liability ledger, 5% non-stackable rule, gifts, or withdrawal/transfer approval in backend or frontend |
| **§9** | Suppliers and purchases | **`partial`** | `#4`, `#26`, `#27`, `#35`, `#40`, `#42` | [`Supplier.cs`](../backend/src/Muhaasib.Domain/Suppliers/Supplier.cs), [`Purchase.cs`](../backend/src/Muhaasib.Domain/Purchasing/Purchase.cs), [`SupplierReturn.cs`](../backend/src/Muhaasib.Domain/Suppliers/SupplierReturn.cs), `SuppliersCrudTests`, `StockInTests`, `SupplierTransactionsTests`, `CreateSupplierReturnTests`; supplier transaction list omits return credits (`#40`) |
| **§10** | Collection management (wasooli) | **`missing`** | `#10` | No collection assignments, worker cash-in-hand ledger, or deposit verification workflow |
| **§11** | Expenses and employee advances | **`partial`** | `#11`, `#26`, `#27`, `#40` | [`Expense.cs`](../backend/src/Muhaasib.Domain/FinanceOps/Expense.cs), [`Liability.cs`](../backend/src/Muhaasib.Domain/FinanceOps/Liability.cs), `ExpensesTests`, `LiabilitiesTests`; missing expense thresholds, receipt attachments, and employee advances/loans |
| **§12** | Cash, financial accounts and reconciliation | **`partial`** | `#12`, `#41` | Append-only DB revocations ([`post-migrate.sql`](../deploy/db/post-migrate.sql)), [`TransactionBehavior.cs`](../backend/src/Muhaasib.Infrastructure/Persistence/TransactionBehavior.cs), [`IdempotencyBehavior.cs`](../backend/src/Muhaasib.Application/Behaviors/IdempotencyBehavior.cs), `TransactionBehaviorTests`; missing Shop/Worker/Bank/UPI/Card accounts, internal transfers, daily open/close (`#12`) |
| **§13** | Opening balances and migration | **`partial`** | `#15` | [`DesktopMigrationService.cs`](../tools/pz-migrate/DesktopMigrationService.cs), `DryRunImportTests`, `CommittingImportTests`; missing guided Muhaasib opening-balance wizard & CSV/Excel import (`#15`) |
| **§14** | Reports and dashboards | **`partial`** | `#28`, `#42`, `#4`, `#6`, `#7`, `#9`–`#12`, `#23`, `#25` | [`ReportsController.cs`](../backend/src/Muhaasib.Api/Controllers/ReportsController.cs), [`ExportsController.cs`](../backend/src/Muhaasib.Api/Controllers/ExportsController.cs), [`ReportPdfRenderer.cs`](../backend/src/Muhaasib.Infrastructure/Printing/ReportPdfRenderer.cs), `DashboardTests`, `DailySalesReportTests`, `BranchComparisonTests`, `Gstr1ExportTests`, `InventoryExportTests` |
| **§15** | User interface and localization | **`partial`** | `#14`, `#16`, `#18`, `#38` | Angular 21 web UI ([`app.routes.ts`](../frontend/src/app/app.routes.ts)), [`InvoicePdfRenderer.cs`](../backend/src/Muhaasib.Infrastructure/Printing/InvoicePdfRenderer.cs), `smoke.spec.ts`; missing Android Compose UI, HI/Hinglish/UR locales, BT/Wi-Fi printing, WhatsApp share |
| **§16** | Architecture and technology stack | **`partial`** | `#16`, `#17`, `#27`, `#29` | ASP.NET Core 10 + PostgreSQL RLS + OpenAPI/NSwag ([`generate-client.sh`](../backend/src/Muhaasib.Api/generate-client.sh)) + MinIO S3 + Hangfire + Angular 21; missing Android Kotlin/Room/WorkManager & SSE/WebSockets (`#16`, `#29`) |
| **§17** | Cloud-first operation, offline queue & sync | **`missing`** | `#16`, `#17`, `#18`, `#41` | Backend has `IdempotencyBehavior` & `SerializationRetryBehavior`, but Android Room outbox, 6-state sync engine, offline printing/numbering, `PENDING_VERIFICATION` clearing, duplicate conflict resolution, and queue limits are unbuilt |
| **§18** | Security, encryption and device management | **`partial`** | `#13`, `#30`, `#41` | [`Argon2PasswordHasher.cs`](../backend/src/Muhaasib.Infrastructure/Identity/Argon2PasswordHasher.cs), [`JwtTokenService.cs`](../backend/src/Muhaasib.Infrastructure/Identity/JwtTokenService.cs), [`RefreshTokenService.cs`](../backend/src/Muhaasib.Infrastructure/Identity/RefreshTokenService.cs), [`TokenVersionBehavior.cs`](../backend/src/Muhaasib.Application/Behaviors/TokenVersionBehavior.cs), [`RlsCoverageTests.cs`](../backend/tests/Muhaasib.IntegrationTests/Schema/RlsCoverageTests.cs); login/logout/refresh lack `IAuditWriter` session events (`#41`), missing device enrollment/revocation (`#13`) and hybrid key lifecycle (`#30`) |
| **§19** | Backups, exports and restoration | **`partial`** | `#27`, `#32` | [`ExportTenantDataHandler.cs`](../backend/src/Muhaasib.Application/Platform/BackupExport/ExportTenantDataHandler.cs), [`ImportTenantDataHandler.cs`](../backend/src/Muhaasib.Application/Platform/BackupImport/ImportTenantDataHandler.cs), [`.github/workflows/restore-drill.yml`](../.github/workflows/restore-drill.yml), `RestoreDrillReconciliationTests`; missing scheduled encrypted backups, owner-device distribution, archive retention |
| **§20** | Logging, diagnostics and observability | **`partial`** | `#33`, `#41` | [`CorrelationIdMiddleware.cs`](../backend/src/Muhaasib.Api/Middleware/CorrelationIdMiddleware.cs), [`ExceptionHandlingMiddleware.cs`](../backend/src/Muhaasib.Api/Middleware/ExceptionHandlingMiddleware.cs), [`ErrorCatalog.cs`](../backend/src/Muhaasib.Api/Middleware/ErrorCatalog.cs), [`AuditWriter.cs`](../backend/src/Muhaasib.Infrastructure/Platform/AuditWriter.cs), `CorrelationIdTests`, `ReconciliationCorrelationTests`; missing JSON logs, `OperationId`/`DeviceId` fields, offline error upload, diagnostics UI |
| **§21** | Optional invoice OCR/AI module (later phase) | **`missing`** | `#35` (`later-phase`) | Intentionally deferred to later phase; no OCR/AI runtime or confirmation screen exists |
| **§22** | Non-functional requirements | **`partial`** | `#4`, `#16`, `#17`, `#34`, `#41` | OpenAPI drift checks, migration immutability, banned symbols (`BannedSymbols.txt`, `BannedTimeSymbols.txt`), and CI pass; weighted-average costing tests (`#4`), sync idempotency end-to-end tests (`#17`, `#41`), scale load tests (`#34`), and Android offline responsiveness (`#16`) missing |
| **§23** | Core business invariants (1–23) | **`partial`** | `#4`–`#18`, `#21`, `#22`, `#25`, `#26`, `#36`, `#41` | Core backend immutability, idempotency, RLS, and non-negative stock DB constraint hold; invariants for pooled WAC, zero-stock discrepancies, savings, cash transfers, device attribution, and Android outbox await `#4`–`#41` |
| **§24** | High-level acceptance criteria | **`partial`** | `#4`–`#42` | Web POS checkout, void/refund, partial invoice payments, stock-in, supplier returns, and JSON restore pass; Android offline, savings, wasooli, pooled WAC, day-end close, and encrypted backups remain open |
| **§25** | Implementation sequence (Phases 1–7) | **`partial`** | `#1`–`#42` | Phase 0: `2/3` closed (`#2`, `#37`; `#3` in PR). Phases 1–7 tracked in [`tools/issue_graph.json`](../tools/issue_graph.json); `#7` & `#18` paused on `O-01`/`O-02`; `#35` deferred `later-phase` |

---

## 3. Detailed Subsection Audit Matrix (`§4`–`§24`)

### §4 Business Structure and Users

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§4.1** | Business locations (`Shop`, `Godown`, `HomeStorage`, custom) | **`partial`** | `#36`, `#12` | **Implemented:** [`Branch.cs`](../backend/src/Muhaasib.Domain/Tenancy/Branch.cs), [`BranchesController.cs`](../backend/src/Muhaasib.Api/Controllers/BranchesController.cs), `BranchesControllerTests`; per-branch stock in [`BranchInventory.cs`](../backend/src/Muhaasib.Domain/Inventory/BranchInventory.cs). **Gaps:** No `LocationType` column/extensible location model (`#36`); no per-shop cash balance ledger (`#12`). |
| **§4.2** | Operating model (2–5 shops, <=10 devices, cloud-first) | **`partial`** | `#16`, `#17`, `#29`, `#36` | **Implemented:** Central PostgreSQL DB + `BranchContextMiddleware` + concurrency control (`EndToEndCheckoutConcurrencyTests`, `RlsBranchScopedPolicyTests`). **Gaps:** No Android client (`#16`), offline outage queue (`#17`), or real-time multi-device refresh push (`#29`). |
| **§4.3** | User roles (Owner multi-owner baseline, Worker cross-shop access) | **`partial`** | `#36` | **Implemented:** [`PermissionCatalog.cs`](../backend/src/Muhaasib.Domain/Identity/PermissionCatalog.cs) (16 codes), [`AuthorizationBehavior.cs`](../backend/src/Muhaasib.Application/Behaviors/AuthorizationBehavior.cs), [`LiveDbPermissionBehavior.cs`](../backend/src/Muhaasib.Application/Behaviors/LiveDbPermissionBehavior.cs), `UsersAdminTests`, `PipelineBehaviorTests`, `LiveDbPermissionBehaviorTests`. **Gaps:** Workers currently restricted to assigned `UserBranch` rows rather than cross-shop default access (`#36`). |
| **§4.4** | Permission & approval principles (backend-only, server clock) | **`partial`** | `#36`, `#13`, `#21`, `#22`, `#26` | **Implemented:** Server-side `TimeProvider` / [`BusinessClock.cs`](../backend/src/Muhaasib.Infrastructure/Time/BusinessClock.cs) (`BusinessClockTests`), `AuditWriter` (`AuditWriterTests`), live DB permission verification. **Gaps:** No unified `ApprovalRequest` model or online-only owner approval inbox (`#36`). |

### §5 Product and Inventory Management

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§5.1** | Product catalogue (kitchenware, variants, dynamic attributes) | **`partial`** | `#20` (`#37` closed) | **Implemented:** Custom kitchenware categories ([`Product.cs`](../backend/src/Muhaasib.Domain/Catalog/Product.cs)), `ProductTests.Create_CustomKitchenwareCategory_SucceedsAndTrimsCategory`, `ProductsControllerTests.CreateProducts_OfEachCategory_Returns201`. **Gaps:** No `Product` vs `Variant/SKU` split or configurable category-specific attributes (`#20`). |
| **§5.2** | Product pricing (retail, wholesale, MSP, worker negotiation) | **`partial`** | `#21`, `#38` | **Implemented:** `Product.SellPrice`, `BranchInventory.SellPriceOverride`, [`PricingResolver.cs`](../backend/src/Muhaasib.Application/Sales/Checkout/PricingResolver.cs), [`DiscountEngine.cs`](../backend/src/Muhaasib.Domain/Tax/DiscountEngine.cs), `DiscountEngineTests`, `DashboardTests.Dashboard_MonthlyProfit_UsesPurchasePriceSnapshot_UnaffectedByProductPriceChange`. **Gaps:** No wholesale price, `minimum_selling_price`, per-item discounts (`#38`), worker discount caps, or owner-approved price suggestions (`#21`). |
| **§5.3** | Barcode support (camera, BT/USB, internal barcodes) | **`missing`** | `#19` | **Implemented:** POS search input supports keyboard-enter buffering on web ([`frontend/src/app/features/pos/`](../frontend/src/app/features/pos/)) and [`PosSearchHandler.cs`](../backend/src/Muhaasib.Application/Sales/Search/PosSearchHandler.cs) (`PosSearchTests`). **Gaps:** No barcode schema/uniqueness rule, internal barcode generator, or Android camera/BT/USB scanner support (`#19`). |
| **§5.4** | Serial number & warranty tracking (deferred registration) | **`partial`** | `#24` | **Implemented:** [`InventoryImei.cs`](../backend/src/Muhaasib.Domain/Inventory/InventoryImei.cs), `InventoryImeiTests`, `SellImeiServiceTests`, `ImeiDoubleSaleConcurrencyTests.TwoConcurrentRequests_SellingSameImei_ExactlyOneWins`. **Gaps:** Serial/IMEI required at stock-in/sale when serialized; no optional billing capture, deferred serial attachment, or warranty status tracking (`#24`). |
| **§5.5** | Inventory locations & ops (transfers, damaged, counts, alerts) | **`partial`** | `#5`, `#25` | **Implemented:** [`StockInHandler.cs`](../backend/src/Muhaasib.Application/Purchasing/StockIn/StockInHandler.cs) (`StockInTests`), [`AdjustStockHandler.cs`](../backend/src/Muhaasib.Application/Inventory/Adjustments/AdjustStockHandler.cs) (`AdjustStockTests`), [`TransferOutHandler.cs`](../backend/src/Muhaasib.Application/Inventory/Transfers/TransferOut/TransferOutHandler.cs), [`ReceiveTransferHandler.cs`](../backend/src/Muhaasib.Application/Inventory/Transfers/ReceiveTransfer/ReceiveTransferHandler.cs) (`BranchTransferTests`), [`GetLowStockHandler.cs`](../backend/src/Muhaasib.Application/Inventory/Queries/GetLowStockHandler.cs) (`InventoryQueriesTests`). **Gaps:** No `in-transit` stock bucket or partial/damaged transfer receipt (`#5`); no damaged stock state, physical count reconciliation, or frontend threshold/adjustment UI (`#25`). |
| **§5.6** | Inventory valuation (pooled WAC + landed costs) | **`partial`** | `#4` | **Implemented:** [`ValuationCalculator.cs`](../backend/src/Muhaasib.Domain/Inventory/ValuationCalculator.cs) (`ValuationCalculatorTests`), [`GetValuationHandler.cs`](../backend/src/Muhaasib.Application/Inventory/Queries/GetValuationHandler.cs). **Gaps:** [`BranchInventory.IncreaseStock`](../backend/src/Muhaasib.Domain/Inventory/BranchInventory.cs#L38-L43) overwrites per-branch `CostPrice` with `newCostPrice` instead of computing business-wide pooled WAC; [`Purchase.cs`](../backend/src/Muhaasib.Domain/Purchasing/Purchase.cs) lacks landed-cost fields (`#4`). |
| **§5.7** | Sales when recorded stock is zero | **`missing`** | `#6` | **Current behavior:** [`InventoryStockService.ReserveAndDecrementStockAsync`](../backend/src/Muhaasib.Infrastructure/Inventory/InventoryStockService.cs#L21-L44) and DB constraint `ck_branch_inventory_stock_qty` ([`010_BranchInventory.cs`](../backend/src/Muhaasib.Infrastructure/Migrations/20261005181632_010_BranchInventory.cs#L66)) reject zero-stock sales (`InventoryStockConcurrencyTests.TwoConcurrentRequests_DecrementingStockOf1_ExactlyOneWins_AndStockNeverNegative`). **Gaps:** Zero-stock sale allowance + `PendingStockDiscrepancy` workflow (`#6`). |

### §6 Sales, Billing and Payments

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§6.1** | Sales workflow (POS, discounts, mixed payments, WhatsApp, print) | **`partial`** | `#38`, `#16`, `#18` | **Implemented:** [`PosController.cs`](../backend/src/Muhaasib.Api/Controllers/PosController.cs), [`CheckoutHandler.cs`](../backend/src/Muhaasib.Application/Sales/Checkout/CheckoutHandler.cs), [`InvoicePdfRenderer.cs`](../backend/src/Muhaasib.Infrastructure/Printing/InvoicePdfRenderer.cs), `CheckoutHandlerTests`, `smoke.spec.ts`. **Gaps:** Per-item discounts, WhatsApp share (`#38`), Android POS & offline thermal printing (`#16`, `#18`). |
| **§6.2** | Payment methods (Cash, UPI, Debit/Credit card, Credit, Savings) | **`partial`** | `#38`, `#9`, `#18` | **Implemented:** [`PaymentMode.cs`](../backend/src/Muhaasib.Domain/Sales/PaymentMode.cs) (`Cash`, `UPI`, `Card`, `Credit`), [`PaymentComposer.cs`](../backend/src/Muhaasib.Application/Sales/Checkout/PaymentComposer.cs) (`PaymentComposerTests`), EMI removed (`#37`). **Gaps:** `DebitCard` vs `CreditCard` split (`#38`), `SavingsRedemption` (`#9`), offline `PENDING_VERIFICATION` state (`#18`). |
| **§6.3** | GST & document types (CGST/SGST/IGST, 8 document types) | **`partial`** | `#7` (`O-01`, `O-02`) | **Implemented:** [`TaxEngine.cs`](../backend/src/Muhaasib.Domain/Tax/TaxEngine.cs) (`StandardGstTests`), [`InvoiceSequenceAllocator.cs`](../backend/src/Muhaasib.Infrastructure/Sales/InvoiceSequenceAllocator.cs) (`InvoiceSequenceConcurrencyTests`), [`InvoiceType.cs`](../backend/src/Muhaasib.Domain/Sales/InvoiceType.cs) (`TaxInvoice`, `Estimate`), [`ConvertEstimateHandler.cs`](../backend/src/Muhaasib.Application/Sales/ConvertEstimate/ConvertEstimateHandler.cs) (`ConvertEstimateTests`), `Gstr1ExportTests`. **Gaps:** IGST, `BillOfSupply`, `CashMemo`, `Quotation`, `DeliveryChallan`, `PaymentReceipt`, `CreditNote`, `DebitNote` (`#7`, waiting on CA sign-off `O-01`/`O-02`). |
| **§6.4** | Invoice & transaction identifiers (user, device, correlation, op ID) | **`partial`** | `#41`, `#18` | **Implemented:** Separate `Sale.InvoiceNumber` & `Sale.Id`, `Sale.CreatedBy`, `Sale.CreatedAt`, [`InvoiceNumberFormatter.cs`](../backend/src/Muhaasib.Domain/Sales/InvoiceNumberFormatter.cs) (`InvoiceNumberFormatterTests`), `CorrelationIdMiddleware`, `IdempotencyBehavior`. **Gaps:** `DeviceId` & `OperationId` columns/attribution (`#41`) and pre-allocated offline ranges (`#18`). |
| **§6.5** | Returns & exchanges (immutable sale, exchanges, no-bill return) | **`partial`** | `#38`, `#7`, `#25` | **Implemented:** [`VoidSaleHandler.cs`](../backend/src/Muhaasib.Application/Sales/VoidSale/VoidSaleHandler.cs) (`VoidSaleTests`), [`RefundSaleHandler.cs`](../backend/src/Muhaasib.Application/Sales/RefundSale/RefundSaleHandler.cs) (`RefundSaleTests`). **Gaps:** Damaged-return stock routing (`#25`), sales exchanges (`#38`), formal credit notes & owner-approved no-bill returns (`#7`). |
| **§6.6** | Warranty (product/unit retention, pending serial completion) | **`missing`** | `#24` | No warranty fields or pending-warranty registration state on `Product` / `SaleItem` / `InventoryImei` (`#24`). |

### §7 Customer Management and Ledger

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§7.1** | Customer identity (shared identity, name, phone, address, labels) | **`partial`** | `#39` | **Implemented:** [`Customer.cs`](../backend/src/Muhaasib.Domain/Customers/Customer.cs), `CustomersCrudTests`, [`AnonymizeCustomerHandler.cs`](../backend/src/Muhaasib.Application/Customers/Anonymize/AnonymizeCustomerHandler.cs) (`AnonymizeCustomerTests`). **Gaps:** Missing `Address` and optional `Labels` (`#39`). |
| **§7.2** | Customer balances by shop and business-wide | **`partial`** | `#8` | **Implemented:** `CustomerLedgerEntry.BranchId`, `CustomerLedgerService.GetConsolidatedBalanceAsync` (`CustomerLedgerServiceTests`, `GetCreditBalanceTests.CrossBranchCustomer_ConsolidatesBalanceAcrossAllBranches`). **Gaps:** Shop-grouped/filtered balances preventing cross-shop auto-settlement (`#8`). |
| **§7.3** | Customer payments & allocation (bill-specific + account-level + FIFO) | **`partial`** | `#8` | **Implemented:** Bill-specific [`RecordPaymentHandler.cs`](../backend/src/Muhaasib.Application/Sales/RecordPayment/RecordPaymentHandler.cs) (`RecordPaymentTests`). **Gaps:** Unallocated account-level payments, manual allocation, and one-tap FIFO allocation (`#8`). |
| **§7.4** | Credit limits (`WARN_ONLY`, `REQUIRE_OWNER_APPROVAL`, `HARD_BLOCK`) | **`partial`** | `#22` | **Implemented:** `Customer.CreditLimit`, [`CreditLimitChecker.cs`](../backend/src/Muhaasib.Application/Sales/Checkout/CreditLimitChecker.cs) (`CreditLimitCheckerTests`, `sales:credit:override`). **Gaps:** Configurable global/per-customer breach modes (`WARN_ONLY` / `REQUIRE_OWNER_APPROVAL` / `HARD_BLOCK`) wired to owner approvals (`#22`). |
| **§7.5** | Customer ledger and payment reminders (WhatsApp/SMS) | **`partial`** | `#23`, `#8` | **Implemented:** `GetCustomerLedgerQuery` & `GetCustomerSalesQuery` (`CustomerLedgerAndSalesViewTests`). **Gaps:** Invoice due dates, overdue list, and one-tap WhatsApp/SMS reminder templates (`#23`). |

### §8 Customer Savings Scheme

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§8.1** | Deposits, withdrawals and customer-to-customer transfers | **`missing`** | `#9` | No savings account, deposit, owner-approved withdrawal, or owner-approved transfer models/APIs (`#9`). |
| **§8.2** | Accounting treatment (savings liability, redemption against normal sale) | **`missing`** | `#9` | No savings liability account or `SavingsRedemption` tender reducing savings liability (`#9`). |
| **§8.3** | Benefits & adjustments (5% non-stackable discount, gifts, udhaar settle) | **`missing`** | `#9` | No 5% non-stackable rule, special pricing, occasion gifts, or owner-approved savings-vs-udhaar settlement (`#9`). |

### §9 Suppliers and Purchases

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§9.1** | Supplier profile and payable ledger | **`partial`** | `#40`, `#42` | **Implemented:** [`Supplier.cs`](../backend/src/Muhaasib.Domain/Suppliers/Supplier.cs), [`SupplierLedgerEntry.cs`](../backend/src/Muhaasib.Domain/Suppliers/SupplierLedgerEntry.cs), [`SuppliersController.cs`](../backend/src/Muhaasib.Api/Controllers/SuppliersController.cs), [`suppliers-list.component.ts`](../frontend/src/app/features/suppliers/suppliers-list.component.ts), `SuppliersCrudTests`, `SupplierTransactionsTests`. **Gaps:** [`CreateSupplierReturnHandler.cs`](../backend/src/Muhaasib.Application/Suppliers/CreateReturn/CreateSupplierReturnHandler.cs) posts `PayableDeduction`/`PendingCredit` returns only to `SupplierLedgerEntry` via `ISupplierLedgerService.RecordReturnCreditAsync`, whereas [`GetSupplierTransactionsHandler.cs`](../backend/src/Muhaasib.Application/Suppliers/GetSupplierTransactions/GetSupplierTransactionsHandler.cs) queries `SupplierTransaction` only and omits return credits (and purchase bills) from supplier transaction history (`#40`, `#42`). |
| **§9.2** | Purchase records (`INVOICED`/`UNBILLED`, landed cost, attachments) | **`partial`** | `#4`, `#26`, `#27`, `#40` | **Implemented:** [`Purchase.cs`](../backend/src/Muhaasib.Domain/Purchasing/Purchase.cs), [`PurchasesController.cs`](../backend/src/Muhaasib.Api/Controllers/PurchasesController.cs), `StockInTests`, `SupplierInvoiceImportTests`. **Gaps:** `INVOICED`/`UNBILLED` classification (`#26`), landed-cost fields (`#4`), credit/partial payment link (`#40`), attachments (`#27`). |
| **§9.3** | Supplier credit, worker payments, verification thresholds, returns | **`partial`** | `#26`, `#40` | **Implemented:** `RecordSupplierTransactionCommand` (`SupplierTransactionsTests`), [`CreateSupplierReturnHandler.cs`](../backend/src/Muhaasib.Application/Suppliers/CreateReturn/CreateSupplierReturnHandler.cs) (`CreateSupplierReturnTests`). **Gaps:** Partial credit purchase tracking (`#40`) and owner approval threshold on worker supplier payments (`#26`). |
| **§9.4** | Purchase documents in object storage & future OCR extraction | **`missing`** | `#27`, `#35` | [`MinioObjectStorageService.cs`](../backend/src/Muhaasib.Infrastructure/Platform/MinioObjectStorageService.cs) only handles logos and backups (`ExportTenantDataTests`); purchase photo/PDF attachment APIs (`#27`) and later-phase OCR/AI (`#35`) are absent. |

### §10 Collection Management (*Wasooli*)

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§10.1** | Owner collection assignments (customer list + optional target) | **`missing`** | `#10` | No assignment entity, API, or UI (`#10`). |
| **§10.2** | Worker view (name, phone, address, due, target, history) | **`missing`** | `#10`, `#39` | Customer `Address` (`#39`) and worker collection screens/APIs (`#10`) missing. |
| **§10.3** | Collection declarations, worker-held cash & deposit verification | **`missing`** | `#10` | No worker cash-in-hand ledger separate from shop cash, partial deposit reconciliation, or direct handover entry (`#10`). |

### §11 Expenses and Employee Advances

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§11.1** | Business expenses (categories, payment account, receipt attachment) | **`partial`** | `#40`, `#27`, `#41` | **Implemented:** [`Expense.cs`](../backend/src/Muhaasib.Domain/FinanceOps/Expense.cs), [`ExpenseCategory.cs`](../backend/src/Muhaasib.Domain/FinanceOps/ExpenseCategory.cs), [`ExpensesController.cs`](../backend/src/Muhaasib.Api/Controllers/ExpensesController.cs), `ExpensesTests`, `smoke.spec.ts`. **Gaps:** Owner-configured categories, account linkage, `DeviceId` attribution, and receipt attachment upload (`#40`, `#27`, `#41`). |
| **§11.2** | Expense approvals (configurable owner thresholds) | **`missing`** | `#26` | No threshold setting or owner approval gate before posting expenses (`#26`). |
| **§11.3** | Employee advances and loans (owner-only approval, salary deduction) | **`missing`** | `#11` | Only generic business [`Liability.cs`](../backend/src/Muhaasib.Domain/FinanceOps/Liability.cs) / [`LiabilityPayment.cs`](../backend/src/Muhaasib.Domain/FinanceOps/LiabilityPayment.cs) exist (`LiabilitiesTests`); employee advance receivables and owner-only approvals are unbuilt (`#11`). |

### §12 Cash, Financial Accounts and Reconciliation

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§12.1** | Separate account types (shop cash, worker cash, bank, UPI, card, clearing) | **`missing`** | `#12` | No chart/entities of financial accounts or pending-verification clearing ledger (`#12`). |
| **§12.2** | Internal transfers between shops/accounts | **`missing`** | `#12` | No internal transfer model or endpoint (`#12`). |
| **§12.3** | Daily opening/closing cash, discrepancy approval & owner reopen | **`missing`** | `#12` | No daily shop open/close register, discrepancy audit, or owner reopen control (`#12`). |
| **§12.4** | Financial transaction integrity (immutable ledgers, atomic writes) | **`partial`** | `#41` | **Implemented:** `REVOKE UPDATE, DELETE, TRUNCATE` on ledger/audit tables in [`post-migrate.sql`](../deploy/db/post-migrate.sql), atomic `TransactionBehavior` (`TransactionBehaviorTests`), `IdempotencyBehavior` (`IdempotencyBehaviorTests`). **Gaps:** `DeviceId` & `OperationId` attribution across financial transactions (`#41`). |

### §13 Opening Balances and Migration

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§13** | Guided opening-balance wizard, Excel/CSV import & reconciliation | **`partial`** | `#15` | **Implemented:** [`tools/pz-migrate/`](../tools/pz-migrate/DesktopMigrationService.cs) handles legacy PhoneZone JSON dry-run, customer dedup, and commit (`DryRunImportTests`, `CommittingImportTests`). **Gaps:** Guided Muhaasib opening-balance wizard, CSV/Excel import (inventory WAC, customers, savings, suppliers, cash/bank/UPI/card), and opening-equity reconciliation report (`#15`). |

### §14 Reports and Dashboards

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§14.1** | Priority reports (Daily sales, Monthly sales, Customer outstanding, Full ledger) | **`partial`** | `#28` | **Implemented:** `GetDashboardQuery` (`DashboardTests`), `GetDailySalesReportQuery` (`DailySalesReportTests`), `GetBranchComparisonQuery` (`BranchComparisonTests`), `GetCustomerLedgerQuery` & `GetCreditBalanceQuery`, [`ReportPdfRenderer.cs`](../backend/src/Muhaasib.Infrastructure/Printing/ReportPdfRenderer.cs) (`ReportPdfRendererTests`). **Gaps:** Monthly sales report, customer outstanding report, and complete business ledger (`#28`). |
| **§14.2** | Additional operational, valuation, GSTR-1 & P&L reports | **`partial`** | `#42`, `#4`, `#6`, `#7`, `#9`–`#12`, `#23`, `#25` | **Implemented:** `GetInventoryExportQuery` (`InventoryExportTests`), `GetGstr1ExportQuery` (`Gstr1ExportTests`), `GetValuationQuery`, `GetLowStockQuery`, `GetMonthlyTotalQuery`. **Gaps:** Date-range/product/category sales, discounts/returns/IGST summaries, damaged/shortage/adjustment reports, ageing, savings/wasooli/advance/account reports, pooled-WAC P&L (`#42`). |
| **§14.3** | Day-end shop closing report | **`missing`** | `#12` | Depends on daily opening/closing cash workflow (`#12`). |

### §15 User Interface and Localization

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§15** | Android Compose UI, EN/HI/Hinglish/UR locales, BT/Wi-Fi print, WhatsApp | **`partial`** | `#14`, `#16`, `#18`, `#38` | **Implemented:** Angular 21 English web client (`frontend/src/app/`, `smoke.spec.ts`) and QuestPDF invoice printing ([`PdfEndpointsTests.cs`](../backend/tests/Muhaasib.IntegrationTests/Printing/PdfEndpointsTests.cs)). **Gaps:** Android Jetpack Compose client (`#16`), 4-locale i18n (`#14`), pending-exception surfacing (`#16`/`#24`/`#25`/`#36`), offline BT/Wi-Fi printing (`#18`), and WhatsApp sharing (`#38`). |

### §16 Architecture and Technology Stack

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§16.1** | Stack: ASP.NET Core, PostgreSQL, OpenAPI, S3, Angular, Android, SSE/WS | **`partial`** | `#16`, `#17`, `#27`, `#29` | **Implemented:** .NET 10 Web API, PostgreSQL 16 + EF Core 34 migrations, OpenAPI/NSwag ([`generate-client.sh`](../backend/src/Muhaasib.Api/generate-client.sh)), MinIO S3, Hangfire, Angular 21. **Gaps:** Android Kotlin/Compose/Room/WorkManager (`#16`, `#17`), WebSockets/SSE push (`#29`), invoice file archive (`#27`). |
| **§16.2** | Cloud-first source of truth & equal clients | **`partial`** | `#16`, `#17` | Central PostgreSQL authoritative source exists; no Android Room equal-client implementation (`#16`, `#17`). |
| **§16.3** | API-first rule (no direct client DB access, versioned OpenAPI, RFC 7807 errors) | **`partial`** | `#16` | REST API + OpenAPI (`openapi.json`) + `ExceptionHandlingMiddleware` (`ExceptionHandlingTests`) implemented; API versioning path (`/api/v1/...`) & Android consumer pending (`#16`). |
| **§16.4** | Database design (FKs, atomic transactions, immutable events, UTC, migrations) | **`implemented`** | — | **Implemented:** 34 EF Core migrations (`001`–`034`), `TransactionBehavior` (`TransactionBehaviorTests`), UTC `DateTimeOffset` / `DateOnly` (`BannedTimeSymbols.txt`), append-only grants (`post-migrate.sql`), `RlsCoverageTests`. |

### §17 Cloud-First Operation, Offline Transaction Queue and Synchronization

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§17.1** | Operating model (online direct post, outage queue, automatic recovery) | **`missing`** | `#16`, `#17` | No Android client or offline indicator/recovery UX (`#16`, `#17`). |
| **§17.2** | Local Room outbox & 6-state model (`DRAFT`..`FAILED`) | **`missing`** | `#17` | No `android/` Room database or outbox state machine (`#17`). |
| **§17.3** | Offline status, Sync Queue UI, offline BT/Wi-Fi printing & collision-free numbering | **`missing`** | `#17`, `#18` (`O-01`) | No Sync Queue UI, offline wireless printing, or device-scoped invoice number ranges (`#17`, `#18`). |
| **§17.4** | Sync triggers, dependency-ordered WorkManager & idempotent retries | **`partial`** | `#17`, `#41` | **Implemented (Backend):** [`IdempotencyBehavior.cs`](../backend/src/Muhaasib.Application/Behaviors/IdempotencyBehavior.cs) (`IdempotencyBehaviorTests`), `SerializationRetryBehavior` (`SerializationRetryBehaviorTests`). **Gaps:** Android WorkManager triggers & `OperationId` on all write commands (`#17`, `#41`). |
| **§17.5** | Server revalidation on sync & distinct ID linking | **`partial`** | `#17`, `#41` | Backend behaviors (`TokenVersionBehavior`, `LiveDbPermissionBehavior`, `ValidationBehavior`, `IdempotencyBehavior`) validate live state; `OperationId`/`DeviceId` sync endpoint linkage pending (`#17`, `#41`). |
| **§17.6** | Conflict handling (same-customer/same-SKU duplicate flag, stock safety) | **`missing`** | `#17`, `#6` | No same-shop/same-customer/same-SKU offline duplicate flagging or `NEEDS_ATTENTION` conflict resolution (`#17`, `#6`). |
| **§17.7** | Offline transaction scope & `PENDING_VERIFICATION` UPI/card clearing | **`missing`** | `#17`, `#18`, `#12` | No offline queue capture or `PENDING_VERIFICATION` payment reconciliation workflow (`#17`, `#18`). |
| **§17.8** | Configurable offline queue limits & owner-review exception path | **`missing`** | `#17` | No queue value/count/duration limit settings or exception logging (`#17`). |

### §18 Security, Encryption and Device Management

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§18.1** | Authentication & backend RBAC authorization | **`partial`** | `#13`, `#41` | **Implemented:** [`Argon2PasswordHasher.cs`](../backend/src/Muhaasib.Infrastructure/Identity/Argon2PasswordHasher.cs) (`PasswordHasherTests`), [`JwtTokenService.cs`](../backend/src/Muhaasib.Infrastructure/Identity/JwtTokenService.cs) (`JwtTokenServiceTests`), [`RefreshTokenService.cs`](../backend/src/Muhaasib.Infrastructure/Identity/RefreshTokenService.cs) (`RefreshTokenIssuanceTests`, `RefreshTokenReuseTests`), [`RateLimitingTests.cs`](../backend/tests/Muhaasib.IntegrationTests/RateLimiting/RateLimitingTests.cs), `TokenVersionBehaviorTests`, `LiveDbPermissionBehaviorTests`, `RlsCoverageTests`. **Gaps:** [`LoginHandler.cs`](../backend/src/Muhaasib.Application/Identity/Login/LoginHandler.cs), [`LogoutHandler.cs`](../backend/src/Muhaasib.Application/Identity/Logout/LogoutHandler.cs), and [`RefreshHandler.cs`](../backend/src/Muhaasib.Application/Identity/Refresh/RefreshHandler.cs) issue or revoke tokens without writing `AuditLogEntry` records via `IAuditWriter`, so login/session audit coverage required by §18.1 is incomplete (`#41`, `#13`). |
| **§18.2** | Device enrollment (owner approval) & immediate revocation | **`missing`** | `#13` | No device registry, owner enrollment approval, or device revocation blocking API/sync (`#13`). |
| **§18.3** | Hybrid encryption approach & key lifecycle procedures | **`partial`** | `#30`, `#16`, `#27`, `#32` | **Implemented:** TLS redirection (`Program.cs`), secret-free structured logs (`LogRedactor`, `StructuredJsonLogFormatter`, `ExceptionHandlingTests`, `ObservabilityAndIdempotencyTests`), hybrid key lifecycle & envelope crypto ([`key-management.md`](./security/key-management.md), `TenantEncryptionKey`, `HybridEncryptionService`, `KeyManagementController`, `TenantEncryptionKeyTests`, `KeyManagementAndRecoveryTests`). **Gaps:** Android Keystore local DB/backup encryption (`#16`), S3 attachment encryption (`#27`), and scheduled encrypted backup distribution (`#32`). |

### §19 Backups, Exports and Restoration

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§19** | Scheduled encrypted backups, owner distribution, exports & verified restore | **`partial`** | `#32`, `#27` | **Implemented:** [`ExportTenantDataHandler.cs`](../backend/src/Muhaasib.Application/Platform/BackupExport/ExportTenantDataHandler.cs), [`ImportTenantDataHandler.cs`](../backend/src/Muhaasib.Application/Platform/BackupImport/ImportTenantDataHandler.cs), [`.github/workflows/restore-drill.yml`](../.github/workflows/restore-drill.yml), `ExportTenantDataTests`, `ImportTenantDataTests`, `RestoreDrillReconciliationTests`, CSV/PDF exports (`ExportsController`). **Gaps:** Automated daily/weekly encrypted schedules, owner-device distribution, checksum/schema verification metadata (`#32`), and invoice archive retention (`#27`). |

### §20 Logging, Diagnostics and Observability

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§20.1** | Correlation and operation IDs | **`partial`** | `#41` | **Implemented:** [`CorrelationIdMiddleware.cs`](../backend/src/Muhaasib.Api/Middleware/CorrelationIdMiddleware.cs), `CorrelationIdTests`, `ReconciliationCorrelationTests`. **Gaps:** Client `OperationId` propagation & persistence (`#41`). |
| **§20.2** | Structured JSON logs with full diagnostic fields | **`partial`** | `#41` | **Implemented:** Serilog with `CorrelationId` log context ([`Program.cs`](../backend/src/Muhaasib.Api/Program.cs#L229-L234)). **Gaps:** Structured JSON formatter + `operationId`, `userId`, `deviceId`, `appVersion`, `module`, `action`, `errorCode`, `syncState/retryCount` (`#41`). |
| **§20.3** | Required diagnostic categories | **`partial`** | `#41`, `#17`, `#13` | **Implemented:** [`ExceptionHandlingMiddleware.cs`](../backend/src/Muhaasib.Api/Middleware/ExceptionHandlingMiddleware.cs), [`ErrorCatalog.cs`](../backend/src/Muhaasib.Api/Middleware/ErrorCatalog.cs), [`ReconciliationJob.cs`](../backend/src/Muhaasib.Infrastructure/Jobs/ReconciliationJob.cs) (`ExceptionHandlingTests`, `ErrorCatalogTests`, `ReconciliationJobTests`). **Gaps:** Sync conflict/retry logs, device revocation events, Android crash telemetry (`#41`, `#17`, `#13`). |
| **§20.4** | Logging reliability, privacy, offline upload & diagnostic view | **`partial`** | `#33`, `#41` | **Implemented:** Secret-free 500 error responses (`ExceptionHandlingTests.GenericException_Returns500_WithoutLeakingMessageOrStackTrace`). **Gaps:** Offline error ingestion (`#41`) and owner/developer searchable log viewer + export bundle (`#33`). |

### §21 Optional Invoice OCR/AI Module (Later Phase)

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§21** | On-device OCR/AI invoice extraction (human-confirmed posting) | **`missing`** | `#35` (`later-phase`) | Intentionally deferred to `later-phase`; core purchasing does not depend on AI/OCR (`#35`). |

### §22 Non-Functional Requirements

| Req | Topic | Status | Tracking | Verified Evidence & Observed Gaps |
|---|---|---:|---|---|
| **§22.1** | Target scale (2–5 shops, 10 devices, ~5,000 SKUs, 300–500 bills/day) | **`missing`** | `#34`, `#16` | No load/benchmark validation harness (`#34`) or local Android Room database (`#16`). |
| **§22.2** | Reliability & availability (cloud-shared, zero silent loss/duplication) | **`partial`** | `#16`, `#17` | Cloud atomicity, retry, and idempotency pass (`TransactionBehaviorTests`, `IdempotencyBehaviorTests`, `EndToEndCheckoutConcurrencyTests`); Android outage queue pending (`#16`, `#17`). |
| **§22.3** | Maintainability (versioned OpenAPI, migrations, layered domain, tests) | **`partial`** | `#4`, `#17`, `#41` | **Implemented:** OpenAPI/NSwag drift check (`generate-client.sh`), 34 EF migrations + immutability check, `BannedSymbols.txt`, `BannedTimeSymbols.txt`, `check_application_layering`, and automated Domain/Integration/Concurrency/Tooling/Vitest/Playwright suites ([`tools/muhaasib_dev.py`](../tools/muhaasib_dev.py), [`tools/test_muhaasib_dev.py`](../tools/test_muhaasib_dev.py)). **Gaps:** Automated tests for pooled weighted-average costing (`#4`) and full write/offline sync idempotency (`#17`, `#41`) do not yet exist because those features are unimplemented. |

### §23 Core Business Invariants (1–23)

| Invariants | Status | Summary of Verified Coverage vs. Open Work |
|---|---:|---|
| **Invariants 1–2** (immutable financial rows; linked reversals/adjustments) | **`partial`** | `post-migrate.sql` revokes `UPDATE/DELETE/TRUNCATE` on `audit_log`, `customer_ledger_entries`, `supplier_ledger_entries`, `inventory_movements`, `customer_payments`, `liability_payments`; `VoidSaleTests`, `RefundSaleTests`. Full credit/debit notes & account adjustments tracked in `#7`, `#8`, `#12`. |
| **Invariant 3** (idempotent retries) | **`partial`** | Backend `IdempotencyBehavior` verified (`IdempotencyBehaviorTests`, `RecordPaymentTests.ReplayingIdempotencyKey_DoesNotDoubleRecordPayment`). Full write coverage + Android outbox in `#41`, `#17`. |
| **Invariants 4–7** (transfers not income/expense; savings separate from revenue & udhaar) | **`missing`** | Internal transfers (`#12`) and customer savings scheme (`#9`) not yet built. |
| **Invariant 8** (supplier returns reduce payable) | **`implemented`** | Verified in `CreateSupplierReturnTests.Return_PayableDeduction_ReducesPayable` and `Return_PendingCredit_ReducesPayable`. |
| **Invariants 9–10** (cost-preserving transfers; pooled WAC) | **`partial`** | `BranchTransferTests` preserves unit count across branches, but cost transfer & pooled WAC require `#4` and `#5`. |
| **Invariants 11–12** (non-negative stock; out-of-stock pending discrepancy) | **`partial`** | Non-negative stock enforced (`ck_branch_inventory_stock_qty`, `InventoryStockConcurrencyTests`); zero-stock pending discrepancy workflow missing (`#6`). |
| **Invariant 13** (historical sale price/tax/discount immutability) | **`implemented`** | Verified in `SaleItem` snapshots and `DashboardTests.Dashboard_MonthlyProfit_UsesPurchasePriceSnapshot_UnaffectedByProductPriceChange`. |
| **Invariants 14–16** (backend RBAC, user/device attribution, receipt classification) | **`partial`** | Backend RBAC enforced (`LiveDbPermissionBehaviorTests`); `DeviceId` attribution (`#41`, `#13`) and savings/wasooli/clearing classification (`#9`, `#10`, `#12`) open. |
| **Invariant 17** (log failure never blocks financial transaction) | **`partial`** | `ExceptionHandlingMiddleware` & Serilog run outside business rollback paths; offline client logging isolation tracked in `#41`. |
| **Invariants 18–23** (cloud authoritative, durable Room outbox, honest offline UI) | **`partial`** | Cloud PostgreSQL (`MuhaasibDbContext`) is authoritative (`§16.4`); Android Room outbox & offline UX pending (`#16`, `#17`, `#18`). |

### §24 High-Level Acceptance Criteria

| Acceptance Group | Status | Summary & Tracking |
|---|---:|---|
| **Sales and finance** | **`partial`** | Core POS cash/UPI/card/credit checkout, void/refund, and bill-specific payment receipts work (`smoke.spec.ts`); card split, per-item discounts, exchanges (`#38`), FIFO/unallocated payments (`#8`), GST docs (`#7`), savings (`#9`), and internal transfers (`#12`) remain open. |
| **Inventory** | **`partial`** | Basic purchases, 2-step transfers, adjustments, and IMEI double-sale locks pass; pooled WAC + landed costs (`#4`), in-transit/partial transfers (`#5`), zero-stock discrepancies (`#6`), damaged return state (`#25`), and deferred serial/warranty (`#24`) remain open. |
| **Permissions and operations** | **`partial`** | Role permissions & `sales:credit:override` pass; cross-shop worker access + `ApprovalRequest` (`#36`), MSP/discount rules (`#21`), breach modes (`#22`), expense/supplier thresholds (`#26`), advances (`#11`), day reopen (`#12`), and device enrollment/revocation (`#13`) remain open. |
| **Cloud-first, offline queue & sync** | **`missing`** | Backend idempotency/retry passes; Android offline queue, sync engine, printing/numbering, `PENDING_VERIFICATION`, duplicate detection, queue limits, and push refreshes tracked in `#16`, `#17`, `#18`, `#29`, `#41`. |
| **Reporting, diagnostics & recovery** | **`partial`** | Daily sales, dashboard, branch comparison, GSTR-1 CSV, and JSON backup/restore pass (`RestoreDrillReconciliationTests`); monthly sales, complete ledger (`#28`), P&L (`#42`), day-end report (`#12`), opening-balance import (`#15`), encrypted backups (`#32`), and diagnostics UI (`#33`) remain open. |

---

## 4. Audit Re-Run Policy (Phase-Gated Maintenance)

To prevent this audit from drifting back out of sync with the codebase:

1. **Mandatory Phase Gate:** Re-run and update `docs/COMPLETENESS_AUDIT.md` at the completion of **every phase** in [`requirements.md` §25](../requirements.md#L823-L865) (Phases 0 through 7) before starting the next phase's first issue.
2. **Scope / Decision Triggers:** Also update the affected rows immediately whenever:
   - An open human decision (`O-01`, `O-02` in [`docs/prompts/_shared/DECISIONS.md`](./prompts/_shared/DECISIONS.md)) is resolved and unblocks `#7` or `#18`.
   - A conflict or gap causes issues to be added, split, or re-scoped in [`tools/issue_graph.json`](../tools/issue_graph.json) and tracker `#1`.
3. **Verification Requirement:** Every row promoted to **`implemented`** must cite the exact merged file paths, verified test names, and the published GitHub issue verification proof comment (generated by `python3 tools/muhaasib_dev.py verify <N>` against the PR branch `HEAD` and posted via `prove-and-pr <N>`), explicitly linked to the merged PR and resulting `main` squash commit SHA.
