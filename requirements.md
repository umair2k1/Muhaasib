# Muhaasib — Requirements Specification

**Document status:** Finalized Baseline\
**Date:** 11 December 2026\
**Intended use:** Product, architecture, database, API and implementation planning

---

## 1. Purpose

Build a private-use, multi-location business management application for a family-run kitchenware and utensils business. The first client will be an Android application. The system must be designed API-first so a desktop/web application can be added later without duplicating business rules or accessing the database directly.

The application replaces notebooks, manual calculations and disconnected records with a shared system for sales, stock, customers, suppliers, collections, expenses, cash, savings schemes, reporting and audit history.

This is a private business system for **one business operating multiple shops and stock locations**. It is not a SaaS product, and there is no requirement to support unrelated businesses signing up for subscriptions. The cloud backend is the shared source of truth; Android devices are equal clients and no phone is the master device.

## 2. Goals

1. Maintain one reliable business record across the central warehouse, shops, godowns and other stock locations.
2. Operate as a cloud-first application across multiple Android devices used simultaneously in each shop.
3. Keep the Android UI responsive during connectivity interruptions by saving permitted transactions locally in a durable queue and synchronizing them when connectivity returns.
4. Synchronize changes between devices without silently losing, duplicating or overwriting business data.
5. Maintain accurate customer, supplier, employee, cash, bank, UPI, card-settlement and inventory balances.
6. Preserve a complete audit trail for financial and stock operations.
7. Provide useful daily, monthly and business-wide reports.
8. Restrict worker actions while allowing owners to configure permissions and approval limits.
9. Provide a stable API that can later serve an independent web/desktop client.
10. Make failures diagnosable through structured logs, correlation IDs and error reporting.
11. Support encrypted backups and verified recovery.

## 3. Scope

### 3.1 In scope

- Business, users, devices and permissions.
- Multiple shops, godowns and home storage locations.
- Product catalogue, variants, attributes, barcodes and serial numbers.
- Inventory purchases, transfers, adjustments, counts, damage and stock discrepancies.
- Sales, invoices, payments, discounts, GST documents, returns and exchanges.
- Customer profiles, customer ledgers, credit limits and outstanding balances.
- Customer savings scheme and its liability accounting.
- Supplier profiles, purchases, purchase returns, payments and outstanding balances.
- Worker collection assignments, collection declarations and worker-held cash.
- Business expenses, expense approvals, employee salary advances and loans.
- Cash, bank, UPI, card settlement and internal transfer accounts.
- Opening-balance migration and bulk imports.
- Daily closing and business reports.
- Cloud-first Android operation with a durable offline transaction queue and synchronization.
- Authentication, device approval/revocation, encryption, audit trails and backups.
- API diagnostics, application crash/error reporting and operational logs.
- Optional invoice image/OCR/AI assistance as a later phase.

### 3.2 Out of scope for the initial release

- Public multi-tenant SaaS functionality, subscriptions and customer onboarding for unrelated businesses.
- A peer-to-peer database in which owner phones are the authoritative data source.
- Automatic posting of purchases from OCR/AI without human review and confirmation.
- Paid automated WhatsApp Business or SMS gateway integrations (manual one-tap sharing is used for reminders).
- Any assumption that software can identify undeclared cash collected by a worker. The system can only account for collections that are entered or otherwise reported.
- A full payroll, attendance, tax filing or statutory compliance suite unless separately specified.

## 4. Business structure and users

### 4.1 Business locations

The business operates multiple physical locations in the same city. A location can be:

- Shop
- Godown / central warehouse
- Home storage
- Another owner-defined stock or operating location

Every location must have a unique identity. Inventory must be attributable to a location. Cash balances are maintained separately for each shop. The data model must permit additional location types without redesigning the system.

### 4.2 Operating model

- The application serves one privately operated business with **2–5 shops** and **up to 10 simultaneous devices** across locations.
- Inventory is held both at a central warehouse and at individual shops, with independent stock balances per location.
- The central warehouse supplies shops through explicit stock-transfer workflows.
- More than one Android device may be active in the same shop at the same time. Devices coordinate through the central API and database when online and must not assume that another device's local cache is current.
- Internet connectivity is generally stable but may occasionally be unavailable. The application must handle temporary outages without freezing or discarding work.

### 4.3 User roles

**Owner**

- Supports one or more family owners with an equal full-permission baseline and full visibility across all business transactions.
- Can approve requests, manage users/devices, configure permissions and limits, view reports, reopen closed days and perform owner-only operations.
- Can edit the worker permission matrix.

**Worker**

- Has restricted authority compared to owners.
- Can access all shops; access is not restricted to a single assigned shop.
- Can perform permitted operational tasks, including sales, collections, supplier-payment recording and other actions granted by the permission matrix.
- Restricted actions must use approval workflows where specified.

Authorization must be enforced by the backend API, not by UI visibility alone.

### 4.4 Permission and approval principles

- Owners can configure worker permissions and approval thresholds.
- Every approval request must retain the requester, approver, timestamps, affected record, decision and reason/comment where supplied.
- A worker must not gain approval authority merely by changing the local device clock or application data.
- Owner approvals, permission changes and device management are online-only and validated by the backend; offline mode must not bypass authorization rules.

## 5. Product and inventory management

### 5.1 Product catalogue

The catalogue must support product categories such as pressure cookers, mixer grinders, cooktops, dinner sets and other kitchenware categories.

Product categories must support configurable, category-specific attributes rather than one rigid set of fields for every item. Examples:

| Category | Example attributes |
| --- | --- |
| Pressure cooker | Brand, capacity, material, model, type, warranty |
| Mixer grinder | Brand, wattage, jar count, model, colour, warranty |
| Dinner set | Brand, piece count, material, colour, design |

The system must distinguish:

