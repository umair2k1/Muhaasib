GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO storeos_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO storeos_app;
DO $$
DECLARE t text;
BEGIN
  FOREACH t IN ARRAY ARRAY['audit_log','client_diagnostic_reports','diagnostic_log_entries','customer_ledger_entries','supplier_ledger_entries',
      'inventory_movements','inventory_cost_history','inventory_transfer_receipts','inventory_transfer_discrepancies','customer_payments',
      'customer_account_payments','customer_payment_allocations','customer_payment_allocation_reversals','payment_reminders','liability_payments',
      'customer_udhaari','customer_udhaari_reversals','sale_exchange_items','supplier_return_items',
      'wasooli_collections','wasooli_worker_cash_ledger_entries','employee_advance_ledger_entries',
      'customer_savings_ledger_entries','financial_account_ledger_entries','internal_transfers','daily_cash_session_events',
      'opening_balance_journal_entries','credit_notes','credit_note_items','debit_notes','debit_note_items','payment_receipts'] LOOP
    IF to_regclass('public.' || t) IS NOT NULL THEN
      EXECUTE format('REVOKE UPDATE, DELETE, TRUNCATE ON public.%I FROM storeos_app', t);
    END IF;
  END LOOP;
  IF to_regclass('public.document_attachments') IS NOT NULL THEN
    REVOKE DELETE, TRUNCATE ON public.document_attachments FROM storeos_app;
  END IF;
  IF to_regclass('public.purchase_invoices') IS NOT NULL THEN
    REVOKE DELETE, TRUNCATE ON public.purchase_invoices FROM storeos_app;
  END IF;
  IF to_regclass('public.purchase_extraction_drafts') IS NOT NULL THEN
    REVOKE DELETE, TRUNCATE ON public.purchase_extraction_drafts FROM storeos_app;
  END IF;
  IF to_regclass('public.delivery_challans') IS NOT NULL THEN
    REVOKE DELETE, TRUNCATE ON public.delivery_challans FROM storeos_app;
  END IF;
  IF to_regclass('public.delivery_challan_items') IS NOT NULL THEN
    REVOKE UPDATE, DELETE, TRUNCATE ON public.delivery_challan_items FROM storeos_app;
  END IF;
  IF to_regclass('public.backup_records') IS NOT NULL THEN
    REVOKE DELETE, TRUNCATE ON public.backup_records FROM storeos_app;
  END IF;
  IF to_regclass('public.backup_alerts') IS NOT NULL THEN
    REVOKE DELETE, TRUNCATE ON public.backup_alerts FROM storeos_app;
  END IF;
  IF to_regclass('public.backup_delivery_receipts') IS NOT NULL THEN
    REVOKE UPDATE, DELETE, TRUNCATE ON public.backup_delivery_receipts FROM storeos_app;
  END IF;
  IF to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN
    REVOKE ALL ON public."__EFMigrationsHistory" FROM storeos_app;
  END IF;
END $$;

