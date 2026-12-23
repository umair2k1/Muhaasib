import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { DiagnosticsAdminComponent } from './diagnostics-admin.component';
import { DiagnosticsClient } from '../../core/api/generated-client';
import type { DiagnosticLogEntryDto, FileResponse } from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { ToastService } from '../../shared/services/toast.service';

describe('DiagnosticsAdminComponent', () => {
  let fixture: ComponentFixture<DiagnosticsAdminComponent>;
  let component: DiagnosticsAdminComponent;
  let diagnosticsClient: DiagnosticsClient;
  let authStore: AuthSignalStore;
  let toastService: { success: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn>; info: ReturnType<typeof vi.fn>; warning: ReturnType<typeof vi.fn> };

  const mockEntries: DiagnosticLogEntryDto[] = [
    {
      id: 'entry-1',
      source: 'client',
      occurredAt: new Date('2026-12-24T05:00:00Z'),
      severity: 'Error',
      category: 'sync_conflict',
      correlationId: 'corr-abc-123',
      operationId: 'op-sync-1',
      userId: 'worker-1',
      userDisplayName: 'Worker One',
      deviceId: 'android-pos-01',
      appVersion: '2.3.0',
      module: 'Sync',
      action: 'UploadOutbox',
      errorCode: 'offline_sync_failed',
      syncState: 'NEEDS_ATTENTION',
      retryCount: 2,
      message: 'Sync failed for [EMAIL_REDACTED] [PHONE_REDACTED]',
      stackTrace: 'at SyncWorker.push()',
      metadataJson: '{"customerName":"[REDACTED]","shop":"Main"}'
    }
  ];

  beforeEach(async () => {
    localStorage.clear();
    toastService = { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [DiagnosticsAdminComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        AuthSignalStore,
        DiagnosticsClient,
        { provide: ToastService, useValue: toastService }
      ]
    }).compileComponents();

    authStore = TestBed.inject(AuthSignalStore);
    authStore.setAuthenticated({
      accessToken: 'owner-tok',
      expiresAt: '2026-12-31T00:00:00Z',
      userId: 'owner-1',
      displayName: 'Owner User',
      tenantId: 't-1',
      allBranches: true,
      branchIds: ['b-1'],
      permissions: ['*'],
      isOwner: true
    });

    diagnosticsClient = TestBed.inject(DiagnosticsClient);
    vi.spyOn(diagnosticsClient, 'searchLogs').mockReturnValue(of({
      items: mockEntries,
      totalCount: 1,
      page: 1,
      pageSize: 50,
      hasMore: false
    }));

    fixture = TestBed.createComponent(DiagnosticsAdminComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  it('renders privacy banner, loads diagnostic entries, and expands row details', async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="diagnostics-privacy-banner"]')?.textContent)
      .toContain('automatically redacted');
    expect(compiled.textContent).toContain('corr-abc-123');
    expect(compiled.textContent).toContain('[EMAIL_REDACTED]');

    const row = compiled.querySelector('tr.diagnostic-row') as HTMLElement;
    row.click();
    fixture.detectChanges();

    expect(compiled.querySelector('tr.detail-row')?.textContent).toContain('at SyncWorker.push()');
    expect(compiled.querySelector('tr.detail-row')?.textContent).toContain('"shop": "Main"');
  });

  it('passes all search filters to DiagnosticsClient and resets page to 1', async () => {
    const searchSpy = vi.spyOn(diagnosticsClient, 'searchLogs');
    component.page.set(3);
    component.correlationId.set('  corr-xyz  ');
    component.operationId.set('op-99');
    component.deviceId.set('android-02');
    component.userId.set('u-123');
    component.module.set('Sales');
    component.severity.set('Error');
    component.source.set('client');
    component.search.set('checkout');

    component.applyFilters();
    await fixture.whenStable();

    expect(component.page()).toBe(1);
    expect(searchSpy).toHaveBeenCalledWith(
      'corr-xyz',
      'op-99',
      'android-02',
      'u-123',
      'Sales',
      'Error',
      'client',
      undefined,
      undefined,
      'checkout',
      1,
      50
    );
  });

  it('triggers bundle download on exportBundle', async () => {
    const blob = new Blob([JSON.stringify({ redacted: true, entries: mockEntries })], { type: 'application/json' });
    const fileResponse: FileResponse = {
      data: blob,
      status: 200,
      fileName: 'muhaasib-diagnostics-20261224-050000.json',
      headers: {}
    };
    const exportSpy = vi.spyOn(diagnosticsClient, 'exportBundle').mockReturnValue(of(fileResponse));
    const createUrlSpy = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:mock-diag');
    const revokeUrlSpy = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => {});
    const anchorClickSpy = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});

    component.correlationId.set('corr-abc-123');
    await component.exportBundle();

    expect(exportSpy).toHaveBeenCalled();
    expect(createUrlSpy).toHaveBeenCalledWith(blob);
    expect(anchorClickSpy).toHaveBeenCalled();
    expect(revokeUrlSpy).toHaveBeenCalledWith('blob:mock-diag');
    expect(toastService.success).toHaveBeenCalled();
  });

  it('rejects reversed date range without calling backend', async () => {
    const searchSpy = vi.spyOn(diagnosticsClient, 'searchLogs');
    component.from.set('2026-12-25T10:00');
    component.to.set('2026-12-24T10:00');

    await component.loadLogs();

    expect(searchSpy).not.toHaveBeenCalled();
    expect(component.errorMessage()).toContain("'From' timestamp");
    expect(toastService.error).toHaveBeenCalled();
  });

  it('surfaces backend forbidden error message cleanly', async () => {
    vi.spyOn(diagnosticsClient, 'searchLogs').mockReturnValue(throwError(() => ({
      response: JSON.stringify({ title: 'Missing required Owner role (live check).' })
    })));

    await component.loadLogs();

    expect(component.errorMessage()).toBe('Missing required Owner role (live check).');
    expect(toastService.error).toHaveBeenCalledWith('Missing required Owner role (live check).');
  });
});
