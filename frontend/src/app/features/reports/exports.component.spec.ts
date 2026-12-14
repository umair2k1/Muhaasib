import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ExportsComponent } from './exports.component';
import { ExportsClient, InventoryClient } from '../../core/api/generated-client';
import type { FileResponse } from '../../core/api/generated-client';
import { ToastService } from '../../shared/services/toast.service';

describe('ExportsComponent', () => {
  let fixture: ComponentFixture<ExportsComponent>;
  let component: ExportsComponent;
  let exportsClient: ExportsClient;
  let inventoryClient: InventoryClient;

  function createFileResponse(payload: unknown, fileName = 'export.csv'): FileResponse {
    const text = typeof payload === 'string' ? payload : JSON.stringify(payload);
    return {
      data: new Blob([text], { type: 'text/csv' }),
      status: 200,
      fileName,
      headers: {}
    } as unknown as FileResponse;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ExportsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        ExportsClient,
        InventoryClient,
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

    exportsClient = TestBed.inject(ExportsClient);
    inventoryClient = TestBed.inject(InventoryClient);

    vi.spyOn(inventoryClient, 'categories').mockReturnValue(
      of(['Pressure Cooker', 'Mixer Grinder', 'Kitchen Accessories'])
    );
    vi.spyOn(exportsClient, 'exportInventory').mockReturnValue(
      of(createFileResponse('SKU,Name,Stock\n1,Cooker,5', 'inventory.csv'))
    );
    vi.spyOn(exportsClient, 'exportGstr1').mockReturnValue(
      of(createFileResponse('Invoice,GSTIN,Taxable\nINV-1,29AAAAA,1000', 'gstr1.csv'))
    );

    fixture = TestBed.createComponent(ExportsComponent);
    component = fixture.componentInstance;
  });

  it('triggers inventory export endpoint with selected categories and csv format', async () => {
    fixture.detectChanges();
    await fixture.whenStable();

    // Default selection is empty (exports all categories)
    expect(component.selectedCategories()).toEqual([]);
    expect(component.availableCategories()).toEqual(['Pressure Cooker', 'Mixer Grinder', 'Kitchen Accessories']);

    // Toggle 'Pressure Cooker' into selection
    component.toggleCategory('Pressure Cooker');
    expect(component.selectedCategories()).toContain('Pressure Cooker');

    // Trigger download
    await component.downloadInventoryExport();

    expect(exportsClient.exportInventory).toHaveBeenCalledWith(
      ['Pressure Cooker'],
      null,
      'csv'
    );
  });

  it('triggers GSTR-1 export endpoint with selected date range and csv format', async () => {
    fixture.detectChanges();

    component.gstr1From.set('2026-10-01');
    component.gstr1To.set('2026-10-08');

    await component.downloadGstr1Export();

    expect(exportsClient.exportGstr1).toHaveBeenCalledWith(
      new Date('2026-10-01'),
      new Date('2026-10-08'),
      'csv'
    );
  });

  it('triggers inventory export endpoint with all categories (null) and pdf format by default', async () => {
    fixture.detectChanges();

    await component.downloadInventoryPdf();

    expect(exportsClient.exportInventory).toHaveBeenCalledWith(
      null,
      null,
      'pdf'
    );
  });
});