1. **Product/category:** The broad kind of item.
2. **Product variant/SKU:** The identifiable brand/model/specification combination.
3. **Stock quantity:** The quantity of that variant held at each location.
4. **Serialized physical unit:** An individual appliance or unit identified by a serial number, where applicable.

Custom categories and attributes must be configurable without requiring a database redesign.

### 5.2 Product pricing

The application must support:

- Normal retail price.
- Wholesale price.
- Negotiated / minimum selling price (`minimum_selling_price`).
- Per-item and bill-level discounts.
- Owner-controlled standard price changes.
- Worker price-change suggestions/requests, with owner approval required before the standard catalogue price is changed.
- **Worker negotiation \& discount rules:** Workers may sell freely down to a variant's `minimum_selling_price` and within their configured discount limit. Selling below `minimum_selling_price` or exceeding the worker's discount limit requires owner approval.

The system must retain the exact price, tax and discount used on each sale. Changing a catalogue price must never rewrite historical invoices.

### 5.3 Barcode support

- Support scanning manufacturer barcodes using an Android phone camera without requiring dedicated scanner hardware.
- Support optional Bluetooth or USB-OTG barcode scanners.
- Support internally generated barcodes for products without manufacturer barcodes.
- Enforce barcode uniqueness according to configured business rules and link barcodes to the appropriate product variant.

### 5.4 Serial number and warranty tracking

- Support individual serial-number tracking for appliances and other serialized products.
- Serial number entry at the time of billing must be optional so a busy worker can complete the sale quickly.
- A sale without a serial number for a serialized product must be marked as awaiting serial-number/warranty registration.
- An authorized user must be able to attach the serial number later to the sold unit, customer and sale record.
- Warranty registration/activation must not be marked complete without the required serial number.
- Preserve the registration status, who entered or changed it, and when.

### 5.5 Inventory locations and operations

Inventory must be tracked independently at every shop, godown and other stock location. Required operations:

- Record supplier purchases and received stock.
- Transfer stock between locations (primary path: central warehouse to shop; also supports shop-to-shop or any permitted location pair).
- Make authorized stock adjustments.
- Record damaged goods and keep them distinguishable from sellable stock.
- Receive customer returns into sellable or damaged stock as appropriate.
- Record supplier returns.
- Perform physical stock counts and reconcile differences.
- Configure low-stock thresholds and display alerts.

A stock transfer must preserve the transferred goods' existing inventory cost and must not create artificial income, expense, profit or loss.

The transfer lifecycle must support:

1. Creating a transfer from a source location to a destination location.
2. Dispatching goods, moving the quantity from source available stock to **in-transit stock**.
3. Recording receipt at the destination, including partial receipt, damage or shortage where applicable.
4. Adding only the actually received quantity to destination available stock.
5. Keeping dispatch, in-transit status, receipt and any discrepancy linked and auditable.

### 5.6 Inventory valuation

- **Costing method:** **Business-wide pooled weighted-average cost** per product variant/SKU.
- When a new purchase of a variant is recorded, the system recalculates the pooled average cost using existing inventory value and newly received quantity/value. Sales use the current average cost as their cost basis until subsequent purchases change it.
- **Landed-cost adjustments:** Purchase entry must support optional landed-cost components (freight, purchase discounts, non-creditable taxes and other adjustments) allocated consistently into the recognized unit cost.
- **Transfers:** Stock transfers carry the current pooled cost and do not recalculate average cost as a new purchase.

Illustrative example:

- Existing inventory: 10 units at ₹500 = ₹5,000.
- New purchase: 10 units at ₹600 = ₹6,000.
- Combined quantity: 20 units.
- Weighted average cost: $\\frac{₹11,000}{20} = ₹550$ per unit.

### 5.7 Sales when recorded stock is zero

The application must allow a sale even when recorded available stock is zero, because the physical item may be on the shelf while the inventory record has not yet been updated.

Required behaviour:

1. Allow the sale to be recorded.
2. Never permit the recorded stock balance to become negative; keep the normal recorded stock balance at zero.
3. Create a linked **pending stock-shortage/discrepancy** record for the quantity sold without recorded stock.
4. Prompt the user to verify and update the inventory record.
5. Require an authorized stock adjustment or documented resolution to close the discrepancy.
6. Preserve the sale and discrepancy audit trails and include unresolved discrepancies in reports.

The system must never silently create stock or hide the discrepancy.

### 5.8 Units of measure and selling by weight

Products may be tracked and sold either by whole-unit count or by fractional weight/volume/length:

- **Quantity precision:** All stock, movement, cost-pool, transfer, count, purchase, sale, return, opening-balance, and gift quantities are stored in **`numeric(18,3)`** (up to 3 decimal places, e.g. `0.001 kg` = `1 g`). Inputs or conversions that exceed 3 decimal places in the canonical base unit are **rejected** (`invalid_quantity_precision`) and never silently truncated.
- **Canonical base unit:** Supported units are `pcs`, `kg`, `g`, `L`, `ml`, `m`, `cm`, `box`, `pack`, and `bag`. Every SKU stores stock ledger quantities, pooled weighted-average cost, and unit prices in its canonical base unit.
- **Dual-unit & metric conversion:** SKUs may optionally configure a `SecondaryUnitOfMeasure` and `SecondaryToBaseFactor` (how many base units equal 1 secondary unit, e.g. `1 bag = 25 kg`). Built-in metric pairs (`kg ↔ g`, `L ↔ ml`, `m ↔ cm`) are automatically available for entry and billing. Converting an entered quantity to the base unit must yield at most 3 decimal places.
- **Rounding rules:** Line subtotals use standard half-up rounding (`Money.Round2`, `MidpointRounding.AwayFromZero`) on `baseQty * unitPrice`. GST splits preserve `cgst + sgst = totalGst` via `TaxEngine`. Pooled weighted-average cost recalculations use exact decimal quantities and round unit costs via `Money.Round2`.
- **Variant overrides & serialized items:** `ProductVariant` inherits `UnitOfMeasure`, `AllowDecimalQty`, `SecondaryUnitOfMeasure`, and `SecondaryToBaseFactor` from `Product` by default, with optional per-variant overrides (e.g. loose vs sealed pack). Serialized products (`IsSerialized = true`) strictly enforce integer-only quantities on both product and variants; enabling decimal quantities on a serialized item is rejected.
- **Manual entry:** Weight-based quantities are entered manually in v1; variable-weight EAN-13 scale barcode parsing is out of scope.

