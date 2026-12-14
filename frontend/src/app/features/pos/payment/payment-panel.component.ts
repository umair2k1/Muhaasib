import {
  Component,
  Input,
  Output,
  EventEmitter,
  signal,
  computed
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { PzMoneyAliasPipe } from '../../../shared/pipes/money.pipe';
import type { CheckoutPayment } from '../../../core/api/generated-client';

export type PaymentMode = 'cash' | 'upi' | 'card' | 'credit';

export interface PaymentLine {
  id: string;
  mode: PaymentMode;
  amount: number;
}

@Component({
  selector: 'app-payment-panel',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    PzMoneyAliasPipe
  ],
  templateUrl: './payment-panel.component.html',
  styleUrl: './payment-panel.component.scss'
})
export class PaymentPanelComponent {
  @Input() set grandTotal(val: number) {
    this._grandTotal.set(val);
  }
  get grandTotal(): number {
    return this._grandTotal();
  }
  private readonly _grandTotal = signal<number>(0);

  @Input() set invoiceDiscount(val: number) {
    this._invoiceDiscount.set(val);
  }
  get invoiceDiscount(): number {
    return this._invoiceDiscount();
  }
  private readonly _invoiceDiscount = signal<number>(0);

  @Output() readonly paymentsChange = new EventEmitter<CheckoutPayment[]>();

  readonly availableModes: ReadonlyArray<{ value: PaymentMode; label: string }> = [
    { value: 'cash', label: 'Cash' },
    { value: 'upi', label: 'UPI' },
    { value: 'card', label: 'Card' },
    { value: 'credit', label: 'Store Credit' }
  ];

  readonly payments = signal<PaymentLine[]>([
    { id: crypto.randomUUID(), mode: 'cash', amount: 0 }
  ]);

  readonly totalPayable = computed(() =>
    Math.max(0, this._grandTotal() - this._invoiceDiscount())
  );

  readonly totalPaid = computed(() =>
    this.payments().reduce((sum, p) => sum + (p.amount || 0), 0)
  );

  readonly remainingBalance = computed(() => {
    const payable = this.totalPayable();
    const paid = this.totalPaid();
    return Math.max(0, payable - paid);
  });

  readonly changeDue = computed(() => {
    const payable = this.totalPayable();
    const paid = this.totalPaid();
    return paid > payable ? paid - payable : 0;
  });

  addPaymentLine(mode: PaymentMode = 'cash', amount?: number): void {
    const defaultAmount = amount !== undefined ? amount : this.remainingBalance();
    const newLine: PaymentLine = {
      id: crypto.randomUUID(),
      mode,
      amount: Math.max(0, defaultAmount)
    };
    const updated = [...this.payments(), newLine];
    this.payments.set(updated);
    this.emitPayments(updated);
  }

  removePaymentLine(id: string): void {
    const current = this.payments();
    if (current.length <= 1) {
      // Keep at least one line reset to 0
      const reset = [{ id: crypto.randomUUID(), mode: 'cash' as PaymentMode, amount: 0 }];
      this.payments.set(reset);
      this.emitPayments(reset);
      return;
    }
    const updated = current.filter(p => p.id !== id);
    this.payments.set(updated);
    this.emitPayments(updated);
  }

  updateAmount(id: string, amount: number): void {
    const updated = this.payments().map(p =>
      p.id === id ? { ...p, amount: Math.max(0, amount) } : p
    );
    this.payments.set(updated);
    this.emitPayments(updated);
  }

  updateMode(id: string, mode: PaymentMode): void {
    const updated = this.payments().map(p =>
      p.id === id ? { ...p, mode } : p
    );
    this.payments.set(updated);
    this.emitPayments(updated);
  }

  fillRemaining(id: string): void {
    const remaining = this.remainingBalance();
    const line = this.payments().find(p => p.id === id);
    if (line) {
      this.updateAmount(id, line.amount + remaining);
    }
  }

  private emitPayments(lines: PaymentLine[]): void {
    const modeMap: Record<PaymentMode, string> = { cash: 'Cash', upi: 'UPI', card: 'Card', credit: 'Credit' };
    const mapped: CheckoutPayment[] = lines
      .filter(l => l.amount > 0)
      .map(l => ({
        paymentMode: modeMap[l.mode] ?? 'Cash',
        amount: l.amount
      }));
    this.paymentsChange.emit(mapped);
  }
}
