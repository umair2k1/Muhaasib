# Backend ↔ Android Parity Matrix

This document tracks exact parity between the ASP.NET Core backend controllers (`backend/src/Muhaasib.Api/Controllers`) and the primary Android client (`android/`).

Re-run the live checker anytime:

```bash
python3 tools/check_android_parity.py
```

## Snapshot Summary

* **Total backend controllers:** 38 (332 HTTP endpoints across `api/*`)
* **User-facing controllers wired on Android:** 34 / 34 (`100.0%`) — 34 generated, 0 hand-written user-facing wrappers, 0 missing
* **Unwired user-facing endpoints:** 0
* **System / internal controllers:** 4 (`Manifest`, `OfflineSync`, `Platform`, `Realtime`) — no standalone screen required
* **OpenAPI contract:** `frontend/src/app/core/api/openapi.json` → Kotlin Retrofit client (`com.muhaasib.app.api.generated.apis.*`)

> **Why they drifted:** Most Phase 2–5 backend issues were scoped as `profiles: ["backend"]` only, while the Angular `frontend/` web client is deferred to **post-pilot**. Android UI parity (`#82`–`#94`) is now **Phase 7** so Android completes before any post-pilot web work.

## Controller-by-Controller Matrix

| Controller | Route | Bucket | Wave | Android Status |
| :--- | :--- | :--- | :--- | :--- |
| `AuthController` | `api/auth` | daily-shop | core | `generated` (`LoginScreen`) |
| `BranchesController` | `api/branches` | owner-setup | core | `generated` (`SettingsAndDevicesScreen`) |
| `CustomersController` | `api/customers` | daily-shop | core | `generated` (`CustomersScreen`) |
| `DevicesController` | `api/devices` | owner-setup | core | `generated` (`SettingsAndDevicesScreen`) |
| `InventoryController` | `api/inventory` | daily-shop | core | `generated` (`InventoryScreen`) |
| `PaymentVerificationsController` | `api/payment-verifications` | daily-shop | core | `generated` (`SyncQueueScreen` — wired in `#18`) |
| `PosController` | `api/pos` | daily-shop | core | `generated` (`PosScreen`) |
| `ProductsController` | `api/products` | daily-shop | core | `generated` (`InventoryScreen`) |
| `SalesController` | `api/sales` | daily-shop | core | `generated` (`SalesScreen`) |
| `SettingsController` | `api/settings` | owner-setup | core | `generated` (`SettingsApi` — migrated in `#82`) |
| `ManifestController` | *(root)* | system | core | `generated` |
| `OfflineSyncController` | `api/sync` | system | core | `generated` (`SyncQueueScreen`) |
| `PlatformController` | `api/tenant` | system | core | `wrapper` |
| `RealtimeController` | `api/realtime` | system | core | `wrapper` (`RealtimeRefreshClient` SSE streaming) |
| `ApprovalsController` | `api/approvals` | daily-shop | wave-a | `generated` (`ApprovalsScreen` — wired in `#84`) |
| `CashController` | `api/cash` | daily-shop | wave-a | `generated` (`CashScreen` — wired in `#83`) |
| `ExpensesController` | `api/expenses` | daily-shop | wave-a | `generated` (`ExpensesScreen` — wired in `#85`) |
| `ExpenseCategoriesController` | `api/expense-categories` | owner-setup | wave-a | `generated` (`ExpensesScreen` — wired in `#85`) |
| `CategoriesController` | `api/categories` | owner-setup | wave-b | `generated` (`InventoryScreen` Categories tab — wired in `#88`) |
| `PurchasesController` | `api/purchases` | daily-shop | wave-b | `generated` (`SuppliersAndPurchasesScreen` — full endpoints wired in `#86`) |
| `SuppliersController` | `api/suppliers` | daily-shop | wave-b | `generated` (`SuppliersAndPurchasesScreen` — wired in `#86`) |
| `SupplierReturnsController` | `api/supplier-returns` | daily-shop | wave-b | `generated` (`SuppliersAndPurchasesScreen` — wired in `#86`) |
| `TransfersController` | `api/inventory/transfers` | daily-shop | wave-b | `generated` (`TransfersScreen` — wired in `#87`) |
| `WarrantiesController` | `api/warranties` | daily-shop | wave-b | `generated` (`WarrantiesScreen` — wired in `#88`) |
| `WasooliController` | `api/wasooli` | daily-shop | wave-c | `generated` (`WasooliScreen` — wired in `#89`) |
| `SavingsController` | `api/savings` | daily-shop | wave-c | `generated` (`SavingsScreen` — wired in `#90`) |
| `EmployeeAdvancesController` | `api/employee-advances` | daily-shop | wave-c | `generated` (`EmployeeAdvancesScreen` — wired in `#91`) |
| `ReportsController` | `api/reports` | daily-shop | wave-d | `generated` (`ReportsScreen` — wired in `#92`) |
| `ExportsController` | `api/exports` | owner-setup | wave-d | `generated` (`ReportsScreen` Exports tab — wired in `#92`) |
| `OpeningBalancesController` | `api/opening-balances` | owner-setup | wave-d | `generated` (`OpeningBalancesScreen` — wired in `#93`) |
| `ImportsController` | `api/imports` | owner-setup | wave-d | `generated` (`OpeningBalancesScreen` Invoice Import tab — wired in `#93`) |
| `UsersController` | `api/users` | owner-setup | wave-d | `generated` (`AdminAccessScreen` — wired in `#94`) |
| `RolesController` | `api/roles` | owner-setup | wave-d | `generated` (`AdminAccessScreen` — wired in `#94`) |
| `LocationTypesController` | `api/location-types` | owner-setup | wave-d | `generated` (`AdminAccessScreen` — wired in `#94`) |
| `DiagnosticsController` | `api/diagnostics` | owner-setup | wave-d | `generated` (`DiagnosticsScreen` — wired in `#94`, paired with `#33`) |
| `DocumentsController` | `api/documents` | owner-setup | wave-d | `generated` (`DocumentsScreen` — wired in `#94`) |
| `KeyManagementController` | `api/security/keys` | owner-setup | wave-d | `generated` (`KeyManagementScreen` — wired in `#94`) |
| `LiabilitiesController` | `api/liabilities` | owner-setup | wave-d | `generated` (`LiabilitiesScreen` — wired in `#94`) |

## Keeping Backend & Android in Sync Going Forward

1. **GitHub issues are the source of truth.** Every new API feature issue must either include its Android client task or explicitly state `no-android-ui: <reason>`.
2. **Generated client first.** Prefer `com.muhaasib.app.api.generated.apis.*` over hand-written Retrofit interfaces so backend contract changes break the Android build immediately instead of silently drifting.
3. **Role-aware navigation shell.** Move beyond flat tabs to a permission-gated **More / Modules** hub so owner-only modules stay hidden from workers.
4. **Error diagnostic parity.** Every new Android screen must use the shared error banner with the copy-error-details button (per `#64`).
5. **Re-check after every wave.** Run `python3 tools/check_android_parity.py` on every Android parity/feature PR to confirm parity stays at `100.0%` (`34/34` user-facing controllers) and hand-written user-facing wrappers stay at `0`.
