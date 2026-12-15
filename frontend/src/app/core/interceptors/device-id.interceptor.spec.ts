import { TestBed } from '@angular/core/testing';
import { HttpClient, HttpHeaders, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { deviceIdInterceptor, resetFallbackDeviceIdForTesting } from './device-id.interceptor';

describe('deviceIdInterceptor', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;
  const originalLocalStorage = globalThis.localStorage;

  beforeEach(() => {
    const store = new Map<string, string>();
    Object.defineProperty(globalThis, 'localStorage', {
      configurable: true,
      value: {
        getItem: (key: string) => store.get(key) ?? null,
        setItem: (key: string, val: string) => store.set(key, String(val)),
        removeItem: (key: string) => store.delete(key),
        clear: () => store.clear()
      }
    });
    resetFallbackDeviceIdForTesting();

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([deviceIdInterceptor])),
        provideHttpClientTesting()
      ]
    });

    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    Object.defineProperty(globalThis, 'localStorage', {
      configurable: true,
      value: originalLocalStorage
    });
    resetFallbackDeviceIdForTesting();
  });

  it('attaches a persistent web-prefixed X-Device-Id across sequential requests', () => {
    http.get('/api/approvals').subscribe();
    const req1 = httpMock.expectOne('/api/approvals');
    const firstDeviceId = req1.request.headers.get('X-Device-Id');
    expect(firstDeviceId).toMatch(/^web-/);
    req1.flush({});

    http.post('/api/approvals', {}).subscribe();
    const req2 = httpMock.expectOne('/api/approvals');
    expect(req2.request.headers.get('X-Device-Id')).toBe(firstDeviceId);
    expect(globalThis.localStorage.getItem('muhaasib_device_id')).toBe(firstDeviceId);
    req2.flush({});
  });

  it('preserves caller-supplied X-Device-Id header when already set', () => {
    http.post('/api/approvals', {}, { headers: new HttpHeaders({ 'X-Device-Id': 'kiosk-42' }) }).subscribe();
    const req = httpMock.expectOne('/api/approvals');
    expect(req.request.headers.get('X-Device-Id')).toBe('kiosk-42');
    req.flush({});
  });
});
