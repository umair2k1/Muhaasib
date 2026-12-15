import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { DevicesAdminComponent } from './devices-admin.component';
import { DevicesClient } from '../../core/api/generated-client';
import type { DeviceDto } from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { getOrCreateWebDeviceId } from '../../core/interceptors/device-id.interceptor';
import { ToastService } from '../../shared/services/toast.service';

describe('DevicesAdminComponent', () => {
  let fixture: ComponentFixture<DevicesAdminComponent>;
  let component: DevicesAdminComponent;
  let devicesClient: DevicesClient;
  let authStore: AuthSignalStore;
  let currentWebDeviceId: string;

  let mockDevices: DeviceDto[];

  beforeEach(async () => {
    localStorage.clear();
    currentWebDeviceId = getOrCreateWebDeviceId();
    mockDevices = [
      {
        id: 'dev-current',
        deviceId: currentWebDeviceId,
        friendlyName: 'Owner Browser',
        platform: 'Web',
        status: 'Approved',
        requestedByUserId: 'owner-1',
        requestedByDisplayName: 'Owner User',
        enrolledAt: new Date('2026-12-15T08:00:00Z'),
        approvedByUserId: 'owner-1',
        approvedByDisplayName: 'Owner User',
        approvedAt: new Date('2026-12-15T08:00:00Z'),
        rowVersion: 1
      },
      {
        id: 'dev-pending',
        deviceId: 'android-pos-2',
        friendlyName: 'Counter 2 Tablet',
        platform: 'Android',
        status: 'Pending',
        requestedByUserId: 'worker-1',
        requestedByDisplayName: 'Worker One',
        enrolledAt: new Date('2026-12-15T09:00:00Z'),
        rowVersion: 3
      },
      {
        id: 'dev-approved',
        deviceId: 'android-pos-3',
        friendlyName: 'Warehouse Scanner',
        platform: 'Android',
        status: 'Approved',
        requestedByUserId: 'worker-2',
        requestedByDisplayName: 'Worker Two',
        enrolledAt: new Date('2026-12-15T07:00:00Z'),
        approvedByUserId: 'owner-1',
        approvedByDisplayName: 'Owner User',
        approvedAt: new Date('2026-12-15T07:05:00Z'),
        rowVersion: 5
      }
    ];

    await TestBed.configureTestingModule({
      imports: [DevicesAdminComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        AuthSignalStore,
        DevicesClient,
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
      displayName: 'Owner User',
      tenantId: 't-1',
      allBranches: true,
      branchIds: ['b-1'],
      permissions: ['users:manage'],
      isOwner: true
    });

    devicesClient = TestBed.inject(DevicesClient);
    vi.spyOn(devicesClient, 'list').mockReturnValue(of(mockDevices));
    vi.spyOn(devicesClient, 'approve').mockReturnValue(of({ ...mockDevices[1], status: 'Approved' }));
    vi.spyOn(devicesClient, 'reject').mockReturnValue(of({ ...mockDevices[1], status: 'Rejected' }));
    vi.spyOn(devicesClient, 'revoke').mockReturnValue(of({ ...mockDevices[2], status: 'Revoked' }));

    fixture = TestBed.createComponent(DevicesAdminComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('renders §18.2 local retention caveat, protects current device from self-revocation, and approves/revokes peers', async () => {
    fixture.detectChanges();
    await component.loadDevices();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const caveat = compiled.querySelector('[data-testid="device-retention-caveat"]');
    expect(caveat?.textContent).toContain('cannot guarantee deletion of local data or exported backups already copied to the device');

    const currentDev = component.devices()[0];
    const pendingDev = component.devices()[1];
    const approvedDev = component.devices()[2];

    expect(component.isCurrentDevice(currentDev)).toBe(true);
    expect(component.canRevoke(currentDev)).toBe(false);
    expect(component.canApproveOrReject(pendingDev)).toBe(true);
    expect(component.canRevoke(approvedDev)).toBe(true);

    // Approve pending device
    component.openActionModal(pendingDev, 'approve');
    component.actionFriendlyName.set('Main Counter Tablet');
    await component.submitAction();
    expect(devicesClient.approve).toHaveBeenCalledWith('dev-pending', {
      friendlyName: 'Main Counter Tablet',
      expectedRowVersion: 3
    });

    // Revoke approved device with reason
    component.openActionModal(approvedDev, 'revoke');
    component.actionReason.set('Lost at warehouse');
    await component.submitAction();
    expect(devicesClient.revoke).toHaveBeenCalledWith('dev-approved', {
      reason: 'Lost at warehouse',
      expectedRowVersion: 5
    });
  });

  it('ignores stale out-of-order filter responses when switching status tabs rapidly', async () => {
    const staleSubject = new Subject<DeviceDto[]>();
    const listSpy = vi.spyOn(devicesClient, 'list');
    listSpy.mockClear();
    listSpy
      .mockReturnValueOnce(staleSubject.asObservable())
      .mockReturnValueOnce(of([mockDevices[2]]));

    component.setStatusFilter('Pending');
    component.setStatusFilter('Approved');
    await Promise.resolve();

    staleSubject.next([mockDevices[1]]);
    staleSubject.complete();
    await Promise.resolve();

    expect(component.devices().map(d => d.id)).toEqual(['dev-approved']);
  });

  it('prevents dismissing or replacing the active modal while a decision submission is in flight', async () => {
    const pendingApprove$ = new Subject<DeviceDto>();
    vi.spyOn(devicesClient, 'approve').mockReturnValueOnce(pendingApprove$.asObservable());

    fixture.detectChanges();
    await component.loadDevices();
    fixture.detectChanges();

    const pendingDev = component.devices()[1];
    const approvedDev = component.devices()[2];

    component.openActionModal(pendingDev, 'approve');
    component.actionFriendlyName.set('In-Flight Device');
    const submitPromise = component.submitAction();
    fixture.detectChanges();

    expect(component.isSubmittingAction()).toBe(true);

    // Attempt to dismiss or open a different device's modal while submitting -> ignored
    component.closeActionModal();
    component.openActionModal(approvedDev, 'revoke');
    expect(component.actionModalDevice()?.id).toBe('dev-pending');
    expect(component.actionModalMode()).toBe('approve');

    pendingApprove$.next({ ...pendingDev, status: 'Approved', friendlyName: 'In-Flight Device' });
    pendingApprove$.complete();
    await submitPromise;

    expect(component.isSubmittingAction()).toBe(false);
    expect(component.actionModalDevice()).toBeNull();
  });
});
