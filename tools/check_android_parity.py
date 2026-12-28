#!/usr/bin/env python3
"""Check backend API controller parity against the Android client.

Usage:
    python3 tools/check_android_parity.py
    python3 tools/check_android_parity.py --json
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CTRL_DIR = os.path.join(ROOT, "backend", "src", "Muhaasib.Api", "Controllers")
ANDROID_DIR = os.path.join(ROOT, "android", "app", "src", "main", "kotlin", "com", "muhaasib", "app")
API_PROVIDER = os.path.join(ANDROID_DIR, "core", "network", "MuhaasibApiProvider.kt")

# Classification of every backend controller for Android UI parity tracking.
CLASSIFICATION: dict[str, tuple[str, str]] = {
    # Currently wired (core foundation)
    "Auth": ("daily-shop", "core"),
    "Branches": ("owner-setup", "core"),
    "CatalogLookup": ("daily-shop", "core"),
    "Customers": ("daily-shop", "core"),
    "Devices": ("owner-setup", "core"),
    "Inventory": ("daily-shop", "core"),
    "PaymentVerifications": ("daily-shop", "core"),
    "Pos": ("daily-shop", "core"),
    "Products": ("daily-shop", "core"),
    "Sales": ("daily-shop", "core"),
    "Settings": ("owner-setup", "core"),
    # System / internal (no dedicated standalone screen required)
    "Manifest": ("system", "core"),
    "OfflineSync": ("system", "core"),
    "Platform": ("system", "core"),
    "Realtime": ("system", "core"),
    # Wave A — Daily Money & Owner Control
    "Approvals": ("daily-shop", "wave-a"),
    "Cash": ("daily-shop", "wave-a"),
    "ExpenseCategories": ("owner-setup", "wave-a"),
    "Expenses": ("daily-shop", "wave-a"),
    # Wave B — Stock Movement & Suppliers
    "Categories": ("owner-setup", "wave-b"),
    "InvoiceExtractionDrafts": ("daily-shop", "wave-b"),
    "Purchases": ("daily-shop", "wave-b"),
    "SupplierReturns": ("daily-shop", "wave-b"),
    "Suppliers": ("daily-shop", "wave-b"),
    "Transfers": ("daily-shop", "wave-b"),
    "Warranties": ("daily-shop", "wave-b"),
    # Wave C — Field Ops & Customer Extras
    "EmployeeAdvances": ("daily-shop", "wave-c"),
    "Savings": ("daily-shop", "wave-c"),
    "Wasooli": ("daily-shop", "wave-c"),
    # Wave D — Visibility, Setup & Admin
    "Diagnostics": ("owner-setup", "wave-d"),
    "Documents": ("owner-setup", "wave-d"),
    "Exports": ("owner-setup", "wave-d"),
    "Imports": ("owner-setup", "wave-d"),
    "KeyManagement": ("owner-setup", "wave-d"),
    "Liabilities": ("owner-setup", "wave-d"),
    "LocationTypes": ("owner-setup", "wave-d"),
    "OpeningBalances": ("owner-setup", "wave-d"),
    "Reports": ("daily-shop", "wave-d"),
    "Roles": ("owner-setup", "wave-d"),
    "Users": ("owner-setup", "wave-d"),
}

HTTP_ATTR_RE = re.compile(r"\[Http(Get|Post|Put|Patch|Delete)(?:\(\"([^\"]*)\"\))?\]")
ROUTE_ATTR_RE = re.compile(r"\[Route\(\"([^\"]+)\"\)\]")


def scan() -> dict:
    android_files = glob.glob(os.path.join(ANDROID_DIR, "**", "*.kt"), recursive=True)
    android_code = "\n".join(
        open(path, encoding="utf-8", errors="ignore").read() for path in android_files
    )
    api_provider = (
        open(API_PROVIDER, encoding="utf-8", errors="ignore").read()
        if os.path.exists(API_PROVIDER)
        else ""
    )

    rows = []
    for path in sorted(glob.glob(os.path.join(CTRL_DIR, "*Controller.cs"))):
        name = os.path.basename(path).replace("Controller.cs", "")
        text = open(path, encoding="utf-8", errors="ignore").read()
        endpoints = len(HTTP_ATTR_RE.findall(text))
        route_match = ROUTE_ATTR_RE.search(text)
        base_route = route_match.group(1).replace("[controller]", name.lower()) if route_match else ""

        gen_import = f"com.muhaasib.app.api.generated.apis.{name}Api"
        has_generated = gen_import in api_provider
        has_route_ref = bool(base_route) and (f'"{base_route}' in android_code or f"{base_route}/" in android_code)
        has_api_token = bool(re.search(rf"\b{re.escape(name)}Api\b", api_provider))
        has_wrapper = (not has_generated) and (has_api_token or has_route_ref)

        if has_generated:
            android_status = "generated"
        elif has_wrapper:
            android_status = "wrapper"
        else:
            android_status = "missing"

        bucket, wave = CLASSIFICATION.get(name, ("unclassified", "unknown"))
        rows.append(
            {
                "controller": name,
                "endpoints": endpoints,
                "route": base_route,
                "bucket": bucket,
                "wave": wave,
                "android_status": android_status,
            }
        )

    user_facing = [r for r in rows if r["bucket"] != "system"]
    wired_user_facing = [r for r in user_facing if r["android_status"] != "missing"]
    gen_user_facing = [r for r in user_facing if r["android_status"] == "generated"]
    total_endpoints = sum(r["endpoints"] for r in rows)
    missing_endpoints = sum(r["endpoints"] for r in user_facing if r["android_status"] == "missing")

    return {
        "total_controllers": len(rows),
        "user_facing_controllers": len(user_facing),
        "wired_user_facing": len(wired_user_facing),
        "generated_user_facing": len(gen_user_facing),
        "missing_user_facing": len(user_facing) - len(wired_user_facing),
        "parity_pct": round((len(wired_user_facing) / len(user_facing)) * 100, 1) if user_facing else 0.0,
        "total_endpoints": total_endpoints,
        "unwired_user_facing_endpoints": missing_endpoints,
        "controllers": rows,
    }


def print_table(data: dict) -> None:
    print("Muhaasib Backend vs Android Controller Parity")
    print("=" * 86)
    print(f"{'Controller':<20} {'EP':>3} {'Bucket':<12} {'Wave':<8} {'Android':<10} {'Route'}")
    print("-" * 86)
    for r in data["controllers"]:
        print(
            f"{r['controller']:<20} {r['endpoints']:>3} {r['bucket']:<12} "
            f"{r['wave']:<8} {r['android_status']:<10} {r['route']}"
        )
    print("=" * 86)
    print(
        f"Total controllers:       {data['total_controllers']} "
        f"({data['total_endpoints']} endpoints)"
    )
    print(
        f"User-facing parity:      {data['wired_user_facing']}/{data['user_facing_controllers']} "
        f"({data['parity_pct']}%)  "
        f"[generated={data['generated_user_facing']}, missing={data['missing_user_facing']}]"
    )
    print(f"Unwired user-facing EPs: {data['unwired_user_facing_endpoints']}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--json", action="store_true", help="Emit JSON output")
    args = parser.parse_args()

    data = scan()
    if args.json:
        print(json.dumps(data, indent=2))
    else:
        print_table(data)
    return 0


if __name__ == "__main__":
    sys.exit(main())
