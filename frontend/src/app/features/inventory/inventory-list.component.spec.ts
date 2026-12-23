import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, Router, Params } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { InventoryListComponent } from './inventory-list.component';
import { InventoryClient } from '../../core/api/generated-client';
import type { FileResponse } from '../../core/api/generated-client';

describe('InventoryListComponent', () => {
  let fixture: ComponentFixture<InventoryListComponent>;
  let component: InventoryListComponent;
  let inventoryClient: InventoryClient;
  let router: Router;
  let queryParams$: BehaviorSubject<Params>;

  const mockInventoryItems = [
    {
      productId: 'prod-001',
      branchId: 'branch-1',
      productName: 'Prestige Deluxe Alpha 5L Pressure Cooker',
      category: 'Pressure Cooker',
      stockQty: 10,
      costPrice: 95000,
      effectiveSellPrice: 119900,
      gstRate: 18,
      hsnCode: '8517',
      stockStatus: 'In Stock'
    },
    {
      productId: 'prod-002',
      branchId: 'branch-1',
      productName: 'Preethi Zodiac Mixer Grinder',
      category: 'Pressure Cooker',
      stockQty: 2,
      costPrice: 52000,
      effectiveSellPrice: 64999,
      gstRate: 18,
      hsnCode: '8517',
      stockStatus: 'Low Stock'
    },
    {
      productId: 'prod-003',
      branchId: 'branch-1',
      productName: 'Hawkins Futura Non-Stick Kadai',
      category: 'Pressure Cooker',
      stockQty: 0,
      costPrice: 60000,
      effectiveSellPrice: 75999,
      gstRate: 18,
      hsnCode: '8517',
      stockStatus: 'Out of Stock'
    }
  ];

  const mockResponsePayload = JSON.stringify({
    items: mockInventoryItems,
    totalCount: 3,
    page: 1,
    pageSize: 50
  });

  const mockFileResponse: FileResponse = {
    data: new Blob([mockResponsePayload], { type: 'application/json' }),
    status: 200,
    fileName: 'inventory.json',
    headers: {}
  };

  beforeEach(async () => {
    queryParams$ = new BehaviorSubject<Params>({});

    const routeStub = {
      queryParams: queryParams$.asObservable(),
      snapshot: {
        get queryParams() {
          return queryParams$.value;
        }
      }
    };

    await TestBed.configureTestingModule({
      imports: [InventoryListComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        InventoryClient,
        { provide: ActivatedRoute, useValue: routeStub }
      ]
    }).compileComponents();

    inventoryClient = TestBed.inject(InventoryClient);
    router = TestBed.inject(Router);

    vi.spyOn(inventoryClient, 'list').mockReturnValue(of(JSON.parse(mockResponsePayload)));
    vi.spyOn(inventoryClient, 'categories').mockReturnValue(of(['Pressure Cooker', 'Kitchen Accessories']));
    vi.spyOn(router, 'navigate').mockImplementation(async (_commands, extras) => {
      if (extras?.queryParams) {
        queryParams$.next(extras.queryParams);
      }
      return true;
    });

    fixture = TestBed.createComponent(InventoryListComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('fetches and displays inventory items on init with visual stock status badges', async () => {
    await fixture.whenStable();
    fixture.detectChanges();

    expect(inventoryClient.list).toHaveBeenCalled();
    expect(component.items().length).toBe(3);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Prestige Deluxe Alpha 5L Pressure Cooker');
    expect(el.textContent).toContain('Preethi Zodiac Mixer Grinder');
    expect(el.textContent).toContain('Hawkins Futura Non-Stick Kadai');

    // Visual stock availability badges check
    const inStockBadge = el.querySelector('.badge-stock.in-stock');
    const lowStockBadge = el.querySelector('.badge-stock.low-stock');
    const outOfStockBadge = el.querySelector('.badge-stock.out-of-stock');

    expect(inStockBadge).not.toBeNull();
    expect(lowStockBadge).not.toBeNull();
    expect(outOfStockBadge).not.toBeNull();
  });

  it('filters correctly update query parameters and trigger re-fetch', async () => {
    // 1. Search update
    component.updateParam('search', 'Prestige');
    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({
      queryParams: expect.objectContaining({ search: 'Prestige' })
    }));

    // 2. Category update
    component.updateParam('category', 'Pressure Cooker');
    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({
      queryParams: expect.objectContaining({ category: 'Pressure Cooker' })
    }));

    // 3. Stock Status update
    component.updateParam('stockStatus', 'low_stock');
    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({
      queryParams: expect.objectContaining({ stockStatus: 'low_stock' })
    }));
  });

  it('renders category dropdown with existing categories and updates parameter on selection', async () => {
    await fixture.whenStable();
    fixture.detectChanges();

    const selectEl = fixture.nativeElement.querySelector('#invCategory') as HTMLSelectElement;
    expect(selectEl).not.toBeNull();
    const options = Array.from(selectEl.options).map(o => o.text.trim());
    expect(options).toContain('All Categories');
    expect(options).toContain('Pressure Cooker');
    expect(options).toContain('Kitchen Accessories');

    selectEl.value = 'Pressure Cooker';
    selectEl.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({
      queryParams: expect.objectContaining({ category: 'Pressure Cooker' })
    }));
  });

  it('sort and pagination update query parameters correctly', () => {
    // Sort
    component.onSort({ column: 'StockQty', direction: 'desc' });
    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({
      queryParams: expect.objectContaining({ sortBy: 'StockQty', sortDirection: 'desc' })
    }));
    // Page change
    component.totalCount.set(100);
    component.onPageChange(2);
    expect(router.navigate).toHaveBeenCalledWith([], expect.objectContaining({
      queryParams: expect.objectContaining({ page: 2 })
    }));
  });

  it('selecting multiple rows and triggering bulk export action navigates with pre-selected product ids', async () => {
    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.hasSelection()).toBe(false);

    // Select row 1 and row 2
    component.onSelectRow({ row: mockInventoryItems[0], selected: true });
    component.onSelectRow({ row: mockInventoryItems[1], selected: true });
    fixture.detectChanges();

    expect(component.hasSelection()).toBe(true);
    expect(component.selectedCount()).toBe(2);
    expect(component.selectedProductIds().has('prod-001')).toBe(true);
    expect(component.selectedProductIds().has('prod-002')).toBe(true);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.bulk-action-bar')).not.toBeNull();
    expect(el.textContent).toContain('2 product(s) selected');

    // Trigger bulk export
    component.exportSelected();

    expect(router.navigate).toHaveBeenCalledWith(
      ['/inventory/export'],
      expect.objectContaining({
        queryParams: expect.objectContaining({
          productIds: expect.stringMatching(/prod-001.*prod-002|prod-002.*prod-001/)
        })
      })
    );
  });
});