## 6. Sales, billing and payments

### 6.1 Sales workflow

The application must support:

- Selecting products and quantities (via search, browse or barcode scan).
- Applying per-product discounts and bill-level discounts.
- Calculating applicable taxes.
- Selecting or creating a customer.
- Recording amounts received and amounts still due.
- Recording mixed payment methods on a single sale.
- Generating a customer-facing document.
- Printing locally and sharing bills via WhatsApp.

### 6.2 Payment methods

Support at least:

- Cash
- UPI
- Debit card
- Credit card
- Customer credit (udhaar)
- Customer savings redemption
- Combinations of the above on a single invoice

The system must distinguish amount billed, amount received, payment allocation and outstanding amount. A sale may be partially paid, fully paid or partly/fully on customer credit.

### 6.3 GST and document types

The business is GST-registered. The application must support applicable GST and non-GST document workflows without treating a taxable supply as non-taxable.

Required tax capabilities:

- Configurable tax rates per product/item.
- HSN code support.
- CGST, SGST and IGST calculation and reporting.
- Financial-year and per-shop invoice numbering series.
- Tax summaries and compliance-ready reporting exports.

Required document types:

- GST tax invoice
- Bill of supply (where applicable)
- Retail cash memo
- Quotation
- Delivery challan
- Payment receipt
- Credit note
- Debit note

*Pre-production validation:* Final GST treatment, tax rounding rules, document templates and compliance reports must be validated with the business's accountant before production go-live.

### 6.4 Invoice and transaction identifiers

Each customer-facing invoice/document number must be separate from the internal transaction identifier. A financial record must carry, as applicable:

- Human-readable invoice/document number.
- Globally unique internal transaction ID.
- User ID and Device ID.
- Creation timestamp and audit metadata.
- Correlation and operation identifiers linking related API and sync activity.

### 6.5 Returns and exchanges

- A completed sale must never be deleted or overwritten.
- A return must be recorded as a separate sales-return / credit-note transaction linked to the original sale where available.
- Usable returned items are added back to sellable stock; damaged returned items are added to a damaged/non-sellable stock state.
- An exchange is represented as a return plus a separate replacement sale, with any difference payable or refundable recorded explicitly.
- A return without the original bill is permitted only with owner approval, recording the approval and available evidence/details.

### 6.6 Warranty

Warranty information must be retained against the product and the sold unit/customer where applicable. Serial-number registration may be completed after billing, but any warranty registration requiring a serial number must remain pending until the serial number is supplied.

## 7. Customer management and ledger

### 7.1 Customer identity

A customer has one shared identity across the entire business, even when purchasing across different shops. Profile fields include at least:

- Name
- Phone number
- Address
- Optional labels (non-mandatory)

### 7.2 Customer balances by shop and business-wide

- Maintain one customer identity with a consolidated business-wide view of activity and outstanding balance.
- Retain shop-specific transaction and balance attribution.
- Provide filters/grouping by shop alongside a consolidated all-shops view.
- A payment against Shop A reduces Shop A's outstanding without automatically settling Shop B's balance.
- The account view must clearly show which shop generated each debit, credit and payment.

### 7.3 Customer payments and allocation

Support both:

- **Bill-specific payment:** Allocated directly to one or more specific invoices.
- **Account-level payment:** Not initially assigned to a specific bill.

An account-level payment reduces the customer's total outstanding immediately while remaining visible as an unallocated payment until allocated. The UI must support both manual bill-by-bill allocation and an optional **one-tap FIFO (oldest bill first)** allocation action. The original payment is preserved, and any subsequent allocation is recorded as a separate auditable action.

### 7.4 Credit limits

- Support a configurable credit limit per customer.
- **Default breach behaviour:** Warn the user and require owner approval when a new transaction would exceed the credit limit (or when current outstanding already exceeds it).
- Behaviour on breach must be configurable globally and overridable per customer (`WARN_ONLY`, `REQUIRE_OWNER_APPROVAL`, or `HARD_BLOCK`).

### 7.5 Customer ledger and reminders

- Provide a customer-wise ledger and complete transaction history (sales, payments, returns, adjustments and savings-scheme activity) with clear separation between account types.
- Support due dates and **manual one-tap payment reminders** shared via WhatsApp or SMS using pre-filled message templates from the Android device.

## 8. Customer savings scheme

The savings scheme is strictly separate from customer udhaar/credit. A customer may hold both a savings balance and an outstanding credit balance simultaneously.

### 8.1 Deposits, withdrawals and transfers

- Customers can make regular deposits at any shop; deposits are independent of credit balances.
- Deposits accumulate as a customer purchasing balance with no expiry.
- Support deposit history and current balance visibility.
- **Withdrawals** require owner approval.
- **Customer-to-customer savings transfers** require owner approval and must retain a complete audit trail.

### 8.2 Accounting treatment

A savings deposit is a cash/collection receipt and **not sales revenue or profit**. It creates a **customer savings liability**.

When savings are redeemed for a purchase:

- Reduce the customer's savings liability by the redeemed amount.
- Record the sale and its revenue/tax treatment normally.
- Record any additional amount paid by the customer.

### 8.3 Benefits and adjustments

The scheme must support:

- The agreed **5% customer discount benefit**, which is **non-stackable** with other discounts by default (overridable by owner configuration/approval).
- Special prices on selected products.
- Gifts with purchases and gifts on special occasions (including occasions without a purchase).
- Full tracking of deposits, redemptions, withdrawals, transfers, bonuses, discounts and gifts.
- Optional settlement/merging of savings against customer udhaar, recorded as an explicit, owner-approved, auditable settlement transaction rather than an invisible balance edit.

