import { Component, inject, signal, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { DiagnosticsClient } from '../../core/api/generated-client';
import type { DiagnosticLogEntryDto } from '../../core/api/generated-client';
import { AuthSignalStore } from '../../core/auth/auth-signal-store';
import { PzDatePipe } from '../../shared/pipes/ist-date.pipe';
import { ToastService } from '../../shared/services/toast.service';

@Component({
  selector: 'app-diagnostics-admin',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, PzDatePipe],
  templateUrl: './diagnostics-admin.component.html',
  styleUrl: './diagnostics-admin.component.scss'
})
export class DiagnosticsAdminComponent implements OnInit {
  private readonly diagnosticsClient = inject(DiagnosticsClient);
  readonly authStore = inject(AuthSignalStore);
  private readonly toastService = inject(ToastService);

  readonly entries = signal<DiagnosticLogEntryDto[]>([]);
  readonly totalCount = signal<number>(0);
  readonly page = signal<number>(1);
  readonly pageSize = signal<number>(50);
  readonly hasMore = signal<boolean>(false);
  readonly expandedId = signal<string | null>(null);

  readonly correlationId = signal<string>('');
  readonly operationId = signal<string>('');
  readonly deviceId = signal<string>('');
  readonly userId = signal<string>('');
  readonly module = signal<string>('');
  readonly severity = signal<string>('');
  readonly source = signal<string>('all');
  readonly from = signal<string>('');
  readonly to = signal<string>('');
  readonly search = signal<string>('');

  readonly isLoading = signal<boolean>(false);
  readonly isExporting = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);

  private loadRequestSeq = 0;

  ngOnInit(): void {
    this.loadLogs();
  }

  applyFilters(): void {
    this.page.set(1);
    this.loadLogs();
  }

  clearFilters(): void {
    this.correlationId.set('');
    this.operationId.set('');
    this.deviceId.set('');
    this.userId.set('');
    this.module.set('');
    this.severity.set('');
    this.source.set('all');
    this.from.set('');
    this.to.set('');
    this.search.set('');
    this.page.set(1);
    this.loadLogs();
  }

  prevPage(): void {
    if (this.page() <= 1 || this.isLoading()) return;
    this.page.update(p => p - 1);
    this.loadLogs();
  }

  nextPage(): void {
    if (!this.hasMore() || this.isLoading()) return;
    this.page.update(p => p + 1);
    this.loadLogs();
  }

  toggleExpand(id?: string): void {
    if (!id) return;
    this.expandedId.set(this.expandedId() === id ? null : id);
  }

  severityClass(severity?: string): string {
    switch ((severity || '').toLowerCase()) {
      case 'error': return 'badge-sev-error';
      case 'critical': return 'badge-sev-critical';
      case 'fatal': return 'badge-sev-fatal';
      case 'warning': return 'badge-sev-warning';
      case 'information': return 'badge-sev-information';
      default: return 'badge-sev-debug';
    }
  }

  formatJson(raw?: string): string {
    if (!raw) return '';
    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  }

  async loadLogs(): Promise<void> {
    const reqId = ++this.loadRequestSeq;
    this.isLoading.set(true);
    this.errorMessage.set(null);

    try {
      const fromDate = this.parseLocalDateTime(this.from());
      const toDate = this.parseLocalDateTime(this.to());
      if (fromDate && toDate && fromDate > toDate) {
        const msg = "'From' timestamp must be earlier than or equal to 'To' timestamp.";
        this.errorMessage.set(msg);
        this.toastService.error(msg);
        return;
      }

      const result = await firstValueFrom(this.diagnosticsClient.searchLogs(
        this.normalize(this.correlationId()),
        this.normalize(this.operationId()),
        this.normalize(this.deviceId()),
        this.normalize(this.userId()),
        this.normalize(this.module()),
        this.normalize(this.severity()),
        this.normalize(this.source()) ?? 'all',
        fromDate,
        toDate,
        this.normalize(this.search()),
        this.page(),
        this.pageSize()
      ));

      if (reqId !== this.loadRequestSeq) return;
      this.entries.set(Array.isArray(result.items) ? result.items : []);
      this.totalCount.set(result.totalCount ?? 0);
      this.hasMore.set(result.hasMore ?? false);
      this.expandedId.set(null);
    } catch (err: unknown) {
      if (reqId !== this.loadRequestSeq) return;
      const msg = this.extractErrorMessage(err, 'Failed to load diagnostic logs.');
      this.errorMessage.set(msg);
      this.toastService.error(msg);
    } finally {
      if (reqId === this.loadRequestSeq) {
        this.isLoading.set(false);
      }
    }
  }

  async exportBundle(): Promise<void> {
    if (this.isExporting()) return;

    const fromDate = this.parseLocalDateTime(this.from());
    const toDate = this.parseLocalDateTime(this.to());
    if (fromDate && toDate && fromDate > toDate) {
      const msg = "'From' timestamp must be earlier than or equal to 'To' timestamp.";
      this.errorMessage.set(msg);
      this.toastService.error(msg);
      return;
    }

    this.isExporting.set(true);
    try {
      const file = await firstValueFrom(this.diagnosticsClient.exportBundle(
        this.normalize(this.correlationId()),
        this.normalize(this.operationId()),
        this.normalize(this.deviceId()),
        this.normalize(this.userId()),
        this.normalize(this.module()),
        this.normalize(this.severity()),
        this.normalize(this.source()) ?? 'all',
        fromDate,
        toDate,
        this.normalize(this.search()),
        1000
      ));

      const blobUrl = URL.createObjectURL(file.data);
      const anchor = document.createElement('a');
      anchor.href = blobUrl;
      anchor.download = file.fileName || 'muhaasib-diagnostics.json';
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      URL.revokeObjectURL(blobUrl);

      this.toastService.success('Diagnostics export bundle downloaded.');
    } catch (err: unknown) {
      const msg = this.extractErrorMessage(err, 'Failed to export diagnostics bundle.');
      this.errorMessage.set(msg);
      this.toastService.error(msg);
    } finally {
      this.isExporting.set(false);
    }
  }

  private normalize(value: string): string | undefined {
    const trimmed = value.trim();
    return trimmed.length > 0 ? trimmed : undefined;
  }

  private parseLocalDateTime(value: string): Date | undefined {
    const trimmed = value.trim();
    if (!trimmed) return undefined;
    const parsed = new Date(trimmed);
    return Number.isNaN(parsed.getTime()) ? undefined : parsed;
  }

  private extractErrorMessage(err: unknown, fallback: string): string {
    if (err && typeof err === 'object' && 'response' in err) {
      const response = (err as { response?: unknown }).response;
      if (typeof response === 'string' && response.trim()) {
        try {
          const parsed = JSON.parse(response) as { title?: string };
          if (parsed.title) return parsed.title;
        } catch {
          // Ignore malformed error body
        }
      }
    }
    return err instanceof Error ? err.message : fallback;
  }
}
