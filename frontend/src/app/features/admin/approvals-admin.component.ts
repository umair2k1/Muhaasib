import { Component, inject, signal, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApprovalsClient, BranchesClient } from '../../core/api/generated-client';
import type {
  ApprovalRequestDto,
  CreateApprovalBody,
  FileResponse
} from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { BranchContextService } from '../../core/branch/branch-context.service';
import { ToastService } from '../../shared/services/toast.service';

export interface ApprovalBranchOption {
  id: string;
  code: string;
  name: string;
}

export const APPROVAL_OPERATION_OPTIONS = [
  'NoBillReturn',
  'ExcessDiscount',
  'BelowMspSale',
  'PriceSuggestion',
  'CreditLimitBreach',
  'CashDiscrepancy',
  'ShopDayReopen',
  'SavingsWithdrawal',
  'SavingsTransfer',
  'SavingsUdhaarSettlement',
  'EmployeeAdvance',
  'ExpenseThreshold',
  'SupplierPaymentThreshold',
  'CompletedSaleCorrection'
] as const;

@Component({
  selector: 'app-approvals-admin',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  templateUrl: './approvals-admin.component.html',
  styleUrl: './approvals-admin.component.scss'
})
export class ApprovalsAdminComponent implements OnInit {
  private readonly approvalsClient = inject(ApprovalsClient);
  private readonly branchesClient = inject(BranchesClient, { optional: true });
  readonly authStore = inject(AuthSignalStore);
  private readonly branchContext = inject(BranchContextService);
  private readonly toastService = inject(ToastService);

  readonly operationOptions = APPROVAL_OPERATION_OPTIONS;
  readonly approvals = signal<ApprovalRequestDto[]>([]);
  readonly totalCount = signal<number>(0);
  readonly branches = signal<ApprovalBranchOption[]>([]);
  readonly isLoading = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);

  // Filters
  readonly decisionFilter = signal<string>('Pending');
  readonly branchFilter = signal<string>('');

  // Create Request Modal
  readonly isCreateModalOpen = signal<boolean>(false);
  readonly isSubmittingCreate = signal<boolean>(false);
  readonly newOperationType = signal<string>('ExcessDiscount');
  readonly newEntityType = signal<string>('Sale');
  readonly newEntityId = signal<string>('');
  readonly newBranchId = signal<string>('');
  readonly newRequestedValue = signal<string>('');
  readonly newBaselineValue = signal<string>('');
  readonly newReason = signal<string>('');

  // Decision Modal (Approve / Reject)
  readonly decisionModalItem = signal<ApprovalRequestDto | null>(null);
  readonly decisionModalMode = signal<'approve' | 'reject'>('approve');
  readonly decisionComment = signal<string>('');
  readonly isSubmittingDecision = signal<boolean>(false);

  ngOnInit(): void {
    this.loadBranches();
    this.loadApprovals();
  }

  async loadBranches(): Promise<void> {
    if (!this.branchesClient) return;
    try {
      const resp = await firstValueFrom(this.branchesClient.list());
      const parsed = await this.parseFileResponse<ApprovalBranchOption[]>(resp);
      this.branches.set(Array.isArray(parsed) ? parsed : []);
    } catch {
      // Optional branch list filter
    }
  }

  async loadApprovals(): Promise<void> {
    this.isLoading.set(true);
    this.errorMessage.set(null);
    try {
      const decision = this.decisionFilter() || undefined;
      const branchId = this.branchFilter() || undefined;
      const result = await firstValueFrom(
        this.approvalsClient.list(decision, undefined, branchId, 1, 50)
      );
      this.approvals.set(result.items ?? []);
      this.totalCount.set(result.totalCount ?? 0);
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to load approval requests.';
      this.errorMessage.set(msg);
      this.toastService.error(msg);
    } finally {
      this.isLoading.set(false);
    }
  }

  setDecisionFilter(decision: string): void {
    this.decisionFilter.set(decision);
    this.loadApprovals();
  }

  onBranchFilterChange(branchId: string): void {
    this.branchFilter.set(branchId);
    this.loadApprovals();
  }

  canDecide(item: ApprovalRequestDto): boolean {
    return (
      this.authStore.isOwner() &&
      item.decision === 'Pending' &&
      item.requesterUserId !== this.authStore.userId()
    );
  }

  isOwnPending(item: ApprovalRequestDto): boolean {
    return item.decision === 'Pending' && item.requesterUserId === this.authStore.userId();
  }

  openCreateModal(): void {
    this.newOperationType.set('ExcessDiscount');
    this.newEntityType.set('Sale');
    this.newEntityId.set('');
    this.newBranchId.set(this.branchContext.currentBranchId() || '');
    this.newRequestedValue.set('');
    this.newBaselineValue.set('');
    this.newReason.set('');
    this.isCreateModalOpen.set(true);
  }

  closeCreateModal(): void {
    this.isCreateModalOpen.set(false);
  }

  async submitCreateRequest(): Promise<void> {
    const operationType = this.newOperationType().trim();
    const entityType = this.newEntityType().trim();
    if (!operationType || !entityType) {
      this.toastService.error('Operation type and entity type are required.');
      return;
    }

    const reqValRaw = this.newRequestedValue().trim();
    const baseValRaw = this.newBaselineValue().trim();
    const body: CreateApprovalBody = {
      operationType,
      entityType,
      entityId: this.newEntityId().trim() || undefined,
      branchId: this.newBranchId() || undefined,
      requestedValue: reqValRaw ? Number(reqValRaw) : undefined,
      baselineValue: baseValRaw ? Number(baseValRaw) : undefined,
      requestReason: this.newReason().trim() || undefined
    };

    this.isSubmittingCreate.set(true);
    try {
      await firstValueFrom(this.approvalsClient.create(body));
      this.toastService.success('Approval request submitted.');
      this.closeCreateModal();
      await this.loadApprovals();
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to submit approval request.';
      this.toastService.error(msg);
    } finally {
      this.isSubmittingCreate.set(false);
    }
  }

  openDecisionModal(item: ApprovalRequestDto, mode: 'approve' | 'reject'): void {
    this.decisionModalItem.set(item);
    this.decisionModalMode.set(mode);
    this.decisionComment.set('');
  }

  closeDecisionModal(): void {
    this.decisionModalItem.set(null);
    this.decisionComment.set('');
  }

  async submitDecision(): Promise<void> {
    const item = this.decisionModalItem();
    if (!item?.id) return;

    const mode = this.decisionModalMode();
    const comment = this.decisionComment().trim() || undefined;
    this.isSubmittingDecision.set(true);
    try {
      if (mode === 'approve') {
        await firstValueFrom(this.approvalsClient.approve(item.id, { comment, isOffline: false }));
        this.toastService.success('Request approved.');
      } else {
        await firstValueFrom(this.approvalsClient.reject(item.id, { comment, isOffline: false }));
        this.toastService.success('Request rejected.');
      }
      this.closeDecisionModal();
      await this.loadApprovals();
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to record approval decision.';
      this.toastService.error(msg);
    } finally {
      this.isSubmittingDecision.set(false);
    }
  }

  async cancelRequest(item: ApprovalRequestDto): Promise<void> {
    if (!item.id) return;
    try {
      await firstValueFrom(this.approvalsClient.cancel(item.id, { comment: 'Cancelled by requester' }));
      this.toastService.success('Approval request cancelled.');
      await this.loadApprovals();
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Failed to cancel request.';
      this.toastService.error(msg);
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