## 9. Suppliers and purchases

### 9.1 Supplier profile

Maintain supplier records and a supplier-wise account/ledger, including contact details and full transaction history.

### 9.2 Purchase records

A purchase record includes, as applicable:

- Supplier, purchase date and supplier invoice/reference details.
- Document classification (e.g., `INVOICED` vs. `UNBILLED / NO_FORMAL_INVOICE`, without bypassing legal/GST obligations).
- Product/variant, quantity, unit rate and line total.
- Tax, freight, purchase discounts and other landed-cost adjustments.
- Total purchase value, amount paid and outstanding amount.
- Receiving location.
- Attached invoice photo or PDF.

### 9.3 Supplier credit and payments

- Support credit purchases and partial payments.
- Maintain supplier outstanding balances and ledger history.
- Workers may record payments made to suppliers with full payment method, date, amount, account used, supplier and user/device attribution.
- **Approval/verification control:** Worker-recorded supplier payments follow a configurable owner-approval/verification threshold (mirroring expense approval controls).
- Purchase returns must reduce the supplier payable through a separate auditable transaction.

### 9.4 Purchase documents and future extraction

- Preserve purchase invoice photographs or PDFs in object storage.
- Support later OCR/AI-assisted extraction as an optional phase; extracted values must always be reviewed and confirmed by an authorized user before posting.

## 10. Collection management (wasooli)

### 10.1 Assignments

Owners can assign a list of customers to a worker for collection visits, optionally including a target or assigned amount.

### 10.2 Worker view

For assigned customers, workers can view:

- Customer name, phone number and address.
- Outstanding amount and assigned collection target.
- Previous payments and collection history.

Workers may access customers across shops according to their permissions.

### 10.3 Collection and worker-held cash

- Record collections made by a worker against the customer and relevant shop/account.
- Track cash held by each worker separately from shop cash.
- Allow workers to declare/submit collections and later deposit cash at a shop, with owner/authorized verification of the deposited amount.
- If a worker declares ₹1,500 collected but deposits ₹1,000, the remaining ₹500 stays as **worker cash-in-hand** until reconciled.
- Support direct owner entry when a worker physically hands over cash without having entered the collection in the app.
- Preserve full declaration, deposit, verification and reconciliation history.

Reports must clearly label these as recorded/declared collections, as software cannot detect undeclared physical cash.

## 11. Expenses and employee advances

### 11.1 Business expenses

Track business expenses only (e.g., shop rent, electricity/utilities, employee salary, miscellaneous and owner-configured categories). Each entry captures amount, category, date, payment method/account, shop/location, user/device and optional notes or receipt attachment.

### 11.2 Expense approvals

- Owners configure expense approval thresholds.
- Workers can enter expenses within their permitted limit; expenses above the threshold require owner approval before posting.
- Approval/rejection decisions and reasons must be auditable.

### 11.3 Employee advances and loans

- Track salary advances and employee loans, including disbursement, outstanding balance, partial repayments, salary deductions and multiple advances/loans per employee.
- **Approval control:** Employee advances and loans require **owner-only approval**.
- Accounting treatment must distinguish the advance/receivable from later salary expense and repayment so it is never double-counted as an expense.

## 12. Cash, financial accounts and reconciliation

### 12.1 Account types

Maintain separate financial accounts/ledgers for at least:

- Cash at each shop
- Cash held by each collection worker
- Bank accounts
- UPI accounts
- Card settlement / clearing accounts
- Pending-verification clearing state (for unverified offline UPI/card payments)
- Supplier payables
- Customer savings liabilities

Every payment must identify the account from which money was received or paid.

### 12.2 Internal transfers

A transfer of cash between shops or between business-controlled accounts must be recorded as a linked, auditable **internal transfer**, never as income or expense.

### 12.3 Opening and closing cash

Each shop supports a daily cash opening and closing process. The system calculates expected closing cash from opening cash and recorded cash movements:

| Particular | Amount |
| --- | ---: |
| Opening cash | ₹10,000 |
| Cash sales | +₹5,000 |
| Customer payments | +₹2,000 |
| Expenses | −₹1,000 |
| Bank deposit | −₹3,000 |
| Expected closing cash | ₹13,000 |

- **Closing controls:** Workers may enter actual counted cash and submit the daily closing. Any discrepancy between expected and counted cash requires an explanation and **owner approval**.
- **Reopening:** Only an **owner** can reopen a closed shop day, and the reopening action must be audited with a reason.

### 12.4 Financial transaction integrity

- All financial transactions carry globally unique internal IDs.
- Completed financial transactions are immutable and never silently edited or deleted.
- Corrections use linked reversal, replacement, adjustment or allocation transactions.
- Preserve user, device, timestamp, reason and links to affected records.
- Multi-record financial postings must commit atomically.

## 13. Opening balances and migration

A guided setup/migration workflow is required for initial onboarding, capturing:

- Business details, locations, users/owners and initial devices.
- Suppliers, customers and their opening outstanding balances.
- Customer savings balances/liabilities.
- Inventory quantities and opening weighted-average costs by location.
- Cash balances at each shop, worker-held cash, and bank/UPI/card opening balances.

Support manual entry and Excel/CSV import with validation, duplicate detection and an opening-balance reconciliation report. Opening balances must be recorded as explicit migration entries with balancing opening-equity treatment, not fabricated historical sales or purchases.

## 14. Reports and dashboards

### 14.1 Priority reports

- Daily sales
- Monthly sales
- Customer outstanding
- Complete business ledger

### 14.2 Additional reports

