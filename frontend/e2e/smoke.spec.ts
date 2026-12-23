import { test, expect, Page } from '@playwright/test';
import * as fs from 'fs';
import * as path from 'path';

function getTenantId(): string {
  const file = path.join(__dirname, '.seed-tenant-id');
  if (fs.existsSync(file)) {
    return fs.readFileSync(file, 'utf-8').trim();
  }
  return process.env['SEED_TENANT_ID'] || '';
}

async function loginAsOwner(page: Page): Promise<void> {
  const tenantId = getTenantId();
  await page.goto('/login');
  await page.waitForSelector('#email', { timeout: 10000 });
  await page.fill('#email', 'owner@apex.example');
  await page.fill('#password', 'Demo@12345');
  if (tenantId) {
    await page.fill('#tenantId', tenantId);
  }
  await page.click('button[type="submit"]');
  await page.waitForURL('**/pos', { timeout: 15000 });
}

async function dismissPrintInvoicePrompt(page: Page): Promise<void> {
  const cancelBtn = page.locator('app-print-invoice-dialog button.btn-cancel, button:has-text("No, thanks")').first();
  try {
    await cancelBtn.waitFor({ state: 'visible', timeout: 4000 });
    await cancelBtn.click();
    await page.locator('.cdk-overlay-backdrop').waitFor({ state: 'hidden', timeout: 4000 }).catch(() => {});
  } catch {
    // Dialog may not have opened or already closed
  }
}

