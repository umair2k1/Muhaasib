# Android UI/UX Audit Screenshots

Captured on **OnePlus CPH2723 (Android 17.0, `1080×2344`)** via T3 Code Device panel (`agent-device`) on **2026-12-26**.

> **Note on installed APK vs `HEAD`:** The APK installed on the test device predates PR `#119` (Wave D `#94`: `AdminAccess`, `Diagnostics`, `Documents`, `Liabilities`, `KeyManagement`) and PR `#125` (`#121`: decimal quantities / UoM). As a result, `Diagnostics` appears as a disabled `"Wave D"` card on `More`, and `POS` / `Inventory` / `Reports` surface raw JSON parse errors (`$.items[0].stockQty: 9.000`, `$.topSellingItems[0].totalQtySold: 1.000`) against the updated server. Those 5 `#94` screens and `LoginScreen` (skipped on-device to preserve the active authenticated session) were audited directly from source code.

## Screenshot Index (27 captures)

| File | Screen / State | Key Observations |
| --- | --- | --- |
| [`01-pos.png`](./01-pos.png) | POS (empty cart) | `"Ne\nw"` vertical button wrap; 3-line search placeholder; double stacked status bars; TopAppBar wraps to 2 lines; `Syncing...` paired with `CloudDone` icon |
| [`01b-pos-error-state.png`](./01b-pos-error-state.png) | POS (sync error banner) | Raw JSON parser exception offset/path leaked straight onto user-facing card |
| [`01c-pos-with-cart.png`](./01c-pos-with-cart.png) | POS (1 item in cart) | `"Current Bill (1 items)"` pluralization bug; `"Amount Paid Now\n(₹)"` taller than `"Invoice Discount (₹)"`; `"Complete Sale"` CTA pushed below fold even with 1 item |
| [`01d-pos-checkout-panel.png`](./01d-pos-checkout-panel.png) | POS (scrolled checkout) | Shows `Complete Sale (₹8,500.00)` requiring scroll; `-`/`+` buttons lack accessibility labels |
| [`02-sync-queue.png`](./02-sync-queue.png) | Sync Queue | `Online \| Queue` bar still shown *inside* Queue screen; no bottom-nav active state; raw `SYNCED` / `PENDING_VERIFICATION` enum copy |
| [`03-inventory-products.png`](./03-inventory-products.png) | Inventory — Stock | 3 stacked status/action banners + error card push product card off-screen (~70% chrome); unspaced `InStock` chip; FilterChips abused as tab bar |
| [`03b-inventory-catalogue.png`](./03b-inventory-catalogue.png) | Inventory — Catalogue | Developer jargon `"multi-device awareness"` banner; cramped icon actions |
| [`03c-inventory-categories.png`](./03c-inventory-categories.png) | Inventory — Categories | Stacked chrome leaves almost no list space; plain-text empty state |
| [`04-ledger-customers.png`](./04-ledger-customers.png) | Ledger — Customers | Double navigation strip (`TabRow` + `FilterChip` tabs); no avatars/initials, no receivable summary KPI |
| [`04b-ledger-overdue.png`](./04b-ledger-overdue.png) | Ledger — Overdue Bills | Plain-text empty state; stacked status + double tabs + filter rows |
| [`05-ledger-sales.png`](./05-ledger-sales.png) | Ledger — Sales | `"Active • Due: ₹0.00"` jargon instead of semantic `Paid`/`Due` pill; no date/time on invoice card |
| [`06-more-top.png`](./06-more-top.png) | More — Top | `"Owner (Owner)"` duplicate label; identical floating cards with zero M3 Expressive grouped containers |
| [`06b-more-middle.png`](./06b-more-middle.png) | More — Middle | Uniform muted blue icon squares with zero color/priority differentiation |
| [`06c-more-bottom.png`](./06c-more-bottom.png) | More — Bottom | Disabled `"Wave D"` badge on `Diagnostics` (pre-`#94` APK) |
| [`07-cash.png`](./07-cash.png) | Cash & Daily Close | Duplicate screen title (`Cash & Daily Close` twice); bare plain-text empty state |
| [`08-expenses.png`](./08-expenses.png) | Expenses | Good summary card (`Dec 2026 Expenses`), undermined by raw ISO date chip (`2026-12-01 to 2026-12-26`), clipped border, and duplicate shop chip |
| [`09-approvals.png`](./09-approvals.png) | Approvals Inbox | Duplicate title (`Approvals Inbox` twice); clipped 5th chip sliver at right edge; bare empty state |
| [`10-suppliers-purchases.png`](./10-suppliers-purchases.png) | Suppliers & Purchases | TopAppBar wraps onto 2 lines; unlabelled edit/payment icon buttons; no balance/phone metadata |
| [`11-transfers.png`](./11-transfers.png) | Stock Transfers | Clipped `"Rec..."` chip; mixes scope & direction filters; accounting jargon `"Preserves pooled unit cost — zero P&L impact."` |
| [`12-warranties.png`](./12-warranties.png) | Warranties & Serials | Bare spinner in empty void (no skeleton/wavy loader); 2-line wrapped search placeholder; double filter chip rows |
| [`13-wasooli.png`](./13-wasooli.png) | Wasooli Collections | Clipped `"Cash &"` tab and `"Ca"` chip next to `+ Assign`; awkward `"Owner"` chip; bare loading spinner |
| [`14-savings.png`](./14-savings.png) | Customer Savings | Orphaned bullet wrap (`"5% Benefit Discount •\nNon-stackable"`); clipped `"Policy & Pric..."` tab; 2-line search field; jargon `(Liability)` / `(Separate)` |
| [`15-employee-advances.png`](./15-employee-advances.png) | Employee Advances | 12+ chips/dropdowns eat 65% of viewport; verbose accounting banner; unaligned summary values; FAB overlaps empty-state text |
| [`16-reports.png`](./16-reports.png) | Reports & Exports | Clipped `"Ex..."` tab; raw JSON error; duplicate `"Jafar Nagar Branch"` row; raw ISO date `"2026-12-26"`; zero charts/visuals |
| [`17-opening-balances.png`](./17-opening-balances.png) | Opening Balances & Imports | **Missing TopAppBar Back button** (`OPENING_BALANCES` missing from `isDetailRoute` in `MainActivity.kt`); clipped wizard chips; 13 AssistChips used as KPI counters |
| [`18-settings-account.png`](./18-settings-account.png) | Settings & Account (top) | Raw HTTP header `"Switch Location (X-Branch-Id)"` and `"Local Encryption (Keystore & SQLCipher)"` / `"SQLCipher DEK Wrapped"` leaked to users; raw UUID; no Dark Mode toggle |
| [`18b-settings-bottom.png`](./18b-settings-bottom.png) | Settings & Account (bottom) | Raw UUIDs & `"Other (erify-device)"` truncation bug; uniform gray status chips for Approved/Rejected/Revoked; loud solid-red Sign Out button |