- Shop-wise and consolidated sales; sales by product/category and date range.
- Discounts, returns and GST/tax summaries.
- Stock on hand by product and location, low stock, damaged stock, stock adjustments, unresolved stock shortages and inventory valuation.
- Customer ledger and ageing/due reports.
- Supplier ledger and outstanding balances.
- Savings scheme deposits, liabilities, redemptions and transfers.
- Worker-wise collections, deposits and cash-in-hand.
- Expenses by category/shop/date; employee advances and loan balances.
- Cash, bank, UPI, card and pending-verification clearing balances; internal transfers.
- Profit calculation support using weighted-average purchase cost, selling price, discounts, sales returns, purchase returns and expenses.

Reports must clearly distinguish sales revenue, customer payments, savings deposits, loans/advances and internal transfers.

### 14.3 Day-end shop closing report

Generate a day-end closing report per shop containing:

- Opening cash, sales, returns, cash/UPI/card collections, credit given and customer payments received.
- Expenses, supplier payments, worker cash held/received/deposited, bank deposits and internal transfers.
- Expected closing cash, actual counted closing cash, cash discrepancies and pending stock discrepancies.

## 15. User interface and localization

- **First client:** Android application built with Kotlin and Jetpack Compose.
- **Languages:** English (primary), with **Hindi**, **Hinglish** and **Urdu** as selectable UI locales. Store canonical business data in a language-neutral format and localize presentation separately.
- **Usability:** Optimized for fast billing and collections during busy shop hours.
- **Operational visibility:** Surface pending approvals, unallocated payments, missing serial numbers, pending UPI/card verifications, cash differences and stock discrepancies prominently.
- **Document output:** Local wireless bill printing (Bluetooth / Wi-Fi LAN) and WhatsApp sharing.

## 16. Architecture and technology stack

### 16.1 Confirmed technology stack

The architecture is **cloud-first, API-first and centrally authoritative**:

| Layer | Technology | Role / notes |
| --- | --- | --- |
| Android application | Kotlin + Jetpack Compose | Primary client |
| Android local database | Room / SQLite | Local cache, drafts and durable transactional outbox |
| Background synchronization | WorkManager | Durable background retries; immediate foreground sync when online |
| Backend API | ASP.NET Core | Central business rules, authorization, accounting and sync API |
| Cloud database | PostgreSQL | Authoritative shared relational database (hosting provider selected at deployment) |
| API contract | REST API with versioned OpenAPI | Shared contract for Android and future web/desktop clients |
| Real-time updates | WebSockets or Server-Sent Events (SSE) | Push refreshes to connected devices after server commits |
| File/document storage | S3-compatible object storage | Invoice images, attachments and generated PDFs (provider selected at deployment) |
| Future desktop/web client | Separate web frontend | Consumes the same backend API; no direct database access |

Hosting providers and service tiers must be evaluated for quotas, connection limits, transaction support, backup/recovery, regional availability and pricing rather than relying indefinitely on free tiers.

### 16.2 Cloud-first source of truth and equal clients

- No owner phone or shop device is a master database; all authorized devices are equal clients.
- The cloud PostgreSQL database is the single authoritative source of truth.
- Android Room databases store cached reference data, drafts and queued operations so the UI stays responsive during outages. Locally queued operations are provisional until accepted and committed by the backend.

### 16.3 API-first rule

- Clients never connect directly to PostgreSQL.
- All remote data access goes through the authenticated ASP.NET Core API.
- Business rules, validation, permissions and financial posting logic live in backend domain services.
- Maintain a versioned OpenAPI specification and a consistent API error-response format.

### 16.4 Database design principles

- Relational modelling with foreign keys and unique constraints.
- Atomic database transactions for multi-record financial and inventory postings.
- Immutable financial/stock events with separate audit history.
- Consistent UTC timestamp storage with explicit device-local display timezone handling.
- Versioned database migrations with tested rollback/recovery procedures.

## 17. Cloud-first operation, offline transaction queue and synchronization

### 17.1 Operating model

- **Cloud-first:** When online, transactions are submitted to the central API and validated/posted by the backend.
- **Multi-device awareness:** Devices in the same shop must not assume cached stock, balances, credit limits or permissions are current.
- **Graceful outage handling:** When offline, the UI stays responsive, displays a persistent **Offline** status chip, allows viewing cached data (with last-synced timestamps) and queues permitted transactions locally.
- **Automatic recovery:** When connectivity returns, the app automatically synchronizes queued operations and shows progress, remaining count, errors and completion.

### 17.2 Local transaction queue and state model

Every offline-capable operation is saved durably in Room alongside its outbox entry in a **single local database transaction**, surviving app restarts and device reboots.

Required operation states:

| State | Meaning |
| --- | --- |
| `DRAFT` | Work in progress; not yet submitted to the queue. |
| `PENDING_SYNC` | Saved locally and waiting for the central API; not yet server-confirmed. |
| `SYNCING` | Upload/processing attempt in progress. |
| `SYNCED` | Accepted and committed by the backend; server IDs/confirmation stored locally. |
| `NEEDS_ATTENTION` | Backend/sync detected a business conflict or decision requiring user/owner action. |
| `FAILED` | Permanent technical or validation failure; cannot be retried unchanged. Reason is visible. |

Queued transactions are never silently discarded. Retries preserve the original operation ID.

### 17.3 Offline status, printing and user experience

Expose connection and sync state globally across the app: **Online**, **Offline**, **Syncing** (with count), **Pending sync**, **Needs attention**, and **All synced** (clarifying that upload completion is distinct from UPI/card payment verification).

Provide a dedicated **Sync Queue** screen showing operation type, amount/reference, creation time, shop, user/device, sync status, payment-verification status, last attempt, actionable error reason and a manual **Sync Now** button.

**Offline printing and invoice numbering:**

- Offline sales must produce a usable customer-facing printed document immediately via a locally reachable wireless printer (Bluetooth or Wi-Fi/LAN) without internet access.
- Use **pre-allocated or shop/device-scoped collision-free invoice number ranges** so printed offline bills carry permanent, unique numbers that never silently change after being handed to the customer.
- *Pre-production validation:* Confirm GST compliance of offline-issued invoice numbering with the accountant before production use.
- WhatsApp sharing requires internet connectivity; the app retains the document for sharing once online (and after server confirmation where required).