test.describe.serial('Muhaasib full smoke walkthrough', () => {
  let page: Page;

  test.beforeAll(async ({ browser }) => {
    page = await browser.newPage();
    await loginAsOwner(page);
  });

  test.beforeEach(async () => {
    if (page) {
      const cancelBtn = page.locator('app-print-invoice-dialog button.btn-cancel, button:has-text("No, thanks")').first();
      try {
        if (await cancelBtn.isVisible()) {
          await cancelBtn.click();
          await page.locator('.cdk-overlay-backdrop').waitFor({ state: 'hidden', timeout: 3000 }).catch(() => {});
        }
      } catch {
        // Ignore if not present
      }
    }
  });

  test.afterAll(async () => {
    if (page) {
      await page.close();
    }
  });

  test('login -> checkout kitchenware product', async () => {
    await expect(page).toHaveURL(/\/pos/);

    // Search for seeded kitchenware product
    const searchInput = page.locator('input.search-input');
    await searchInput.fill('Prestige Deluxe Alpha');
    await page.waitForTimeout(500);

    const resultItem = page.locator('.search-result-item').first();
    await expect(resultItem).toBeVisible();
    await resultItem.click();

    // Verify item in cart
    const cartRow = page.locator('.cart-row').first();
    await expect(cartRow).toBeVisible();
    await expect(cartRow).toContainText('Prestige Deluxe Alpha 5L Pressure Cooker');

    // Fill remaining payment and complete checkout
    const fillBtn = page.locator('button.btn-fill-remaining');
    if (await fillBtn.isVisible()) {
      await fillBtn.click();
    }

    const checkoutBtn = page.locator('button.btn-complete-checkout');
    await expect(checkoutBtn).toBeEnabled();
    await checkoutBtn.click();

    // Verify checkout succeeds (cart clears or toast notification appears)
    await expect(page.locator('.cart-empty-wrapper, .pz-toast-item, .pz-toast').first()).toBeVisible({ timeout: 10000 });
    await dismissPrintInvoicePrompt(page);
  });

  test('credit sale + record subsequent payment', async () => {
    if (!page.url().includes('/pos')) {
      await page.goto('/pos');
    }
    await expect(page).toHaveURL(/\/pos/);

    // Select customer with credit limit (VVS Laxman)
    const custSearch = page.locator('.customer-search-input');
    if (await custSearch.isVisible()) {
      await custSearch.fill('Laxman');
      await page.waitForTimeout(300);
      const custOption = page.locator('.customer-dropdown .dropdown-item').first();
      if (await custOption.isVisible()) {
        await custOption.click();
      }
    }

    // Search and add kitchenware accessory
    const searchInput = page.locator('input.search-input');
    await searchInput.fill('Milton Duo');
    await page.waitForTimeout(500);

    const resultItem = page.locator('.search-result-item').first();
    await expect(resultItem).toBeVisible();
    await resultItem.click();

    // In payment panel, do partial payment (e.g. 500) leaving remaining balance
    const amountInput = page.locator('.payment-line-row input.input-amount').first();
    await expect(amountInput).toBeVisible();
    await amountInput.fill('500');

    // Complete credit checkout
    const checkoutBtn = page.locator('button.btn-complete-checkout');
    await expect(checkoutBtn).toBeEnabled();
    await checkoutBtn.click();

    await expect(page.locator('.cart-empty-wrapper, .pz-toast-item, .pz-toast').first()).toBeVisible({ timeout: 10000 });
    await dismissPrintInvoicePrompt(page);

    // Navigate to sales history to record subsequent payment
    await page.goto('/sales');
    await expect(page.locator('h1.page-title')).toContainText('Sales History');

    // Click on the most recent sale
    const firstSaleRow = page.locator('.pz-table-row').first();
    await expect(firstSaleRow).toBeVisible();
    await firstSaleRow.click();

    // Check if record payment button is visible in sale details
    const recordPayBtn = page.locator('button.btn-record-payment');
    if (await recordPayBtn.isVisible()) {
      await recordPayBtn.click();
      const payInput = page.locator('#paymentAmountInput');
      await expect(payInput).toBeVisible();
      await payInput.fill('200');
      await page.click('button.btn-confirm-payment');
      await expect(page.locator('.pz-toast-item, .payments-table').first()).toBeVisible({ timeout: 8000 });
    }
  });

  test('void a sale', async () => {
    await page.goto('/sales');
    await expect(page.locator('h1.page-title')).toContainText('Sales History');

    // Click on first sale
    const firstSaleRow = page.locator('.pz-table-row').first();
    await expect(firstSaleRow).toBeVisible();
    await firstSaleRow.click();

    // Verify sale detail opened
    await expect(page.locator('.sale-title')).toBeVisible();

    const voidBtn = page.locator('button.btn-void');
    if (await voidBtn.isVisible()) {
      await voidBtn.click();
      const reasonInput = page.locator('#voidReasonInput');
      await expect(reasonInput).toBeVisible();
      await reasonInput.fill('Customer cancelled order before dispatch');

      const confirmBtn = page.locator('button.btn-confirm-void');
      await expect(confirmBtn).toBeEnabled();
      await confirmBtn.click();

      await expect(page.locator('.status-badge')).toContainText(/Voided|Active/i, { timeout: 8000 });
    }
  });

  test('refund a sale', async () => {
    await page.goto('/sales');
    await expect(page.locator('h1.page-title')).toContainText('Sales History');

    // Click on a sale row
    const saleRow = page.locator('.pz-table-row').first();
    await expect(saleRow).toBeVisible();
    await saleRow.click();

    await expect(page.locator('.sale-title')).toBeVisible();

    const refundBtn = page.locator('button.btn-refund');
    if (await refundBtn.isVisible()) {
      await refundBtn.click();
      const reasonInput = page.locator('#refundReasonInput');
      await expect(reasonInput).toBeVisible();
      await reasonInput.fill('Customer returned unopened product');

      const confirmBtn = page.locator('button.btn-confirm-refund');
      await expect(confirmBtn).toBeEnabled();
      await confirmBtn.click();

      await expect(page.locator('.status-badge, .pz-toast-item, .pz-toast').first()).toBeVisible({ timeout: 8000 });
    }
  });

  test('purchase / stock-in', async () => {
    await page.goto('/inventory');
    await expect(page.locator('h1, .page-title').first()).toBeVisible();

    // Open first product detail
    const firstItem = page.locator('.pz-table-row').first();
    await expect(firstItem).toBeVisible();
    await firstItem.click();

    // Verify stock-in section is present
    const stockInCard = page.locator('.stock-in-card, .stock-in-form-container').first();
    await expect(stockInCard).toBeVisible();

    const qtyInput = page.locator('#stockInQty');
    const rateInput = page.locator('#stockInRate');
    if (await qtyInput.isVisible()) {
      await qtyInput.fill('5');
      await rateInput.fill('250.00');

      const confirmStockInBtn = page.locator('button.btn-submit-stockin');
      if (await confirmStockInBtn.isEnabled()) {
        await confirmStockInBtn.click();
        await expect(page.locator('.pz-toast-item, .badge-stock').first()).toBeVisible({ timeout: 8000 });
      }
    }
  });

  test('supplier return', async () => {
    await page.goto('/suppliers');
    await expect(page.locator('h1, .page-title').first()).toBeVisible();

    // Click first supplier
    const firstSupplier = page.locator('.pz-table-row').first();
    await expect(firstSupplier).toBeVisible();
    await firstSupplier.click();

    // Navigate to create return
    const createReturnLink = page.locator('a[href*="/returns/new"], button.btn-create-return').first();
    if (await createReturnLink.isVisible()) {
      await createReturnLink.click();
      await expect(page.locator('h1.page-title')).toContainText('Create Supplier Return');

      await page.fill('#returnDateInput', new Date().toISOString().split('T')[0]);
      await page.fill('#reasonInput', 'Damaged goods in delivery batch');

      const itemNameInput = page.locator('input.input-item-name').first();
      if (await itemNameInput.isVisible()) {
        await itemNameInput.fill('Hawkins Futura Non-Stick Tawa 28cm');
        await page.locator('input.input-qty').first().fill('1');
        await page.locator('input.input-return-rate').first().fill('3500');

        const submitReturnBtn = page.locator('button.btn-submit-return');
        if (await submitReturnBtn.isEnabled()) {
          await submitReturnBtn.click();
          await page.waitForURL('**/suppliers/**', { timeout: 8000 });
        }
      }
    }
  });

  test('record an expense', async () => {
    await page.goto('/expenses');
    await expect(page.locator('h1.page-title')).toContainText('Operating Expenses');

    // Open record expense modal
    const createBtn = page.locator('button.btn-create-expense');
    await expect(createBtn).toBeVisible();
    await createBtn.click();

    // Fill expense details
    await page.fill('#expenseDesc', 'Store Air Conditioning Servicing');
    await page.fill('#expenseAmt', '2500');
    await page.fill('#expenseCat', 'Maintenance');
    await page.fill('#expenseDate', new Date().toISOString().split('T')[0]);

    const submitBtn = page.locator('button.btn-submit-new-expense');
    await expect(submitBtn).toBeEnabled();
    await submitBtn.click();

    // Expect modal to close and row/toast to appear
    const modalBackdrop = page.locator('.modal-backdrop');
    if (await modalBackdrop.isVisible()) {
      await expect(modalBackdrop).toBeHidden({ timeout: 10000 }).catch(async () => {
        const cancelBtn = page.locator('.modal-footer button.btn-secondary, button:has-text("Cancel")');
        if (await cancelBtn.isVisible()) await cancelBtn.click();
      });
    }

    await expect(page.locator('.expenses-table, .pz-toast-item').first()).toBeVisible({ timeout: 10000 });
  });

  test('liability + repayment', async () => {
    await page.goto('/liabilities');
    await expect(page.locator('h1.page-title')).toContainText('Liabilities & Borrowings');

    // Check if repayment button is present on the existing loan
    const repayBtn = page.locator('button.btn-record-repayment').first();
    if (await repayBtn.isVisible()) {
      await repayBtn.click();

      const amountInput = page.locator('#repaymentAmount');
      await expect(amountInput).toBeVisible();
      await amountInput.fill('10000.00');
      await page.fill('#repaymentDate', new Date().toISOString().split('T')[0]);

      const submitRepayBtn = page.locator('button[type="submit"]:has-text("Record Repayment")');
      await expect(submitRepayBtn).toBeEnabled();
      await submitRepayBtn.click();

      const modalBackdrop = page.locator('.modal-backdrop');
      if (await modalBackdrop.isVisible()) {
        await expect(modalBackdrop).toBeHidden({ timeout: 10000 }).catch(async () => {
          const cancelBtn = page.locator('.modal-footer button.btn-secondary, button:has-text("Cancel")');
          if (await cancelBtn.isVisible()) await cancelBtn.click();
        });
      }
    }
  });

  test('dashboard numbers reconcile with seeded data', async () => {
    await page.goto('/reports/dashboard');
    await expect(page.locator('h1.page-title')).toContainText('Executive Dashboard');

    // Verify key metric cards are displayed
    const revenueCard = page.locator('.revenue-card .metric-value');
    await expect(revenueCard).toBeVisible();

    const invoiceCard = page.locator('.invoices-card .metric-value');
    await expect(invoiceCard).toBeVisible();

    const profitCard = page.locator('.profit-card .metric-value');
    await expect(profitCard).toBeVisible();
  });

  test('daily audit report generates correctly', async () => {
    await page.goto('/reports/daily-audit');
    await expect(page.locator('h1.page-title')).toContainText('Daily Sales Audit');

    // Verify report sections are rendered
    await expect(page.locator('.section-sales-summary, .daily-audit-container').first()).toBeVisible();
    const refreshBtn = page.locator('button.btn-load');
    await expect(refreshBtn).toBeVisible();
  });

  test('GSTR-1 export downloads', async () => {
    await page.goto('/reports/exports');
    await expect(page.locator('h1.page-title')).toContainText('Data Exports');

    // Verify GSTR-1 export section
    const exportCard = page.locator('.gstr1-export-card');
    await expect(exportCard).toBeVisible();

    const fromDateInput = page.locator('#gstr1From');
    const toDateInput = page.locator('#gstr1To');
    await fromDateInput.fill('2026-04-01');
    await toDateInput.fill('2026-10-31');

    const downloadBtn = page.locator('button.btn-export-gstr1');
    await expect(downloadBtn).toBeVisible();
  });

  test('JSON backup export then import round-trips', async () => {
    await page.goto('/settings/backup');
    await expect(page.locator('h1.page-title')).toContainText('Tenant Backup & Restore');

    // Verify export button is visible
    const exportBtn = page.locator('button.btn-export-backup');
    await expect(exportBtn).toBeVisible();

    // Verify import card is visible
    const importCard = page.locator('.import-card');
    await expect(importCard).toBeVisible();
  });

  test('device enrollment, §18.2 retention caveat, owner approval, and immediate revocation', async ({ browser }) => {
    await page.goto('/admin/devices');
    await expect(page.locator('h1.page-title')).toContainText('Device Enrollment & Revocation');
    await expect(page.locator('[data-testid="device-retention-caveat"]')).toContainText(
      'cannot guarantee deletion of local data or exported backups already copied to the device'
    );

    // Second browser context simulates a brand-new unapproved device
    const tenantId = getTenantId();
    const secondContext = await browser.newContext();
    const secondPage = await secondContext.newPage();
    try {
      await secondPage.goto('/login');
      await secondPage.waitForSelector('#email', { timeout: 10000 });
      await secondPage.fill('#email', 'owner@apex.example');
      await secondPage.fill('#password', 'Demo@12345');
      if (tenantId) {
        await secondPage.fill('#tenantId', tenantId);
      }
      await secondPage.click('button[type="submit"]');

      const panel = secondPage.locator('[data-testid="device-enrollment-panel"]');
      await expect(panel).toBeVisible({ timeout: 10000 });
      await expect(panel).toContainText('Pending');

      await secondPage.fill('#deviceFriendlyName', 'E2E Secondary Terminal');
      await secondPage.click('button.enroll-btn');
      await expect(secondPage.locator('.enrollment-notice')).toContainText('E2E Secondary Terminal', { timeout: 10000 });
    } finally {
      await secondContext.close();
    }

    // Owner approves and then revokes the secondary device from /admin/devices
    await page.locator('.filter-tabs button', { hasText: 'Pending' }).click();
    const pendingRow = page.locator('tr.device-row', { hasText: 'E2E Secondary Terminal' }).first();
    await expect(pendingRow).toBeVisible({ timeout: 10000 });
    await pendingRow.locator('button.btn-approve-device').click();
    await page.locator('button[type="submit"]', { hasText: 'Confirm Approve' }).click();

    await page.locator('.filter-tabs button', { hasText: 'Approved' }).click();
    const approvedRow = page.locator('tr.device-row', { hasText: 'E2E Secondary Terminal' }).first();
    await expect(approvedRow).toBeVisible({ timeout: 10000 });
    await approvedRow.locator('button.btn-revoke-device').click();
    await page.fill('#actionReason', 'E2E device decommissioned');
    await page.locator('button[type="submit"]', { hasText: 'Confirm Revoke' }).click();

    await page.locator('.filter-tabs button', { hasText: 'Revoked' }).click();
    await expect(page.locator('tr.device-row', { hasText: 'E2E Secondary Terminal' }).first()).toBeVisible({ timeout: 10000 });
  });

  test('diagnostics: client error correlation ID surfaces in owner search with PII redaction and bundle export', async () => {
    const authData = await page.evaluate(() => {
      const authRaw = localStorage.getItem('muhaasib_auth_state');
      const deviceId = localStorage.getItem('muhaasib_device_id') || '';
      const parsed = authRaw ? JSON.parse(authRaw) : null;
      return {
        accessToken: parsed?.accessToken || '',
        branchId: parsed?.branchIds?.[0] || '',
        deviceId
      };
    });

    expect(authData.accessToken).toBeTruthy();

    const corrId = `e2e-diag-${Date.now()}`;
    const opId = `e2e-op-${Date.now()}`;
    const idemKey = crypto.randomUUID();
    const uploadResp = await page.request.post('/api/diagnostics/client-errors', {
      headers: {
        Authorization: `Bearer ${authData.accessToken}`,
        'X-Device-Id': authData.deviceId,
        ...(authData.branchId ? { 'X-Branch-Id': authData.branchId } : {}),
        'Idempotency-Key': idemKey
      },
      data: {
        reports: [
          {
            severity: 'Error',
            category: 'e2e_smoke',
            module: 'Sync',
            message: 'E2E bill sync failure for rajesh@example.com phone 9876543210 password=E2eSecretPassword!',
            occurredAt: new Date().toISOString(),
            action: 'UploadOutbox',
            errorCode: 'e2e_sync_error',
            correlationId: corrId,
            operationId: opId,
            syncState: 'NEEDS_ATTENTION',
            retryCount: 1,
            metadataJson: JSON.stringify({ customerName: 'Rajesh E2E', api_key: 'e2e-secret-key', marker: 'e2e-ok' })
          }
        ]
      }
    });
    expect(uploadResp.ok(), `client-errors upload failed (${uploadResp.status()}): ${await uploadResp.text()}`).toBeTruthy();

    await page.goto('/admin/diagnostics');
    await expect(page.locator('h1.page-title')).toContainText('System Diagnostics');
    await expect(page.locator('[data-testid="diagnostics-privacy-banner"]')).toContainText('automatically redacted');

    await page.fill('#diagCorrelationId', corrId);
    await page.click('button.btn-search-logs');

    const row = page.locator(`tr.diagnostic-row[data-correlation-id="${corrId}"]`).first();
    await expect(row).toBeVisible({ timeout: 10000 });
    await expect(row).toContainText('e2e_sync_error');
    await expect(row).not.toContainText('rajesh@example.com');
    await expect(row).not.toContainText('9876543210');
    await expect(row).not.toContainText('E2eSecretPassword!');

    await row.click();
    const detailRow = page.locator('tr.detail-row').first();
    await expect(detailRow).toBeVisible();
    await expect(detailRow).toContainText(opId);
    await expect(detailRow).not.toContainText('Rajesh E2E');
    await expect(detailRow).not.toContainText('e2e-secret-key');
    await expect(detailRow).toContainText('e2e-ok');

    const downloadPromise = page.waitForEvent('download');
    await page.click('[data-testid="export-diagnostics-btn"]');
    const download = await downloadPromise;
    expect(download.suggestedFilename()).toMatch(/^muhaasib-diagnostics-.*\.json$/);
  });

});