CREATE OR REPLACE FUNCTION public.delete_tenant_data_for_restore(p_tenant_id uuid)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_roles
        WHERE rolname = session_user
          AND (rolsuper OR rolbypassrls)
    )
       AND session_user NOT IN ('storeos', 'neondb_owner', 'postgres')
       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
        RAISE EXCEPTION 'Tenant mismatch for delete_tenant_data_for_restore' USING ERRCODE = '42501';
    END IF;
    DELETE FROM public.opening_balance_journal_entries WHERE tenant_id = p_tenant_id;
    DELETE FROM public.opening_balance_staged_lines WHERE tenant_id = p_tenant_id;
    DELETE FROM public.opening_balance_batches WHERE tenant_id = p_tenant_id;
    DELETE FROM public.opening_balance_sessions WHERE tenant_id = p_tenant_id;
    DELETE FROM public.daily_cash_session_events WHERE tenant_id = p_tenant_id;
    DELETE FROM public.daily_cash_sessions WHERE tenant_id = p_tenant_id;
    DELETE FROM public.payment_verifications WHERE tenant_id = p_tenant_id;
    DELETE FROM public.financial_account_ledger_entries WHERE tenant_id = p_tenant_id;
    DELETE FROM public.internal_transfers WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_savings_gifts WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_savings_ledger_entries WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_savings_accounts WHERE tenant_id = p_tenant_id;
    DELETE FROM public.wasooli_worker_cash_ledger_entries WHERE tenant_id = p_tenant_id;
    DELETE FROM public.wasooli_collections WHERE tenant_id = p_tenant_id;
    DELETE FROM public.wasooli_deposits WHERE tenant_id = p_tenant_id;
    DELETE FROM public.wasooli_assignments WHERE tenant_id = p_tenant_id;
    DELETE FROM public.payment_receipts WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_payment_allocation_reversals WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_payment_allocations WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_account_payments WHERE tenant_id = p_tenant_id;
    DELETE FROM public.payment_reminders WHERE tenant_id = p_tenant_id;
    DELETE FROM public.delivery_challan_items WHERE tenant_id = p_tenant_id;
    DELETE FROM public.delivery_challans WHERE tenant_id = p_tenant_id;
    DELETE FROM public.credit_note_items WHERE tenant_id = p_tenant_id;
    DELETE FROM public.credit_notes WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_payments WHERE tenant_id = p_tenant_id;
    DELETE FROM public.sale_exchange_items WHERE tenant_id = p_tenant_id;
    DELETE FROM public.sale_exchanges WHERE tenant_id = p_tenant_id;
    DELETE FROM public.pending_stock_discrepancies WHERE tenant_id = p_tenant_id;
    DELETE FROM public.warranty_registrations WHERE tenant_id = p_tenant_id;
    DELETE FROM public.sale_items WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_ledger_entries WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_udhaari_reversals WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customer_udhaari WHERE tenant_id = p_tenant_id;
    DELETE FROM public.financial_accounts WHERE tenant_id = p_tenant_id;
    DELETE FROM public.inventory_cost_history WHERE tenant_id = p_tenant_id;
    DELETE FROM public.inventory_cost_pools WHERE tenant_id = p_tenant_id;
    DELETE FROM public.inventory_movements WHERE tenant_id = p_tenant_id;
    DELETE FROM public.stock_count_lines WHERE tenant_id = p_tenant_id;
    DELETE FROM public.stock_count_sessions WHERE tenant_id = p_tenant_id;
    DELETE FROM public.inventory_transfer_discrepancies WHERE tenant_id = p_tenant_id;
    DELETE FROM public.inventory_transfer_receipts WHERE tenant_id = p_tenant_id;
    DELETE FROM public.inventory_transfers WHERE tenant_id = p_tenant_id;
    DELETE FROM public.inventory_imeis WHERE tenant_id = p_tenant_id;
    DELETE FROM public.sales WHERE tenant_id = p_tenant_id;
    DELETE FROM public.customers WHERE tenant_id = p_tenant_id;
    DELETE FROM public.debit_note_items WHERE tenant_id = p_tenant_id;
    DELETE FROM public.debit_notes WHERE tenant_id = p_tenant_id;
    DELETE FROM public.supplier_return_items WHERE tenant_id = p_tenant_id;
    DELETE FROM public.supplier_returns WHERE tenant_id = p_tenant_id;
    DELETE FROM public.supplier_ledger_entries WHERE tenant_id = p_tenant_id;
    DELETE FROM public.supplier_transactions WHERE tenant_id = p_tenant_id;
    DELETE FROM public.purchases WHERE tenant_id = p_tenant_id;
    DELETE FROM public.purchase_invoices WHERE tenant_id = p_tenant_id;
    DELETE FROM public.purchase_extraction_drafts WHERE tenant_id = p_tenant_id;
    DELETE FROM public.document_attachments WHERE tenant_id = p_tenant_id;
    DELETE FROM public.import_batches WHERE tenant_id = p_tenant_id;
    DELETE FROM public.suppliers WHERE tenant_id = p_tenant_id;
    DELETE FROM public.liability_payments WHERE tenant_id = p_tenant_id;
    DELETE FROM public.liabilities WHERE tenant_id = p_tenant_id;
    DELETE FROM public.employee_advance_ledger_entries WHERE tenant_id = p_tenant_id;
    DELETE FROM public.employee_advances WHERE tenant_id = p_tenant_id;
    DELETE FROM public.expenses WHERE tenant_id = p_tenant_id;
    DELETE FROM public.expense_categories WHERE tenant_id = p_tenant_id;
    DELETE FROM public.branch_inventory WHERE tenant_id = p_tenant_id;
    DELETE FROM public.products WHERE tenant_id = p_tenant_id;
    DELETE FROM public.product_categories WHERE tenant_id = p_tenant_id;
    DELETE FROM public.external_barcode_cache WHERE tenant_id = p_tenant_id;
    DELETE FROM public.approval_thresholds WHERE tenant_id = p_tenant_id;
    DELETE FROM public.approval_requests WHERE tenant_id = p_tenant_id;
    DELETE FROM public.tenant_encryption_keys WHERE tenant_id = p_tenant_id;
    DELETE FROM public.devices WHERE tenant_id = p_tenant_id;
    DELETE FROM public.invoice_number_ranges WHERE tenant_id = p_tenant_id;
    DELETE FROM public.invoice_sequences WHERE tenant_id = p_tenant_id;
    DELETE FROM public.refresh_tokens WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
    DELETE FROM public.user_role_assignments WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
    DELETE FROM public.user_branches WHERE user_id IN (SELECT id FROM public.users WHERE tenant_id = p_tenant_id);
    DELETE FROM public.role_permissions WHERE role_id IN (SELECT id FROM public.roles WHERE tenant_id = p_tenant_id);
    DELETE FROM public.roles WHERE tenant_id = p_tenant_id;
    DELETE FROM public.users WHERE tenant_id = p_tenant_id;
    DELETE FROM public.settings WHERE tenant_id = p_tenant_id;
    DELETE FROM public.branches WHERE tenant_id = p_tenant_id;
    DELETE FROM public.location_types WHERE tenant_id = p_tenant_id;
    DELETE FROM public.client_diagnostic_reports WHERE tenant_id = p_tenant_id;
    DELETE FROM public.idempotency_keys WHERE tenant_id = p_tenant_id AND endpoint <> 'tenant.import';
    -- backup_records, backup_alerts, backup_delivery_receipts, and diagnostic_log_entries are intentionally preserved (like audit_log)
    -- so restoring an older snapshot never wipes backup history, failure alerts, delivery evidence, or diagnostic logs.