### 17.4 Synchronization triggers and processing

Sync triggers:

1. Immediately after saving an operation while online.
2. Immediately when connectivity returns while the app is active.
3. Durable background retry via WorkManager.
4. Periodic background sync fallback.
5. Manual **Sync Now** action.

The sync engine must submit stable operation IDs and idempotency keys, use bounded exponential backoff with jitter for transient errors, preserve dependency order (e.g., new customer before their sale), avoid blocking the UI, store server responses/IDs upon acceptance and never loop endlessly on permanent validation errors.

### 17.5 Server validation and transaction integrity

- The backend revalidates authentication, current permissions, approval rules, pricing/tax rules, stock availability and balances when each queued operation arrives.
- If rules or permissions changed while offline, the server decision is authoritative; non-compliant operations move to `NEEDS_ATTENTION` or `FAILED` with a clear reason rather than being silently posted or deleted.
- Idempotency keys and unique constraints prevent duplicate posting on retry.
- Client operation IDs, server transaction IDs, invoice numbers and API correlation IDs are stored distinctly and linked.

### 17.6 Conflict handling and stock safety

- Financial transactions never use last-write-wins; corrections use linked auditable transactions.
- Concurrent edits to customer/product/profile records use optimistic concurrency/versioning with an explicit conflict-resolution path.
- **Same-customer / same-product duplicate detection:** If two offline transactions from separate devices in the same shop contain the same product for the same customer, flag a suspected duplicate/stock conflict and require manual owner resolution without auto-merging or deleting either record.
- **General stock safety:** If synchronization reveals stock was consumed by another transaction, preserve the genuine sale, keep recorded stock at zero (never negative), create a linked pending stock-shortage discrepancy and route conflicts requiring owner action to `NEEDS_ATTENTION`.
- Offline stock displays must show last-synced time and present local queued movements as pending activity, not confirmed central stock.

### 17.7 Offline transaction scope and payment verification

All major operational transactions are capturable offline and queued for server validation/posting:

| Operation | Offline capability |
| --- | --- |
| View cached catalogue/prices \& customer/supplier ledgers | Allowed; display last-synced freshness indicator. |
| Sales | Save locally and print immediately using collision-free numbering. |
| Customer payments | Record and queue with method, amount, user/device, time and reference. |
| Purchases \& purchase receipts | Capture and queue; stock impact remains provisional until synced. |
| Business expenses | Capture and queue with user attribution and approval metadata. |
| Wasooli / customer collections | Capture and queue collection declarations and cash/payment details. |
| Sales returns \& exchanges | Capture and queue, linked to original sale where available. |
| Supplier payments | Capture and queue with payment method and reference details. |
| Stock transfers | Capture and queue dispatch/receipt events; central stock updates on server acceptance. |

Owner approvals, permission changes, device management and consolidated live reports remain **online-only**.

#### Offline UPI and card payment verification

