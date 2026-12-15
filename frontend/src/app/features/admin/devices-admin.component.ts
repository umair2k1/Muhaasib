import { Component, inject, signal, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { DevicesClient } from '../../core/api/generated-client';
import type { DeviceDto } from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { getOrCreateWebDeviceId } from '../../core/interceptors/device-id.interceptor';
import { PzDatePipe } from '../../shared/pipes/ist-date.pipe';
import { ToastService } from '../../shared/services/toast.service';

@Component({
  selector: 'app-devices-admin',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, PzDatePipe],
  templateUrl: './devices-admin.component.html',
  styleUrl: './devices-admin.component.scss'
})
export class DevicesAdminComponent implements OnInit {
  private readonly devicesClient = inject(DevicesClient);
  readonly authStore = inject(AuthSignalStore);
  private readonly toastService = inject(ToastService);

  readonly currentDeviceId = getOrCreateWebDeviceId();
  readonly devices = signal<DeviceDto[]>([]);
  readonly statusFilter = signal<string>('');
  readonly isLoading = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  private loadRequestSeq = 0;

  // Action modal state (approve / reject / revoke)
  readonly actionModalDevice = signal<DeviceDto | null>(null);
  readonly actionModalMode = signal<'approve' | 'reject' | 'revoke'>('approve');
  readonly actionFriendlyName = signal<string>('');
  readonly actionReason = signal<string>('');
  readonly isSubmittingAction = signal<boolean>(false);

  ngOnInit(): void {
    this.loadDevices();
  }

  async loadDevices(): Promise<void> {
    const reqId = ++this.loadRequestSeq;
    this.isLoading.set(true);
    this.errorMessage.set(null);
    try {
      const status = this.statusFilter() || undefined;
      const result = await firstValueFrom(this.devicesClient.list(status));
      if (reqId !== this.loadRequestSeq) return;
      this.devices.set(Array.isArray(result) ? result : []);
    } catch (err: unknown) {
      if (reqId !== this.loadRequestSeq) return;
      const msg = err instanceof Error ? err.message : 'Failed to load enrolled devices.';
      this.errorMessage.set(msg);
      this.toastService.error(msg);
    } finally {
      if (reqId === this.loadRequestSeq) {
        this.isLoading.set(false);
      }
    }
  }

  setStatusFilter(status: string): void {
    this.statusFilter.set(status);
    this.loadDevices();
  }

  isCurrentDevice(device: DeviceDto): boolean {
    return device.deviceId === this.currentDeviceId;
  }

  canApproveOrReject(device: DeviceDto): boolean {
    return this.authStore.isOwner()
      && device.status === 'Pending'
      && !this.isCurrentDevice(device);
  }

  canRevoke(device: DeviceDto): boolean {
    return this.authStore.isOwner()
      && (device.status === 'Approved' || device.status === 'Pending')
      && !this.isCurrentDevice(device);
  }

  openActionModal(device: DeviceDto, mode: 'approve' | 'reject' | 'revoke'): void {
    if (this.isSubmittingAction()) return;
    this.actionModalDevice.set(device);
    this.actionModalMode.set(mode);
    this.actionFriendlyName.set(device.friendlyName || '');
    this.actionReason.set('');
  }

  closeActionModal(): void {
    if (this.isSubmittingAction()) return;
    this.actionModalDevice.set(null);
    this.actionFriendlyName.set('');
    this.actionReason.set('');
  }

  async submitAction(): Promise<void> {
    const device = this.actionModalDevice();
    if (!device?.id || this.isSubmittingAction()) return;

    const modalDeviceId = device.id;
    const mode = this.actionModalMode();
    this.isSubmittingAction.set(true);
    let succeeded = false;
    try {
      if (mode === 'approve') {
        const friendlyName = this.actionFriendlyName().trim() || undefined;
        await firstValueFrom(this.devicesClient.approve(modalDeviceId, {
          friendlyName,
          expectedRowVersion: device.rowVersion
        }));
        this.toastService.success(`Device '${friendlyName || device.friendlyName}' approved.`);
      } else if (mode === 'reject') {
        const reason = this.actionReason().trim() || undefined;
        await firstValueFrom(this.devicesClient.reject(modalDeviceId, {
          reason,
          expectedRowVersion: device.rowVersion
        }));
        this.toastService.success(`Device '${device.friendlyName}' rejected.`);
      } else {
        const reason = this.actionReason().trim() || undefined;
        await firstValueFrom(this.devicesClient.revoke(modalDeviceId, {
          reason,
          expectedRowVersion: device.rowVersion
        }));
        this.toastService.success(`Device '${device.friendlyName}' revoked immediately.`);
      }
      succeeded = true;
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to update device status.';
      this.toastService.error(msg);
    } finally {
      this.isSubmittingAction.set(false);
    }

    if (succeeded) {
      if (this.actionModalDevice()?.id === modalDeviceId && this.actionModalMode() === mode) {
        this.closeActionModal();
      }
      await this.loadDevices();
    }
  }
}
