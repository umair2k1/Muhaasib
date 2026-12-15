import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { ApprovalsAdminComponent } from './approvals-admin.component';
import { ApprovalsClient, BranchesClient } from '../../core/api/generated-client';
import type { ApprovalRequestDto, FileResponse } from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { ToastService } from '../../shared/services/toast.service';

describe('ApprovalsAdminComponent', () => {
  let fixture: ComponentFixture<ApprovalsAdminComponent>;
  let component: ApprovalsAdminComponent;
  let approvalsClient: ApprovalsClient;
  let branchesClient: BranchesClient;
  let authStore: AuthSignalStore;

  const mockApprovals: ApprovalRequestDto[] = [
    {
      id: 'app-1',
      tenantId: 't-1',
      branchId: 'b-1',
      branchCode: 'B01',
      branchName: 'Main Branch',
      operationType: 'ExcessDiscount',
      entityType: 'Sale',
      entityId: 'S-100',
      requesterUserId: 'worker-1',
      requesterDisplayName: 'Shop Worker',
      requestedAt: new Date('2026-12-15T10:00:00Z'),
      requestedValue: 850,
      baselineValue: 500,
      requestReason: 'Bundle discount',
      decision: 'Pending',
      rowVersion: 11
    },
    {
      id: 'app-2',
      tenantId: 't-1',
      branchId: 'b-1',
      branchCode: 'B01',
      branchName: 'Main Branch',
      operationType: 'ShopDayReopen',
      entityType: 'ShopDayClose',
      requesterUserId: 'owner-1',
      requesterDisplayName: 'Owner A',
      requestedAt: new Date('2026-12-15T09:00:00Z'),
      decision: 'Pending',
      rowVersion: 22
    }
  ];

  function createFileResponse(payload: unknown): FileResponse {
    return {
      data: new Blob([JSON.stringify(payload)], { type: 'application/json' }),
      status: 200,
      fileName: 'response.json',
      headers: {}
    } as unknown as FileResponse;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ApprovalsAdminComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        AuthSignalStore,
        ApprovalsClient,
        BranchesClient,
        {
          provide: ToastService,
          useValue: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() }
        }
      ]
    }).compileComponents();

    authStore = TestBed.inject(AuthSignalStore);
    authStore.setAuthenticated({
      accessToken: 'owner-tok',
      expiresAt: '2026-12-31T00:00:00Z',
      userId: 'owner-1',
      displayName: 'Owner A',
      tenantId: 't-1',
      allBranches: true,
      branchIds: ['b-1'],
      permissions: ['pos:checkout'],
      isOwner: true
    });

    approvalsClient = TestBed.inject(ApprovalsClient);
    branchesClient = TestBed.inject(BranchesClient);

    vi.spyOn(branchesClient, 'list').mockReturnValue(
      of(createFileResponse([{ id: 'b-1', code: 'B01', name: 'Main Branch' }]))
    );
    vi.spyOn(approvalsClient, 'list').mockReturnValue(
      of({ items: mockApprovals, totalCount: 2, page: 1, pageSize: 50 })
    );
    vi.spyOn(approvalsClient, 'approve').mockReturnValue(
      of({ ...mockApprovals[0], decision: 'Approved' })
    );
    vi.spyOn(approvalsClient, 'reject').mockReturnValue(
      of({ ...mockApprovals[0], decision: 'Rejected' })
    );
    vi.spyOn(approvalsClient, 'cancel').mockReturnValue(
      of({ ...mockApprovals[1], decision: 'Cancelled' })
    );
    vi.spyOn(approvalsClient, 'create').mockReturnValue(
      of({ ...mockApprovals[0], id: 'app-3' })
    );

    fixture = TestBed.createComponent(ApprovalsAdminComponent);
    component = fixture.componentInstance;
  });

  it('blocks self-approval in UI and allows approving peer requests online-only', async () => {
    fixture.detectChanges();
    await component.loadApprovals();
    fixture.detectChanges();

    const workerItem = component.approvals()[0];
    const ownItem = component.approvals()[1];

    expect(component.canDecide(workerItem)).toBe(true);
    expect(component.canDecide(ownItem)).toBe(false);
    expect(component.isOwnPending(ownItem)).toBe(true);

    // Approve worker request via decision modal
    component.openDecisionModal(workerItem, 'approve');
    component.decisionComment.set('Approved after receipt check');
    await component.submitDecision();

    expect(approvalsClient.approve).toHaveBeenCalledWith('app-1', {
      comment: 'Approved after receipt check',
      isOffline: false,
      expectedRowVersion: 11
    });

    // Cancel own pending request
    await component.cancelRequest(ownItem);
    expect(approvalsClient.cancel).toHaveBeenCalledWith('app-2', {
      comment: 'Cancelled by requester',
      expectedRowVersion: 22
    });
  });

  it('submits numeric values entered and cleared via rendered modal inputs without trim errors', async () => {
    fixture.detectChanges();
    component.openCreateModal();
    fixture.detectChanges();
    await fixture.whenStable();

    const compiled = fixture.nativeElement as HTMLElement;
    const reqInput = compiled.querySelector('#newRequestedValue') as HTMLInputElement;
    const baseInput = compiled.querySelector('#newBaselineValue') as HTMLInputElement;

    reqInput.value = '725.5';
    reqInput.dispatchEvent(new Event('input'));

    baseInput.value = '500';
    baseInput.dispatchEvent(new Event('input'));
    baseInput.value = '';
    baseInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    component.newOperationType.set('NoBillReturn');
    component.newEntityType.set('SaleReturn');
    component.newEntityId.set('RET-10');
    component.newReason.set('Missing receipt');

    await component.submitCreateRequest();

    expect(approvalsClient.create).toHaveBeenCalledWith(
      expect.objectContaining({
        operationType: 'NoBillReturn',
        entityType: 'SaleReturn',
        entityId: 'RET-10',
        requestedValue: 725.5,
        baselineValue: undefined,
        requestReason: 'Missing receipt'
      })
    );
  });

  it('paginates approval list and ignores out-of-order stale filter responses', async () => {
    vi.spyOn(approvalsClient, 'list').mockReturnValue(
      of({ items: mockApprovals, totalCount: 65, page: 1, pageSize: 50 })
    );
    fixture.detectChanges();
    await component.loadApprovals();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(component.totalPages()).toBe(2);
    expect(compiled.querySelector('.pagination-bar')?.textContent).toContain('Page 1 of 2');

    const nextBtn = compiled.querySelector('.btn-next-page') as HTMLButtonElement;
    nextBtn.click();
    await fixture.whenStable();
    expect(approvalsClient.list).toHaveBeenLastCalledWith('Pending', undefined, undefined, 2, 50);

    // Out-of-order response guard: older slower Pending request resolves after newer Approved request
    const staleSubject = new Subject<any>();
    const listSpy = vi.spyOn(approvalsClient, 'list');
    listSpy.mockClear();
    listSpy
      .mockReturnValueOnce(staleSubject.asObservable())
      .mockReturnValueOnce(of({
        items: [{ ...mockApprovals[0], id: 'fresh-approved', decision: 'Approved' }],
        totalCount: 1,
        page: 1,
        pageSize: 50
      }));

    component.setDecisionFilter('Pending');
    component.setDecisionFilter('Approved');
    expect(listSpy).toHaveBeenCalledTimes(2);
    await Promise.resolve();

    // Emit stale response late -> must not overwrite fresh Approved result
    staleSubject.next({ items: [{ ...mockApprovals[1], id: 'stale-pending' }], totalCount: 1, page: 1, pageSize: 50 });
    staleSubject.complete();
    await Promise.resolve();

    expect(component.approvals().map(a => a.id)).toEqual(['fresh-approved']);

    // Page-shrink recovery: on page 2, when last item disappears leaving totalCount = 50, clamp back to page 1 and refetch
    component.currentPage.set(2);
    listSpy.mockClear();
    listSpy
      .mockReturnValueOnce(of({ items: [], totalCount: 50, page: 2, pageSize: 50 }))
      .mockReturnValueOnce(of({ items: mockApprovals, totalCount: 50, page: 1, pageSize: 50 }));

    await component.loadApprovals();

    expect(component.currentPage()).toBe(1);
    expect(component.totalCount()).toBe(50);
    expect(component.approvals().map(a => a.id)).toEqual(['app-1', 'app-2']);
    expect(listSpy).toHaveBeenCalledTimes(2);
    expect(listSpy).toHaveBeenLastCalledWith('Approved', undefined, undefined, 1, 50);
  });
});