- Workers may record customer **UPI** or **card** payments during an app connectivity outage (e.g., when the customer's phone or card terminal has connectivity).
- Both offline UPI and offline card payments are tagged with a separate payment-verification status: **`PENDING_VERIFICATION`**. Syncing the transaction record (`SYNCED`) does not mean the payment is `VERIFIED`.
- Capture available verification details at entry: amount, timestamp, shop, worker/device, payment reference/UTR/RRN/terminal approval code and masked payer/card details where applicable.
- Once online, verify against authoritative merchant-side evidence (provider API/webhook/status lookup where available, or manual reconciliation by an authorized owner/manager against the merchant UPI app, card settlement batch or bank statement). Record verification evidence, verifier and timestamp.
- Until verified, track these amounts in a pending-verification clearing state distinct from confirmed bank/UPI/card receipts. Mismatches, missing settlements or reversals must raise a visible exception for owner review.

### 17.8 Configurable offline queue limits

- Owners can configure offline queue limits across dimensions such as total pending transaction value, pending transaction count, duration spent offline and scope (shop, device or worker).
- The app displays current queue usage and warns users before thresholds are reached.
- Reaching a hard limit prevents starting new offline transactions where possible and explains the escalation path.
- If a real-world transaction has already occurred when a limit is hit, provide a controlled **owner-review exception path** to preserve the record with clear attribution and limit-breach logging.
- Locally cached limits are provisional and revalidated by the backend on sync without silently deleting queued work.

## 18. Security, encryption and device management

### 18.1 Authentication and authorization

- Authenticate every API client and enforce role/permission checks on the backend.
- Support multiple owners with equal baseline permissions and configurable worker permissions.
- Audit all login/session and privileged actions.

### 18.2 Device enrollment and revocation

- New devices require approval from an existing owner before joining the business.
- Owners can revoke a lost or compromised device immediately from another authorized device, blocking future API access and sync.
- Audit all enrollment and revocation events. Document that revocation cannot guarantee deletion of data or exported backups already copied to the device.
- Owners may delete stale non-active device records (`Pending`, `Rejected`, or `Revoked`) online to clean up duplicate entries; `Approved` devices must be revoked first and the current device cannot be deleted. Deletion writes a `device.deleted` audit log entry with the full device snapshot and revokes any remaining refresh tokens for that device identifier. Deleting a `Revoked` record removes its permanent block so that identifier would re-enter as `Pending` and still require owner approval before signing in.

### 18.3 Hybrid encryption approach

- Use TLS for all data in transit.
- Encrypt local application data, local backups and full business backups.
- Encrypt sensitive documents/attachments client-side where appropriate.
- Keep structured financial records backend-readable so shared accounting, search and reporting function properly (this is hybrid encryption, not blanket E2EE).
- Define key generation, storage, backup, recovery, rotation and revocation procedures prior to production. Never log secrets, keys, passwords or tokens.

## 19. Backups, exports and restoration

- **Schedules:** Automated daily and weekly encrypted full business backups.
- **Distribution:** Export/distribute encrypted backup copies to all owners' devices with explicit key-recovery and revocation handling.
- **Exports:** CSV/Excel data exports, PDF financial reports and retention of original invoice/document archives.
- **Verification:** Include integrity checks, timestamps, schema version metadata and periodic tested restore exercises.

## 20. Logging, diagnostics and observability

### 20.1 Correlation and operation IDs

- Every API request carries a unique **correlation ID**, returned to the client (including in error responses) and written to all related backend logs.
- Offline operations carry a client-generated **operation ID**, linked to the server correlation ID upon synchronization.

### 20.2 Structured logs

Emit structured JSON logs containing timestamp, severity, correlation ID, operation ID, user ID, device ID, app/backend version, module/action, API endpoint/method, HTTP/application error code, exception/stack trace and sync state/retry count.

### 20.3 Required diagnostic categories

- API exceptions, failed requests and slow API/database operations.
- Database errors and transaction rollbacks.
- Sync failures, retries and conflicts.
- Authentication failures, device revocations and authorization denials.
- Android crashes, unhandled exceptions and failed business operations.

### 20.4 Logging reliability, privacy and dashboard

- A logging failure must never block or corrupt a valid financial transaction.
- Retain critical local errors while offline and upload them when connectivity returns.
- Never log passwords, tokens, keys or full payment credentials.
- Provide an owner/developer diagnostic view (searchable by correlation ID, operation ID, device, user, module, severity and time range) with log export capability.

## 21. Optional invoice OCR/AI module (later phase)

Developed after the core application; core operations must not depend on AI/OCR.

- **Workflow:** Capture/import supplier invoice image/PDF → preserve original → run on-device OCR/AI extraction where feasible → match extracted lines to catalogue variants and flag uncertain matches → present review/edit screen → require authorized human confirmation before creating purchase, stock and supplier-ledger transactions.
- **Hardware note:** Target devices (Snapdragon 8 Elite / 8 Elite Gen 5 with 12 GB RAM) may leverage Android-supported on-device runtimes (e.g., ML Kit, LiteRT or NPU paths), subject to device verification prior to implementation.

## 22. Non-functional requirements

### 22.1 Target scale and performance

- **Target scale:** 2–5 shops, up to 10 simultaneous Android devices, \~5,000 SKUs/variants, \~300–500 bills/day.
- **Responsiveness:** Common local workflows (billing, catalogue search, ledger viewing) must remain responsive using the local Room database without blocking on server round trips for every interaction.
- Monitor API, sync and reporting performance against target scale before production rollout.

### 22.2 Reliability and availability

- No always-on local server at business premises; cloud services are the shared backend.
- Zero silent loss or duplication of financial transactions; atomic multi-record commits and idempotent API writes.
- Graceful handling of temporary internet outages with clear offline/sync indicators.

### 22.3 Maintainability

- Versioned OpenAPI contract and versioned database migrations.
- Domain-separated backend modules; no business rules locked inside UI-only code.
- Automated tests covering financial calculations, permissions, sync idempotency, weighted-average costing and accounting flows.

## 23. Core business invariants

1. A completed financial transaction is never silently deleted or overwritten.
2. Corrections use linked reversal, replacement, adjustment or allocation records.
3. A retry must never duplicate a sale, purchase, payment or transfer.
4. A shop-to-shop or internal account transfer is never income or expense.
5. Customer savings deposits are liabilities, not sales revenue.
6. Customer savings redemption reduces the savings liability and applies to a normally recorded sale.
7. Customer udhaar and customer savings remain separate balances unless an explicit, owner-approved settlement is recorded.
8. Supplier returns reduce supplier payable through an auditable transaction.
9. Stock transfers preserve inventory cost and do not create profit or loss.
10. Inventory valuation uses business-wide pooled weighted-average cost.
11. Recorded inventory must never go negative.
12. An out-of-stock sale creates a pending discrepancy rather than silently creating inventory.
13. A sale's actual price, tax and discounts remain as originally recorded regardless of later catalogue changes.
14. Worker permissions and approval requirements are enforced by the backend.
15. Every important operation is attributable to a user and device.
16. Cash received is not automatically revenue; every receipt is classified accurately.
17. Log/diagnostic failures must never corrupt or block a valid financial transaction.
18. The central cloud PostgreSQL database is the authoritative shared business record.
19. A locally queued operation is never represented as server-confirmed until the API acknowledges a committed transaction.
20. Every queued operation has a stable unique operation ID and retries are idempotent.
21. Local queue persistence survives app restart and device reboot.
22. Multiple devices never assume cached stock or balances represent the latest central state.
23. The UI remains responsive during outages and clearly discloses offline, pending-sync and pending-verification states.

## 24. High-level acceptance criteria

The initial production release is complete when the following are demonstrated:

### Sales and finance

- Mixed payment sales (cash, UPI, card, savings redemption, customer credit) post accurately.
- Partial payments create accurate shop-attributed and consolidated customer balances.
- Account-level payments remain unallocated until manually or FIFO-allocated without duplicating receipts.
- Sales returns and exchanges preserve original sales and update stock/balances accurately; no-bill returns require owner approval.
- Savings deposits increase cash/collection and savings liability (not revenue); redemptions reduce liability against normal sales; withdrawals and transfers require owner approval.
- Internal transfers never appear as income or expense.

### Inventory

- Purchases with varying rates and optional landed-cost adjustments recalculate pooled weighted-average cost accurately.
- Warehouse-to-shop and shop-to-shop transfers track dispatch, in-transit, receipt and discrepancies while preserving cost.
- Out-of-stock sales succeed with zero recorded stock (never negative) and generate auditable pending discrepancies.
- Damaged returns stay out of sellable stock; serialized items support deferred serial/warranty registration.

### Permissions and operations

- Workers access all shops within configured permissions, sell down to `minimum_selling_price`, and trigger owner approval for lower prices, excess discounts, credit-limit breaches, above-threshold expenses/supplier payments, cash discrepancies and completed-sale corrections.
- Only owners can approve employee advances/loans, reopen closed shop days, approve new devices and revoke lost devices.

### Cloud-first, offline queue and sync

- Online multi-device operations in the same shop validate and post through the central API and push refreshes to connected devices.
- Offline outages keep the UI responsive with a persistent Offline indicator; all supported transaction categories queue atomically in Room and survive restarts/reboots.
- Offline sales print immediately to a local wireless printer with collision-free invoice numbers; WhatsApp sharing queues until online.
- Offline UPI and card payments remain `PENDING_VERIFICATION` after sync until verified against merchant-side evidence or manually reconciled.
- Configurable queue limits warn users and provide a controlled owner-review exception path for real-world transactions.
- Same-product/same-customer offline duplicates in the same shop flag for manual owner resolution; general stock collisions follow stock-safety rules without silent data loss.
- Retries are idempotent; permanent failures surface actionable reasons without silently discarding data.

### Reporting, diagnostics and recovery

- Daily/monthly sales, customer outstanding, complete ledger and day-end shop closing reports reconcile to underlying transactions.
- Opening balances import and reconcile cleanly.
- Daily/weekly encrypted backups distribute to owners' devices and pass a verified restore test.
- Failed API operations return correlation IDs searchable in structured diagnostic logs.

## 25. Implementation sequence

### Phase 1 — Foundations

- Domain model, relational PostgreSQL schema and migrations.
- Authentication, owner/worker roles, editable permissions and device enrollment/revocation.
- ASP.NET Core API conventions, OpenAPI contract, error handling, correlation IDs, structured logs and audit framework.
- Android Room cache, durable transactional outbox, operation states, persistent online/offline/sync UI, idempotent writes and retry engine.

### Phase 2 — Core catalogue and inventory

- Locations, categories, products, variants, dynamic attributes, pricing and barcodes.
- Warehouse and shop-level stock ledgers, transfers (dispatch/in-transit/receipt/discrepancy), purchases and pooled weighted-average costing with landed-cost support.
- Adjustments, physical counts, damaged stock, zero-stock discrepancy workflow and serial/warranty tracking.

### Phase 3 — Sales and customer accounting

- Shared customer profiles, shop-attributed and consolidated ledgers, unallocated/FIFO payment allocation and credit-limit controls.
- Sales, mixed payments, discounts, collision-free offline numbering, local wireless printing, returns/exchanges and GST documents (after accountant validation).

### Phase 4 — Suppliers, collections and expenses

- Supplier ledger, purchases, purchase returns and threshold-controlled supplier payments.
- Wasooli assignments, collections, worker cash-in-hand and deposit verification.
- Business expenses with approval thresholds and owner-approved employee advances/loans.

### Phase 5 — Savings scheme and cash management

- Customer savings ledger, 5% non-stackable discount, gifts, owner-approved withdrawals/transfers and udhaar settlements.
- Cash, bank, UPI, card and pending-verification clearing accounts, internal transfers and daily shop opening/closing with owner discrepancy approval and reopen controls.

### Phase 6 — Migration, reporting and recovery

- Opening-balance wizard and CSV/Excel import.
- Priority and operational reports, day-end closing reports and PDF/spreadsheet exports.
- Encrypted daily/weekly backups, owner-device distribution and verified restore testing.

### Phase 7 — Android UI parity and hardening

- Complete Android UI parity across all user-facing backend modules (Waves 0–D: navigation hub, cash/daily close, owner approvals, expenses, suppliers/purchases/returns, transfers, warranties/categories, wasooli, savings, employee advances, reports/exports, opening balances/imports, admin/diagnostics/documents/liabilities/key management).
- End-to-end offline queue, multi-device concurrency, stock-conflict and security/key-recovery testing.
- Load validation against target scale (2–5 shops, up to 10 devices, \~5,000 SKUs, \~300–500 bills/day).

### Post-pilot — Future clients and optional modules

- Web/desktop client (Angular `frontend/`) consuming the same API (deferred until Android Phase 7 and pilot are complete).
- Optional on-device OCR/AI invoice-assistance module.

## 26. Terminology

| Term | Meaning |
| --- | --- |
| Owner | Full-permission business owner account; multiple owners share equal baseline permissions. |
| Worker | User with configurable, restricted permissions across all shops. |
| Location | A shop, central warehouse/godown, home storage point or other inventory location. |
| Product variant / SKU | A specific sellable product configuration (e.g., brand, model, capacity). |
| Serialized unit | An individual physical item tracked by serial number. |
| Udhaar | Customer credit/outstanding arising from sales. |
| Savings scheme | Customer deposits held as a liability and redeemable against purchases under scheme rules. |
| Wasooli | Customer collection assignments, worker collections and cash reconciliation. |
| Pending stock discrepancy | Unresolved shortage created when a sale occurs with zero recorded stock. |
| Correlation ID | Identifier connecting one API request to all related backend diagnostic logs. |
| Operation ID | Stable identifier for a client-side business operation, including offline operations and retries. |
| Idempotency | Guarantee that repeating the same write request never creates a duplicate business transaction. |
| Cloud-first | Online API/backend posting is the normal operating path; the cloud database is authoritative. |
| Transaction outbox | Durable local queue of operations saved on a device awaiting server synchronization. |
| Pending sync | Saved locally but not yet accepted/committed by the central backend. |
| Synced | Acknowledged by the backend as committed; server identifiers are stored locally. |
| Pending payment verification | Offline UPI/card payment recorded locally, awaiting confirmation against merchant-side evidence. |
| In-transit stock | Stock dispatched from a source location but not yet confirmed received at the destination. |