END;
$$;

REVOKE ALL ON FUNCTION public.delete_tenant_data_for_restore(uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.delete_tenant_data_for_restore(uuid) TO storeos_app;

DROP FUNCTION IF EXISTS public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, integer);

CREATE OR REPLACE FUNCTION public.release_branch_in_transit_stock(
    p_tenant_id uuid,
    p_from_branch_id uuid,
    p_product_id uuid,
    p_product_variant_id uuid,
    p_qty numeric)
RETURNS boolean
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_affected integer;
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_roles
        WHERE rolname = session_user
          AND (rolsuper OR rolbypassrls)
    )
       AND session_user NOT IN ('storeos', 'neondb_owner', 'postgres')
       AND NULLIF(current_setting('app.tenant_id', true), '')::uuid IS DISTINCT FROM p_tenant_id THEN
        RAISE EXCEPTION 'Tenant mismatch for release_branch_in_transit_stock' USING ERRCODE = '42501';
    END IF;

    IF p_qty IS NULL OR p_qty <= 0 THEN
        RETURN false;
    END IF;

    UPDATE public.branch_inventory
    SET in_transit_qty = in_transit_qty - p_qty
    WHERE tenant_id = p_tenant_id
      AND branch_id = p_from_branch_id
      AND product_id = p_product_id
      AND product_variant_id IS NOT DISTINCT FROM p_product_variant_id
      AND in_transit_qty >= p_qty;

    GET DIAGNOSTICS v_affected = ROW_COUNT;
    RETURN v_affected > 0;
END;
$$;

REVOKE ALL ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, numeric) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.release_branch_in_transit_stock(uuid, uuid, uuid, uuid, numeric) TO storeos_app;

CREATE SCHEMA IF NOT EXISTS hangfire;
GRANT ALL ON SCHEMA hangfire TO storeos_app;
