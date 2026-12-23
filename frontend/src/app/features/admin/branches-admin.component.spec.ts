import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { BranchesAdminComponent } from './branches-admin.component';
import type { BranchItem } from './branches-admin.component';
import { BranchesClient, LocationTypesClient } from '../../core/api/generated-client';
import type { FileResponse } from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { ToastService } from '../../shared/services/toast.service';

describe('BranchesAdminComponent', () => {
  let fixture: ComponentFixture<BranchesAdminComponent>;
  let component: BranchesAdminComponent;
  let branchesClient: BranchesClient;
  let locationTypesClient: LocationTypesClient;

  function createFileResponse(payload: unknown): FileResponse {
    const json = JSON.stringify(payload);
    return {
      data: new Blob([json], { type: 'application/json' }),
      status: 200,
      fileName: 'response.json',
      headers: {}
    } as unknown as FileResponse;
  }

  const mockBranches: BranchItem[] = [
    {
      id: 'branch-1',
      code: 'MAIN',
      name: 'Main Flagship',
      address: '100 Tech Park',
      phone: '9876543210',
      email: 'main@store.com',
      gstin: '29AAAAA0000A1Z5',
      isActive: true
    }
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [BranchesAdminComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        BranchesClient,
        LocationTypesClient,
        AuthSignalStore,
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

    branchesClient = TestBed.inject(BranchesClient);
    locationTypesClient = TestBed.inject(LocationTypesClient);

    vi.spyOn(branchesClient, 'list').mockReturnValue(
      of(mockBranches.map(b => ({
        ...b,
        address: b.address ?? undefined,
        phone: b.phone ?? undefined,
        email: b.email ?? undefined,
        gstin: b.gstin ?? undefined,
        locationTypeId: b.locationTypeId ?? undefined
      })))
    );
    vi.spyOn(branchesClient, 'create').mockReturnValue(
      of({ id: 'branch-2' })
    );
    vi.spyOn(branchesClient, 'update').mockReturnValue(
      of(undefined)
    );
    vi.spyOn(locationTypesClient, 'list').mockReturnValue(
      of(createFileResponse([
        { id: 'lt-shop', code: 'Shop', name: 'Retail Shop', maintainsCashBalance: true, holdsInventory: true, isBuiltIn: true, isActive: true },
        { id: 'lt-gd', code: 'Godown', name: 'Central Godown', maintainsCashBalance: false, holdsInventory: true, isBuiltIn: true, isActive: true }
      ]))
    );
    vi.spyOn(locationTypesClient, 'create').mockReturnValue(
      of({ id: 'lt-custom' })
    );

    fixture = TestBed.createComponent(BranchesAdminComponent);
    component = fixture.componentInstance;
  });

  it('renders branches list and performs branch creation', async () => {
    fixture.detectChanges();
    await component.loadBranches();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.col-code')?.textContent).toContain('MAIN');
    expect(compiled.querySelector('.col-name')?.textContent).toContain('Main Flagship');

    // Create branch
    component.openCreateModal();
    component.formCode.set('EAST01');
    component.formName.set('East Branch');
    component.formAddress.set('50 Eastern Ring Rd');
    component.formPhone.set('9123456789');

    await component.saveBranch();

    expect(branchesClient.create).toHaveBeenCalledWith(
      expect.objectContaining({
        code: 'EAST01',
        name: 'East Branch',
        address: '50 Eastern Ring Rd',
        phone: '9123456789'
      })
    );
  });

  it('updates an existing branch', async () => {
    fixture.detectChanges();
    await component.loadBranches();
    fixture.detectChanges();

    const branch = component.branches()[0];
    component.openEditModal(branch);

    component.formName.set('Main Flagship Renamed');
    component.formIsActive.set(false);

    await component.saveBranch();

    expect(branchesClient.update).toHaveBeenCalledWith(
      branch.id,
      expect.objectContaining({
        name: 'Main Flagship Renamed',
        isActive: false
      })
    );
  });

  it('creates custom location types and non-shop Godown locations', async () => {
    fixture.detectChanges();
    await component.loadLocationTypes();

    component.openCreateTypeModal();
    component.typeCode.set('SeasonalStall');
    component.typeName.set('Festival Pop-Up');
    component.typeMaintainsCash.set(false);
    component.typeHoldsInventory.set(true);

    await component.saveLocationType();

    expect(locationTypesClient.create).toHaveBeenCalledWith(
      expect.objectContaining({
        code: 'SeasonalStall',
        name: 'Festival Pop-Up',
        maintainsCashBalance: false,
        holdsInventory: true
      })
    );

    component.openCreateModal();
    component.formCode.set('GD1');
    component.formName.set('Central Godown');
    component.formLocationType.set('Godown');
    await component.saveBranch();

    expect(branchesClient.create).toHaveBeenCalledWith(
      expect.objectContaining({
        code: 'GD1',
        name: 'Central Godown',
        locationType: 'Godown',
        locationTypeId: 'lt-gd'
      })
    );
  });

  it('formats independent cash/inventory capabilities and disables cash checkbox on all built-in types', async () => {
    fixture.detectChanges();
    await component.loadLocationTypes();
    fixture.detectChanges();

    expect(component.formatCapabilities({
      id: 'b-cash-only', code: 'CC1', name: 'Cash Desk', isActive: true,
      maintainsCashBalance: true, holdsInventory: false
    })).toBe('Cash Ledger Only (No Retail Stock)');
    expect(component.formatCapabilities({
      id: 'b-stock-only', code: 'GD1', name: 'Godown', isActive: true,
      maintainsCashBalance: false, holdsInventory: true
    })).toBe('Stock Only (No Retail POS)');
    expect(component.formatCapabilities({
      id: 'b-both', code: 'B01', name: 'Shop', isActive: true,
      maintainsCashBalance: true, holdsInventory: true
    })).toBe('POS Cash + Stock');

    // Editing built-in Godown disables typeMaintainsCash checkbox
    const godownType = component.locationTypes().find(t => t.code === 'Godown')!;
    component.openEditTypeModal(godownType);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const cashCheckbox = compiled.querySelector('input[name="typeMaintainsCash"]') as HTMLInputElement;
    expect(component.editingTypeIsBuiltIn()).toBe(true);
    expect(cashCheckbox.disabled).toBe(true);

    // Custom type leaves typeMaintainsCash editable
    component.openEditTypeModal({
      id: 'lt-custom', code: 'Stall', name: 'Stall',
      maintainsCashBalance: false, holdsInventory: true, isBuiltIn: false, isActive: true
    });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const customCashCheckbox = compiled.querySelector('input[name="typeMaintainsCash"]') as HTMLInputElement;
    expect(component.editingTypeIsBuiltIn()).toBe(false);
    expect(customCashCheckbox.disabled).toBe(false);
  });
});
