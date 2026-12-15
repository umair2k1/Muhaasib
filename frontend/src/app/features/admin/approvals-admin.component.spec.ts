import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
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
      decision: 'Pending'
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
      decision: 'Pending'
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
      isOffline: false
    });

    // Cancel own pending request
    await component.cancelRequest(ownItem);
    expect(approvalsClient.cancel).toHaveBeenCalledWith('app-2', {
      comment: 'Cancelled by requester'
    });
  });

  it('submits a new approval request from the modal', async () => {
    fixture.detectChanges();
    component.openCreateModal();
    component.newOperationType.set('NoBillReturn');
    component.newEntityType.set('SaleReturn');
    component.newEntityId.set('RET-10');
    component.newRequestedValue.set('450');
    component.newReason.set('Missing receipt');

    await component.submitCreateRequest();

    expect(approvalsClient.create).toHaveBeenCalledWith(
      expect.objectContaining({
        operationType: 'NoBillReturn',
        entityType: 'SaleReturn',
        entityId: 'RET-10',
        requestedValue: 450,
        requestReason: 'Missing receipt'
      })
    );
  });
});
