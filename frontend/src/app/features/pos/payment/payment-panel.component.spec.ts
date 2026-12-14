import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PaymentPanelComponent } from './payment-panel.component';

describe('PaymentPanelComponent', () => {
  let fixture: ComponentFixture<PaymentPanelComponent>;
  let component: PaymentPanelComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PaymentPanelComponent]
    }).compileComponents();

    fixture = TestBed.createComponent(PaymentPanelComponent);
    component = fixture.componentInstance;
    component.grandTotal = 5000;
    fixture.detectChanges();
  });

  it('supports split-payment summation across multiple modes', () => {
    // Start with 1 line (Cash: 0), grand total 5000 -> remaining 5000
    expect(component.remainingBalance()).toBe(5000);
    expect(component.totalPaid()).toBe(0);

    // Update Line 1 to Cash: 3000
    const line1Id = component.payments()[0].id;
    component.updateAmount(line1Id, 3000);
    expect(component.totalPaid()).toBe(3000);
    expect(component.remainingBalance()).toBe(2000);

    // Add Line 2 (UPI: 2000)
    component.addPaymentLine('upi', 2000);
    expect(component.payments().length).toBe(2);
    expect(component.totalPaid()).toBe(5000);
    expect(component.remainingBalance()).toBe(0);
    expect(component.changeDue()).toBe(0);
  });

  it('calculates change due correctly upon overpayment with Cash', () => {
    const lineId = component.payments()[0].id;
    component.updateAmount(lineId, 6000);

    expect(component.totalPaid()).toBe(6000);
    expect(component.remainingBalance()).toBe(0);
    expect(component.changeDue()).toBe(1000);
  });

  it('adding and removing payment lines updates state and keeps at least one line', () => {
    component.addPaymentLine('card', 1500);
    expect(component.payments().length).toBe(2);

    const secondLineId = component.payments()[1].id;
    component.removePaymentLine(secondLineId);
    expect(component.payments().length).toBe(1);

    // Removing the only line resets it to 0 amount
    const firstLineId = component.payments()[0].id;
    component.updateAmount(firstLineId, 2500);
    component.removePaymentLine(firstLineId);

    expect(component.payments().length).toBe(1);
    expect(component.payments()[0].amount).toBe(0);
  });

  it('fillRemaining fills the exact remaining balance into the target line', () => {
    component.grandTotal = 4500;
    const lineId = component.payments()[0].id;
    component.updateAmount(lineId, 1500);
    expect(component.remainingBalance()).toBe(3000);

    component.fillRemaining(lineId);
    expect(component.payments()[0].amount).toBe(4500);
    expect(component.remainingBalance()).toBe(0);
  });
});
