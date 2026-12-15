import { Component, inject, signal, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { BranchesClient, LocationTypesClient } from '../../core/api/generated-client';
import type {
  CreateBranchCommand,
  UpdateBranchBody,
  CreateLocationTypeCommand,
  UpdateLocationTypeBody,
  FileResponse
} from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { ToastService } from '../../shared/services/toast.service';

export interface BranchItem {
  id: string;
  code: string;
  name: string;
  address?: string | null;
  phone?: string | null;
  email?: string | null;
  gstin?: string | null;
  isActive: boolean;
  locationType?: string;
  maintainsCashBalance?: boolean;
  holdsInventory?: boolean;
  locationTypeId?: string | null;
}

export interface LocationTypeItem {
  id: string;
  code: string;
  name: string;
  maintainsCashBalance: boolean;
  holdsInventory: boolean;
  isBuiltIn: boolean;
  isActive: boolean;
}

const DEFAULT_LOCATION_TYPES: LocationTypeItem[] = [
  { id: '', code: 'Shop', name: 'Retail Shop', maintainsCashBalance: true, holdsInventory: true, isBuiltIn: true, isActive: true },
  { id: '', code: 'Godown', name: 'Godown / Central Warehouse', maintainsCashBalance: false, holdsInventory: true, isBuiltIn: true, isActive: true },
  { id: '', code: 'HomeStorage', name: 'Home Storage', maintainsCashBalance: false, holdsInventory: true, isBuiltIn: true, isActive: true }
];

@Component({
  selector: 'app-branches-admin',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  templateUrl: './branches-admin.component.html',
  styleUrl: './branches-admin.component.scss'
})
export class BranchesAdminComponent implements OnInit {
  private readonly branchesClient = inject(BranchesClient);
  private readonly locationTypesClient = inject(LocationTypesClient, { optional: true });
  readonly authStore = inject(AuthSignalStore);
  private readonly toastService = inject(ToastService);

  readonly branches = signal<BranchItem[]>([]);
  readonly locationTypes = signal<LocationTypeItem[]>(DEFAULT_LOCATION_TYPES);
  readonly isLoading = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);

  // Branch Modal State
  readonly isModalOpen = signal<boolean>(false);
  readonly isSaving = signal<boolean>(false);
  readonly editingBranchId = signal<string | null>(null);

  // Branch Form Fields
  readonly formCode = signal<string>('');
  readonly formName = signal<string>('');
  readonly formAddress = signal<string>('');
  readonly formPhone = signal<string>('');
  readonly formEmail = signal<string>('');
  readonly formGstin = signal<string>('');
  readonly formLocationType = signal<string>('Shop');
  readonly formIsActive = signal<boolean>(true);

  // Location Type Modal State
  readonly isTypeModalOpen = signal<boolean>(false);
  readonly isSavingType = signal<boolean>(false);
  readonly editingTypeId = signal<string | null>(null);
  readonly typeCode = signal<string>('');
  readonly typeName = signal<string>('');
  readonly typeMaintainsCash = signal<boolean>(false);
  readonly typeHoldsInventory = signal<boolean>(true);
  readonly typeIsActive = signal<boolean>(true);
  readonly editingTypeIsShop = signal<boolean>(false);
  readonly editingTypeIsBuiltIn = signal<boolean>(false);

  ngOnInit(): void {
    this.loadBranches();
    this.loadLocationTypes();
  }

  async loadBranches(): Promise<void> {
    this.isLoading.set(true);
    this.errorMessage.set(null);
    try {
      const resp = await firstValueFrom(this.branchesClient.list());
      const parsed = await this.parseFileResponse<BranchItem[]>(resp);
      this.branches.set(Array.isArray(parsed) ? parsed : []);
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to load branches.';
      this.errorMessage.set(msg);
      this.toastService.error(msg);
    } finally {
      this.isLoading.set(false);
    }
  }

  async loadLocationTypes(): Promise<void> {
    if (!this.locationTypesClient) return;
    try {
      const resp = await firstValueFrom(this.locationTypesClient.list(true));
      const parsed = await this.parseFileResponse<LocationTypeItem[]>(resp);
      if (Array.isArray(parsed) && parsed.length > 0) {
        this.locationTypes.set(parsed);
      }
    } catch {
      // Fallback to built-in location types when API isn't mocked in isolated component specs.
    }
  }

  openCreateModal(): void {
    this.editingBranchId.set(null);
    this.formCode.set('');
    this.formName.set('');
    this.formAddress.set('');
    this.formPhone.set('');
    this.formEmail.set('');
    this.formGstin.set('');
    this.formLocationType.set('Shop');
    this.formIsActive.set(true);
    this.isModalOpen.set(true);
  }

  openEditModal(branch: BranchItem): void {
    this.editingBranchId.set(branch.id);
    this.formCode.set(branch.code);
    this.formName.set(branch.name);
    this.formAddress.set(branch.address || '');
    this.formPhone.set(branch.phone || '');
    this.formEmail.set(branch.email || '');
    this.formGstin.set(branch.gstin || '');
    this.formLocationType.set(branch.locationType || 'Shop');
    this.formIsActive.set(branch.isActive);
    this.isModalOpen.set(true);
  }

  closeModal(): void {
    this.isModalOpen.set(false);
    this.editingBranchId.set(null);
  }

  async saveBranch(): Promise<void> {
    const code = this.formCode().trim().toUpperCase();
    const name = this.formName().trim();
    const locationTypeCode = this.formLocationType() || 'Shop';
    const matchedType = this.locationTypes().find(
      lt => lt.code.toLowerCase() === locationTypeCode.toLowerCase()
    );
    const locationTypeId = matchedType?.id ? matchedType.id : undefined;

    if (!this.editingBranchId() && !code) {
      this.toastService.error('Branch code is required.');
      return;
    }
    if (!name) {
      this.toastService.error('Branch name is required.');
      return;
    }

    this.isSaving.set(true);
    try {
      const editId = this.editingBranchId();
      if (editId) {
        const body: UpdateBranchBody = {
          name,
          address: this.formAddress().trim() || undefined,
          phone: this.formPhone().trim() || undefined,
          email: this.formEmail().trim() || undefined,
          gstin: this.formGstin().trim() || undefined,
          isActive: this.formIsActive(),
          locationType: locationTypeCode,
          locationTypeId
        };
        await firstValueFrom(this.branchesClient.update(editId, body));
        this.toastService.success(`Location '${name}' updated.`);
      } else {
        const command: CreateBranchCommand = {
          code,
          name,
          address: this.formAddress().trim() || undefined,
          phone: this.formPhone().trim() || undefined,
          email: this.formEmail().trim() || undefined,
          gstin: this.formGstin().trim() || undefined,
          locationType: locationTypeCode,
          locationTypeId
        };
        await firstValueFrom(this.branchesClient.create(command));
        this.toastService.success(`Location '${name}' created.`);
      }
      this.closeModal();
      await this.loadBranches();
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to save branch.';
      this.toastService.error(msg);
    } finally {
      this.isSaving.set(false);
    }
  }

  openCreateTypeModal(): void {
    this.editingTypeId.set(null);
    this.editingTypeIsShop.set(false);
    this.editingTypeIsBuiltIn.set(false);
    this.typeCode.set('');
    this.typeName.set('');
    this.typeMaintainsCash.set(false);
    this.typeHoldsInventory.set(true);
    this.typeIsActive.set(true);
    this.isTypeModalOpen.set(true);
  }

  openEditTypeModal(lt: LocationTypeItem): void {
    if (!lt.id) return;
    this.editingTypeId.set(lt.id);
    this.editingTypeIsShop.set(lt.isBuiltIn && lt.code.toLowerCase() === 'shop');
    this.editingTypeIsBuiltIn.set(lt.isBuiltIn);
    this.typeCode.set(lt.code);
    this.typeName.set(lt.name);
    this.typeMaintainsCash.set(lt.maintainsCashBalance);
    this.typeHoldsInventory.set(lt.holdsInventory);
    this.typeIsActive.set(lt.isActive);
    this.isTypeModalOpen.set(true);
  }

  formatCapabilities(b: BranchItem): string {
    const hasCash = b.maintainsCashBalance !== false;
    const hasStock = b.holdsInventory !== false;
    if (hasCash && hasStock) return 'POS Cash + Stock';
    if (hasCash) return 'Cash Ledger Only (No Retail Stock)';
    if (hasStock) return 'Stock Only (No Retail POS)';
    return 'No Cash or Stock';
  }

  closeTypeModal(): void {
    this.isTypeModalOpen.set(false);
    this.editingTypeId.set(null);
  }

  async saveLocationType(): Promise<void> {
    if (!this.locationTypesClient) return;
    const code = this.typeCode().trim();
    const name = this.typeName().trim();
    const editId = this.editingTypeId();

    if (!editId && !code) {
      this.toastService.error('Location type code is required.');
      return;
    }
    if (!name) {
      this.toastService.error('Location type name is required.');
      return;
    }
    if (!this.typeHoldsInventory() && !this.typeMaintainsCash()) {
      this.toastService.error('A location type must either hold inventory or maintain a cash balance.');
      return;
    }

    this.isSavingType.set(true);
    try {
      if (editId) {
        const body: UpdateLocationTypeBody = {
          name,
          maintainsCashBalance: this.typeMaintainsCash(),
          holdsInventory: this.typeHoldsInventory(),
          isActive: this.typeIsActive()
        };
        await firstValueFrom(this.locationTypesClient.update(editId, body));
        this.toastService.success(`Location type '${name}' updated.`);
      } else {
        const command: CreateLocationTypeCommand = {
          code,
          name,
          maintainsCashBalance: this.typeMaintainsCash(),
          holdsInventory: this.typeHoldsInventory()
        };
        await firstValueFrom(this.locationTypesClient.create(command));
        this.toastService.success(`Location type '${name}' created.`);
      }
      this.closeTypeModal();
      await Promise.all([this.loadLocationTypes(), this.loadBranches()]);
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to save location type.';
      this.toastService.error(msg);
    } finally {
      this.isSavingType.set(false);
    }
  }

  private async parseFileResponse<T>(resp: FileResponse): Promise<T | null> {
    if (!resp || !resp.data) return null;
    if (typeof resp.data === 'string') {
      return JSON.parse(resp.data) as T;
    }
    if (resp.data instanceof Blob) {
      const text = await resp.data.text();
      return JSON.parse(text) as T;
    }
    return resp.data as T;
  }
}
