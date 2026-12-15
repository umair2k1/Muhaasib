import { HttpInterceptorFn } from '@angular/common/http';

const DEVICE_ID_STORAGE_KEY = 'muhaasib_device_id';
let fallbackDeviceId: string | null = null;

export function getOrCreateWebDeviceId(): string {
  try {
    const existing = globalThis.localStorage?.getItem(DEVICE_ID_STORAGE_KEY)?.trim();
    if (existing) {
      return existing;
    }
    const created = generateDeviceId();
    globalThis.localStorage?.setItem(DEVICE_ID_STORAGE_KEY, created);
    return created;
  } catch {
    fallbackDeviceId ??= generateDeviceId();
    return fallbackDeviceId;
  }
}

export function resetFallbackDeviceIdForTesting(): void {
  fallbackDeviceId = null;
}

function generateDeviceId(): string {
  const randomPart = typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
    ? crypto.randomUUID()
    : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
  return `web-${randomPart}`;
}

export const deviceIdInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.headers.has('X-Device-Id')) {
    return next(req);
  }

  const deviceId = getOrCreateWebDeviceId();
  return next(req.clone({ setHeaders: { 'X-Device-Id': deviceId } }));
};
