import { Component, inject, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { BranchContextService } from '../../core/branch/branch-context.service';
import { BrandingSignalStore } from '../../core/branding/branding-signal-store';
import { getOrCreateWebDeviceId } from '../../core/interceptors/device-id.interceptor';

interface LoginResponse {
  accessToken: string;
  expiresAt: string;
  userId: string;
  displayName: string;
  tenantId: string;
  allBranches: boolean;
  branchIds: string[];
  permissions: string[];
  isOwner?: boolean;
}

interface LoginErrorPayload {
  code?: string;
  title?: string;
  message?: string;
  deviceId?: string;
  enrollmentStatus?: string;
}

interface EnrollResponse {
  id: string;
  deviceId: string;
  friendlyName: string;
  platform: string;
  status: string;
}

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [ReactiveFormsModule, FormsModule],
  templateUrl: './login.component.html',
  styleUrl: './login.component.scss'
})
export class LoginComponent {
  private readonly fb = inject(FormBuilder);
  private readonly http = inject(HttpClient);
  private readonly authStore = inject(AuthSignalStore);
  private readonly branchContext = inject(BranchContextService);
  private readonly router = inject(Router);
  readonly branding = inject(BrandingSignalStore);

  readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
    tenantId: ['']
  });

  readonly isSubmitting = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  readonly enrollmentStatus = signal<'Pending' | 'Rejected' | 'Revoked' | null>(null);
  readonly enrollmentDeviceId = signal<string | null>(null);
  readonly deviceFriendlyName = signal<string>('');
  readonly enrollmentNotice = signal<string | null>(null);
  readonly isEnrolling = signal<boolean>(false);

  submit(): void {
    if (this.form.invalid) {
      return;
    }

    this.isSubmitting.set(true);
    this.errorMessage.set(null);
    this.enrollmentNotice.set(null);

    const val = this.form.getRawValue();
    const payload: { email: string; password: string; tenantId?: string } = {
      email: val.email,
      password: val.password
    };
    if (val.tenantId && val.tenantId.trim()) {
      payload.tenantId = val.tenantId.trim();
    }

    this.http.post<LoginResponse>('/api/auth/login', payload, { withCredentials: true }).subscribe({
      next: (response) => {
        this.enrollmentStatus.set(null);
        this.enrollmentDeviceId.set(null);
        this.authStore.setAuthenticated({
          accessToken: response.accessToken,
          expiresAt: response.expiresAt,
          userId: response.userId,
          displayName: response.displayName,
          tenantId: response.tenantId,
          allBranches: response.allBranches,
          branchIds: response.branchIds || [],
          permissions: response.permissions || [],
          isOwner: Boolean(response.isOwner)
        });
        this.branchContext.setCurrentBranchId(null);
        this.isSubmitting.set(false);
        this.router.navigateByUrl('/pos');
      },
      error: (err: { error?: LoginErrorPayload }) => {
        this.isSubmitting.set(false);
        const code = err?.error?.code;
        if (code === 'device_pending_approval' || code === 'device_rejected' || code === 'device_revoked') {
          this.enrollmentStatus.set(
            code === 'device_pending_approval' ? 'Pending' : code === 'device_rejected' ? 'Rejected' : 'Revoked'
          );
          this.enrollmentDeviceId.set(err?.error?.deviceId || getOrCreateWebDeviceId());
        } else {
          this.enrollmentStatus.set(null);
          this.enrollmentDeviceId.set(null);
        }
        this.errorMessage.set(err?.error?.title || err?.error?.message || 'Login failed. Please check your credentials.');
      }
    });
  }

  requestEnrollment(): void {
    if (this.form.invalid || this.isEnrolling()) {
      return;
    }

    this.isEnrolling.set(true);
    this.enrollmentNotice.set(null);
    const val = this.form.getRawValue();
    const body: {
      email: string;
      password: string;
      friendlyName?: string;
      platform: string;
      tenantId?: string;
    } = {
      email: val.email,
      password: val.password,
      friendlyName: this.deviceFriendlyName().trim() || undefined,
      platform: 'Web'
    };
    if (val.tenantId && val.tenantId.trim()) {
      body.tenantId = val.tenantId.trim();
    }

    this.http.post<EnrollResponse>('/api/devices/enroll', body).subscribe({
      next: (resp) => {
        this.isEnrolling.set(false);
        this.enrollmentDeviceId.set(resp.deviceId);
        if (resp.status === 'Approved') {
          this.enrollmentStatus.set(null);
          this.enrollmentNotice.set('Device approved! Signing in...');
          this.submit();
        } else {
          this.enrollmentStatus.set('Pending');
          this.enrollmentNotice.set(
            `Enrollment request updated for "${resp.friendlyName}" (${resp.deviceId}). Ask an owner to approve it in Admin -> Devices.`
          );
        }
      },
      error: (err: { error?: LoginErrorPayload }) => {
        this.isEnrolling.set(false);
        this.errorMessage.set(err?.error?.title || err?.error?.message || 'Failed to submit device enrollment request.');
      }
    });
  }
}
