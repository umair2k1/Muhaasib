import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { RolesAdminComponent } from './roles-admin.component';
import type { RoleItem } from './roles-admin.component';
import { RolesClient } from '../../core/api/generated-client';
import type { FileResponse } from '../../core/api/generated-client';
import { ToastService } from '../../shared/services/toast.service';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { PERMISSION_CODES } from '../../core/permissions/permission-catalog';

describe('RolesAdminComponent', () => {
  let fixture: ComponentFixture<RolesAdminComponent>;
  let component: RolesAdminComponent;
  let rolesClient: RolesClient;
  let authStore: AuthSignalStore;

  function createFileResponse(payload: unknown): FileResponse {
    const json = JSON.stringify(payload);
    return {
      data: new Blob([json], { type: 'application/json' }),
      status: 200,
      fileName: 'response.json',
      headers: {}
    } as unknown as FileResponse;
  }

  const mockRoles: RoleItem[] = [
    {
      id: 'role-1',
      name: 'Cashier',
      permissions: ['pos:checkout', 'sales:discount:apply']
    },
    {
      id: 'role-2',
      name: 'Inventory Auditor',
      permissions: ['inventory:manage', 'inventory:adjustments', 'inventory:cost:view']
    }
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RolesAdminComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        AuthSignalStore,
        RolesClient,
        {
          provide: ToastService,
          useValue: {
            success: vi.fn(),
            error: vi.fn(),
            info: vi.fn(),
            warning: vi.fn()
          }
        }
      ]
    }).compileComponents();

    rolesClient = TestBed.inject(RolesClient);
    authStore = TestBed.inject(AuthSignalStore);
    authStore.setAuthenticated({
      accessToken: 'owner-tok',
      expiresAt: '2026-12-31T00:00:00Z',
      userId: 'owner-1',
      displayName: 'Owner',
      tenantId: 't-1',
      allBranches: true,
      branchIds: ['b-1'],
      permissions: ['users:manage'],
      isOwner: true
    });

    vi.spyOn(rolesClient, 'list').mockReturnValue(
      of(createFileResponse(mockRoles))
    );
    vi.spyOn(rolesClient, 'create').mockReturnValue(
      of(createFileResponse({ id: 'role-3' }))
    );
    vi.spyOn(rolesClient, 'update').mockReturnValue(
      of(createFileResponse({}))
    );

    fixture = TestBed.createComponent(RolesAdminComponent);
    component = fixture.componentInstance;
  });

  it('renders existing roles and lists their permission counts', async () => {
    fixture.detectChanges();
    await component.loadRoles();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.col-role-name')?.textContent).toContain('Cashier');
    expect(compiled.querySelector('.col-perm-count')?.textContent).toContain('2 / 16');
  });

  it('permission matrix UI displays all 16 fixed permission codes and submits selected subset', async () => {
    fixture.detectChanges();
    await component.loadRoles();
    fixture.detectChanges();

    component.openCreateModal();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;

    // Verify matrix grid has exactly 16 permission rows
    const matrixRows = compiled.querySelectorAll('.matrix-row');
    expect(matrixRows.length).toBe(16);

    // Verify all 16 catalog codes are present in the component definition
    expect(component.allCodes.length).toBe(16);
    expect(component.permissionDefinitions.length).toBe(16);
    for (const code of PERMISSION_CODES) {
      expect(component.allCodes).toContain(code);
    }

    // Set role name and select a specific subset of permissions
    component.newRoleName.set('Store Supervisor');
    component.clearAllPermissions();
    component.togglePermission('settings:manage');
    component.togglePermission('inventory:cost:view');
    component.togglePermission('pos:checkout');

    expect(component.selectedPermissionCodes().length).toBe(3);

    // Submit role creation
    await component.submitCreateRole();

    expect(rolesClient.create).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Store Supervisor',
        permissionCodes: ['settings:manage', 'inventory:cost:view', 'pos:checkout']
      })
    );
  });

  it('Select All selects all 16 permission codes', () => {
    component.openCreateModal();
    component.clearAllPermissions();
    expect(component.selectedPermissionCodes().length).toBe(0);

    component.selectAllPermissions();
    expect(component.selectedPermissionCodes().length).toBe(16);
  });

  it('edits an existing non-owner role permission matrix via PUT /api/roles/{id}', async () => {
    fixture.detectChanges();
    await component.loadRoles();
    fixture.detectChanges();

    const cashierRole = component.roles()[0];
    component.openEditModal(cashierRole);
    component.togglePermission('inventory:manage');

    await component.submitCreateRole();

    expect(rolesClient.update).toHaveBeenCalledWith(
      'role-1',
      expect.objectContaining({
        name: 'Cashier',
        permissionCodes: ['pos:checkout', 'sales:discount:apply', 'inventory:manage']
      })
    );
  });

  it('shows Edit Matrix button only for Owners and displays Owner Only notice for Workers', async () => {
    fixture.detectChanges();
    await component.loadRoles();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelectorAll('.btn-edit-role').length).toBe(2);

    authStore.setAuthenticated({
      accessToken: 'worker-tok',
      expiresAt: '2026-12-31T00:00:00Z',
      userId: 'worker-1',
      displayName: 'Worker',
      tenantId: 't-1',
      allBranches: true,
      branchIds: ['b-1'],
      permissions: ['users:manage'],
      isOwner: false
    });
    fixture.detectChanges();

    expect(compiled.querySelectorAll('.btn-edit-role').length).toBe(0);
    expect(compiled.textContent).toContain('Owner Only');
  });
});
