import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { DashboardWidgetsComponent } from './dashboard-widgets.component';
import type { DashboardData } from './dashboard-widgets.component';
import { ReportsClient } from '../../core/api/generated-client';
import type { FileResponse } from '../../core/api/generated-client';
import { ToastService } from '../../shared/services/toast.service';

describe('DashboardWidgetsComponent', () => {
  let fixture: ComponentFixture<DashboardWidgetsComponent>;
  let component: DashboardWidgetsComponent;
  let reportsClient: ReportsClient;

  function createFileResponse(payload: unknown): FileResponse {
    const json = JSON.stringify(payload);
    return {
      data: new Blob([json], { type: 'application/json' }),
      status: 200,
      fileName: 'response.json',
      headers: {}
    } as unknown as FileResponse;
  }

  const mockDashboard: DashboardData = {
    todayRevenue: 45000,
    todayInvoiceCount: 12,
    monthlyProfit: 125000,
    lowStockItems: [
      { productId: 'p1', name: 'USB-C Cable', stockQty: 2, threshold: 5 }
    ],
    topSellingItems: [
      { itemName: 'iPhone 13 Case', totalQtySold: 15 }
    ],
    sevenDayRevenue: [
      { date: '2026-10-02', revenue: 30000 },
      { date: '2026-10-03', revenue: 42000 }
    ]
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DashboardWidgetsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        ReportsClient,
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

    reportsClient = TestBed.inject(ReportsClient);

    vi.spyOn(reportsClient, 'getDashboard').mockReturnValue(
      of(createFileResponse(mockDashboard))
    );
  });

  it('renders revenue, invoice, profit, low stock, and top selling widgets', async () => {
    fixture = TestBed.createComponent(DashboardWidgetsComponent);
    component = fixture.componentInstance;

    fixture.detectChanges();
    await component.initData();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;

    expect(compiled.querySelector('.revenue-card')?.textContent).toContain('45,000');
    expect(compiled.querySelector('.invoices-card')?.textContent).toContain('12');
    expect(compiled.querySelector('.profit-card')?.textContent).toContain('1,25,000');
    expect(compiled.querySelector('.low-stock-card')?.textContent).toContain('USB-C Cable');
    expect(compiled.querySelector('.top-sellers-card')?.textContent).toContain('iPhone 13 Case');
  });
});
